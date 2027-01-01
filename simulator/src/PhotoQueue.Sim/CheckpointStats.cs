using System.Diagnostics;
using PhotoQueue.Core;

namespace PhotoQueue.Sim;

public sealed record Completion(Job Job, long FirstStartMs, long FinishMs, long PauseMs, long ResumeCostMs)
{
    public long LatencyMs => FinishMs - Job.Request.ArrivalMs;
    public long WaitMs => FirstStartMs - Job.Request.ArrivalMs;
    public long TotalWaitMs => WaitMs + PauseMs;
}

public sealed record CheckpointStats(double MeanLatencyMs, double MeanWaitMs, double MeanTotalWaitMs,
    long? P95LargeWaitMs, long? P99LargeWaitMs, long? P95LargeTotalWaitMs, long? P99LargeTotalWaitMs,
    long MakespanMs, int PausedJobs, int Interruptions, long TotalResumeCostMs, int Decisions, double DecisionUsPerJob)
{
    public static IReadOnlyList<Completion> Completions(IReadOnlyList<Segment> segments)
    {
        var partial = new Dictionary<int, (long Start, long Cost)>();
        var completed = new List<Completion>();
        foreach (var part in segments)
        {
            int id = part.Job.Request.Id;
            var (start, cost) = part.Resume ? partial[id] : (part.StartMs, 0L);
            cost += part.CostMs;
            if (!part.Finished) partial[id] = (start, cost);
            else
            {
                long pause = part.FinishMs - start - part.Job.ServiceMs - cost;
                completed.Add(new(part.Job, start, part.FinishMs, pause, cost));
                partial.Remove(id);
            }
        }
        if (partial.Count > 0) throw new ArgumentException("Есть незавершённые задания.");
        return completed;
    }

    public static CheckpointStats From(IReadOnlyList<Segment> segments)
    {
        var jobs = Completions(segments);
        if (jobs.Count == 0) throw new ArgumentException("Нет завершённых заданий.");
        var first = jobs.Where(x => x.Job.IsLarge).Select(x => x.WaitMs).Order().ToArray();
        var total = jobs.Where(x => x.Job.IsLarge).Select(x => x.TotalWaitMs).Order().ToArray();
        int interruptions = 0;
        var lastFinish = new Dictionary<int, long>();
        foreach (var part in segments)
        {
            int id = part.Job.Request.Id;
            if (part.Resume && lastFinish[id] < part.StartMs) interruptions++;
            if (!part.Finished) lastFinish[id] = part.FinishMs;
            else lastFinish.Remove(id);
        }
        return new(jobs.Average(x => x.LatencyMs), jobs.Average(x => x.WaitMs),
            jobs.Average(x => x.TotalWaitMs), Statistics.Quantile(first, 0.95), Statistics.Quantile(first, 0.99),
            Statistics.Quantile(total, 0.95), Statistics.Quantile(total, 0.99),
            jobs.Max(x => x.FinishMs) - jobs.Min(x => x.Job.Request.ArrivalMs),
            jobs.Count(x => x.PauseMs > 0), interruptions, jobs.Sum(x => x.ResumeCostMs), segments.Count,
            segments.Sum(x => (double)x.DecisionTicks) * 1_000_000 / Stopwatch.Frequency / jobs.Count);
    }
}
