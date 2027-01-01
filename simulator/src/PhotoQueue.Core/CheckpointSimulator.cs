using System.Diagnostics;

namespace PhotoQueue.Core;

public sealed record Segment(Job Job, int Worker, long StartMs, long WorkMs, long CostMs, bool Resume,
    bool Finished, bool Protected, long DecisionTicks, bool Committed = false)
{
    public long FinishMs => checked(StartMs + CostMs + WorkMs);
}

/// <summary>
/// Отдельная модель с одной или несколькими точками приостановки. Длительности уже выполненных
/// частей сохраняются. Выбор зависит только от доступных в этот момент сведений.
/// </summary>
public static class CheckpointSimulator
{
    private readonly record struct Entry(Pending Request, long Progress, long ReadyAt, long Cost)
    {
        public long WaitOrigin => checked(Request.ArrivalMs + Progress + Cost);
    }

    public static IReadOnlyList<Segment> Run(IReadOnlyList<Job> jobs, int workers, long quantumMs,
        long resumeCostMs, long? maxWaitMs = null, bool measure = true, bool repeated = false,
        IStagePriority? profile = null, bool window = false)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(workers);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantumMs);
        ArgumentOutOfRangeException.ThrowIfNegative(resumeCostMs);
        if (profile is not null && !repeated)
            throw new ArgumentException("Оценка остатка требует повторных контрольных точек.", nameof(repeated));
        if (window && (!repeated || !maxWaitMs.HasValue))
            throw new ArgumentException("Для Window нужны порог ожидания и повторные контрольные точки.");
        if (maxWaitMs is < 0) throw new ArgumentOutOfRangeException(nameof(maxWaitMs));

        var byId = Simulator.ValidateAndIndex(jobs);
        var arrivals = jobs.Select(j => j.Request).OrderBy(r => r.ArrivalMs).ThenBy(r => r.Id).ToArray();
        var queue = new List<Entry>();
        var freeAt = new long[Math.Min(workers, jobs.Count)];
        var checkpoints = new Entry?[freeAt.Length];
        var segments = new List<Segment>(jobs.Count);
        int next = 0, finished = 0;
        long lastArrival = -1;
        double estimatedLoad = 0;
        while (finished < jobs.Count)
        {
            long now = freeAt.Min();
            if (queue.Count == 0)
            {
                long release = next < arrivals.Length ? arrivals[next].ArrivalMs : long.MaxValue;
                foreach (var pending in checkpoints)
                    if (pending is Entry e) release = Math.Min(release, e.ReadyAt);
                now = Math.Max(now, release);
            }
            while (next < arrivals.Length && arrivals[next].ArrivalMs <= now)
            {
                var job = arrivals[next++];
                // Наблюдаемые полные интервалы поступления, без заглядывания в поток.
                if (profile is not null && job.ArrivalMs != lastArrival)
                {
                    lastArrival = job.ArrivalMs;
                    if (next > 1)
                        estimatedLoad = (next - 1) * profile.Mean /
                            (lastArrival - arrivals[0].ArrivalMs) / workers;
                }
                queue.Add(new(job, 0, job.ArrivalMs, 0));
            }
            for (int w = 0; w < checkpoints.Length; w++)
            {
                if (checkpoints[w] is not Entry part || part.ReadyAt > now) continue;
                queue.Add(part);
                checkpoints[w] = null;
            }

            for (int w = 0; w < freeAt.Length && queue.Count > 0; w++)
            {
                if (freeAt[w] > now) continue;
                long begin = measure ? Stopwatch.GetTimestamp() : 0;
                var (index, aged) = Choose(queue, now, maxWaitMs, profile, resumeCostMs, estimatedLoad);
                Entry entry = queue[index];
                bool resumed = entry.Progress > 0;
                long cost = resumed && now > entry.ReadyAt ? resumeCostMs : 0;
                bool commit = window && !aged &&
                    ReachesThreshold(queue, index, now, maxWaitMs!.Value, cost, quantumMs);
                long ticks = measure ? Stopwatch.GetTimestamp() - begin : 0;
                queue.RemoveAt(index);

                // Только симулятор знает, успеет ли работа завершиться до контрольной точки.
                Job job = byId[entry.Request.Id];
                bool split = (repeated || !resumed) && !aged && !commit && job.ServiceMs - entry.Progress > quantumMs;
                long work = split ? quantumMs : job.ServiceMs - entry.Progress;
                var segment = new Segment(job, w + 1, now, work, cost, resumed, !split, aged, ticks, commit);
                segments.Add(segment);
                freeAt[w] = segment.FinishMs;
                if (split) checkpoints[w] = new(entry.Request, entry.Progress + work, segment.FinishMs,
                    entry.Cost + cost);
                else finished++;
            }
        }
        return segments;
    }

    // Учитываются только уже поступившие задания. Выбор длины этапа происходит
    // до чтения фактической длительности выбранной работы.
    private static bool ReachesThreshold(List<Entry> queue, int taken, long now, long threshold,
        long cost, long quantum)
    {
        if (queue.Count <= 1) return false;
        if (cost >= threshold || quantum >= threshold - cost) return true;
        long limit = threshold - cost - quantum;
        for (int i = 0; i < queue.Count; i++)
            if (i != taken && now - queue[i].WaitOrigin >= limit) return true;
        return false;
    }

    private static (int Index, bool Aged) Choose(List<Entry> queue, long now, long? maxWait,
        IStagePriority? profile, long resumeCostMs, double load)
    {
        // Для защиты учитываем суммарное время в очереди до и после паузы.
        // Не начатые работы приоритетнее фоновых, внутри уровня применяется SPJF.
        int best = 0;
        double penalty = profile is null ? 0 : ServiceProfile.SwitchPenalty(resumeCostMs, load);
        var key = Key(queue[0], now, maxWait, profile, penalty);
        for (int i = 1; i < queue.Count; i++)
        {
            var next = Key(queue[i], now, maxWait, profile, penalty);
            if (next.CompareTo(key) >= 0) continue;
            best = i;
            key = next;
        }
        return (best, key.Level == 0);
    }

    private static (int Level, long WaitOrigin, double Remaining, long Arrival, int Id)
        Key(Entry e, long now, long? maxWait, IStagePriority? profile, double penalty)
    {
        bool aged = maxWait is long t && now - e.WaitOrigin >= t;
        if (aged) return (0, e.WaitOrigin, 0, e.Request.ArrivalMs, e.Request.Id);
        if (profile is not null)
        {
            double score = profile.Score(e.Progress, e.Request.PredictionMs);
            if (e.Progress > 0 && e.ReadyAt == now) score -= penalty;
            return (1, 0, score, e.Request.ArrivalMs, e.Request.Id);
        }
        return (e.Progress == 0 ? 1 : 2, 0, Math.Max(0, e.Request.PredictionMs - e.Progress),
            e.Request.ArrivalMs, e.Request.Id);
    }
}
