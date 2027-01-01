using System.Diagnostics;

namespace PhotoQueue.Core;

public static class Simulator
{
    public static IReadOnlyList<Dispatch> Run(
        IReadOnlyList<Job> jobs, int workers, Policy policy, long? maxWaitMs = null,
        MarginCurve? margins = null, bool measure = true, ProtectionOrder order = ProtectionOrder.Oldest,
        long arrivalWindowMs = 0, WaitMemory? memory = null, StartGuard? guard = null) =>
        RunCore(jobs, workers, policy, maxWaitMs, margins, measure, order, arrivalWindowMs, null, memory, guard);

    // В исследовательских сериях сравниваем дополнительные функции приоритета
    // на тех же событиях. В аргументах функции нет реальных длительностей.
    public static IReadOnlyList<Dispatch> RunByRank(IReadOnlyList<Job> jobs, int workers,
        Func<Pending, long, double> rank, long? maxWaitMs = null, bool measure = false,
        StartGuard? guard = null) =>
        RunCore(jobs, workers, Policy.Spjf, maxWaitMs, null, measure, ProtectionOrder.Oldest, 0,
            rank ?? throw new ArgumentNullException(nameof(rank)), null, guard);

    private static IReadOnlyList<Dispatch> RunCore(IReadOnlyList<Job> jobs, int workers, Policy policy,
        long? maxWaitMs, MarginCurve? margins, bool measure, ProtectionOrder order, long arrivalWindowMs,
        Func<Pending, long, double>? rank, WaitMemory? memory, StartGuard? guard)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(workers);
        if (!Enum.IsDefined(policy))
            throw new ArgumentOutOfRangeException(nameof(policy));
        if (maxWaitMs is < 0)
            throw new ArgumentOutOfRangeException(nameof(maxWaitMs));
        if (!Enum.IsDefined(order))
            throw new ArgumentOutOfRangeException(nameof(order));
        ArgumentOutOfRangeException.ThrowIfNegative(arrivalWindowMs);
        if (arrivalWindowMs != 0 && order is not (ProtectionOrder.Cutoff or ProtectionOrder.CutoffLPT))
            throw new ArgumentException("Окно приёма поддерживают Cutoff и CutoffLPT.", nameof(arrivalWindowMs));
        if (order != ProtectionOrder.Oldest && (policy != Policy.Spjf || maxWaitMs is null))
            throw new ArgumentException("Для защищённых групп нужны SPJF и порог ожидания.", nameof(order));

        if (memory is not null && (policy != Policy.Spjf || order is not
            (ProtectionOrder.Oldest or ProtectionOrder.Cutoff) || maxWaitMs is null))
            throw new ArgumentException("Для памяти ожиданий нужен SPJF с порогом или Cutoff.", nameof(memory));
        var history = memory?.Start(maxWaitMs!.Value);
        if (Scheduler.UsesCurve(policy)) ArgumentNullException.ThrowIfNull(margins);
        var byId = ValidateAndIndex(jobs);
        var arrivals = jobs.Select(job => job.Request)
            .OrderBy(request => request.ArrivalMs)
            .ThenBy(request => request.Id)
            .ToArray();
        var freeAt = new long[Math.Min(workers, jobs.Count)];
        guard?.Validate();
        var observed = guard is null ? null : new Occupied?[freeAt.Length];
        var waiting = new List<Pending>();
        var log = new List<Dispatch>(jobs.Count);
        int next = 0, remaining = 0;

        while (log.Count < jobs.Count)
        {
            // Ближайший момент, когда есть и свободный исполнитель, и работа.
            long nowMs = freeAt.Min();
            if (waiting.Count == 0)
                nowMs = Math.Max(nowMs, arrivals[next].ArrivalMs);

            while (next < arrivals.Length && arrivals[next].ArrivalMs <= nowMs)
                waiting.Add(arrivals[next++]);

            // При одновременном освобождении решение повторяется после каждого назначения.
            int first = log.Count;
            if (observed is not null)
                for (int i = 0; i < observed.Length; i++)
                    if (freeAt[i] <= nowMs) observed[i] = null;
            for (int w = 0; w < freeAt.Length && waiting.Count > 0; w++)
            {
                if (freeAt[w] > nowMs)
                    continue;

                long begin = measure ? Stopwatch.GetTimestamp() : 0;
                long? thresholdNow = history?.ThresholdMs ?? maxWaitMs;
                Decision decision = rank is not null
                    ? Scheduler.ByRank(waiting, nowMs, rank, maxWaitMs)
                    : order != ProtectionOrder.Oldest && thresholdNow is long threshold
                    && (remaining > 0 || nowMs - waiting[0].ArrivalMs >= threshold)
                    ? Scheduler.ProtectedChoice(waiting, nowMs, threshold, order, workers,
                        ref remaining, arrivalWindowMs, maxWaitMs)
                    : Scheduler.Choose(waiting, nowMs, policy, thresholdNow, margins);
                GuardProbe? probe = null;
                if (guard is not null && observed is not null)
                {
                    if (decision.Index > 0)
                    {
                        probe = guard.Check(nowMs, waiting[0], waiting[decision.Index], w, observed);
                        if (!probe.Allowed)
                            decision = new(0, decision.Index, decision.Reason == Reason.Aging
                                ? Reason.Aging : Reason.Guard);
                    }
                    observed[w] = new Occupied(nowMs, guard.Upper(waiting[decision.Index]));
                }
                // Сначала выбор, затем запись ожидания. Реальная длительность ещё не прочитана.
                history?.Observe(nowMs - waiting[decision.Index].ArrivalMs);
                long ticks = measure ? Stopwatch.GetTimestamp() - begin : 0;
                int groupSize = decision.Reason == Reason.Aging ? Math.Max(1, remaining) : 0;
                if (remaining > 0) remaining--;

                Job selected = byId[waiting[decision.Index].Id];
                freeAt[w] = checked(nowMs + selected.ServiceMs);

                // Сравниваем реальные длительности только после принятия решения.
                int inversions = 0, ties = 0;
                for (int i = 0; i < decision.Index; i++)
                {
                    long otherMs = byId[waiting[i].Id].ServiceMs;
                    if (selected.ServiceMs > otherMs)
                        inversions++;
                    else if (selected.ServiceMs == otherMs)
                        ties++;
                }

                var assigned = new Crossings(decision.Index, inversions, ties);
                log.Add(new Dispatch(selected, w + 1, nowMs, waiting.Count,
                    waiting[decision.CandidateIndex].Id, decision.CandidateIndex,
                    decision.Reason, assigned, assigned, ticks, groupSize)
                    { MemoryThresholdMs = history is null ? null : thresholdNow, Probe = probe });
                waiting.RemoveAt(decision.Index);
            }
            if (log.Count > first + 1) ExcludeSimultaneousStarts(log, first);
        }

        return log;
    }

    // В порядке назначений A мог обойти B, но они могли начать работу вместе.
    // Вычитаем такие пары из второй метрики, не меняя ни одного решения.
    private static void ExcludeSimultaneousStarts(List<Dispatch> log, int first)
    {
        for (int i = first; i < log.Count - 1; i++)
        {
            var x = log[i];
            if (!x.Overtaken) continue;
            var request = x.Job.Request;
            var (count, inversions, ties) = x.Assigned;
            for (int j = i + 1; j < log.Count && count > 0; j++)
            {
                var other = log[j].Job;
                if (other.Request.ArrivalMs > request.ArrivalMs ||
                    (other.Request.ArrivalMs == request.ArrivalMs && other.Request.Id > request.Id)) continue;
                count--;
                if (x.Job.ServiceMs > other.ServiceMs) inversions--;
                if (x.Job.ServiceMs == other.ServiceMs) ties--;
            }
            if (count != x.Assigned.Count)
                log[i] = x with { EarlierStart = new(count, inversions, ties) };
        }
    }

    internal static Dictionary<int, Job> ValidateAndIndex(IReadOnlyList<Job> jobs)
    {
        var byId = new Dictionary<int, Job>(jobs.Count);
        foreach (Job job in jobs)
        {
            if (job?.Request is not { } request)
                throw new ArgumentException("Отсутствует задание или его параметры.", nameof(jobs));
            if (request.Id <= 0 || !byId.TryAdd(request.Id, job))
                throw new ArgumentException("Номера заданий должны быть уникальны и положительны.", nameof(jobs));
            if (request.ArrivalMs < 0 || job.ServiceMs <= 0)
                throw new ArgumentException($"Недопустимое время задания {request.Id}.", nameof(jobs));
            if (!double.IsFinite(request.PredictionMs) || request.PredictionMs <= 0 ||
                !double.IsFinite(request.LowerMs) || !double.IsFinite(request.UpperMs) ||
                request.LowerMs < 0 || request.LowerMs > request.PredictionMs ||
                request.PredictionMs > request.UpperMs)
                throw new ArgumentException($"Некорректный прогноз задания {request.Id}.", nameof(jobs));
        }
        return byId;
    }
}
