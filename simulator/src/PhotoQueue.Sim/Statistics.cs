using System.Diagnostics;
using PhotoQueue.Core;

namespace PhotoQueue.Sim;

public sealed record OvertakeStats(int Attempts, int Overtakes, int Wrong, int Tied)
{
    // Одна попытка относится ко всей группе k, даже если инверсий несколько.
    public static OvertakeStats From(IEnumerable<Dispatch> log, bool byStart = false)
    {
        int attempts = 0, overtakes = 0, wrong = 0, tied = 0;
        foreach (var item in log)
        {
            if (item.K == 0) continue;
            attempts++;
            var group = byStart ? item.EarlierStart : item.Assigned;
            if (group.Count == 0) continue;
            overtakes++;
            if (group.Wrong) wrong++;
            if (group.Tied) tied++;
        }
        return new(attempts, overtakes, wrong, tied);
    }
}

public sealed record Statistics(
    double MeanLatencyMs, double MeanWaitMs, long MakespanMs, int LargeJobs,
    long? P95LargeWaitMs, long? P99LargeWaitMs, double MaeMs, double ObservedCoverage,
    OvertakeStats Passes, int AgingDispatches, double MeanDecisionUs)
{
    internal static long? Quantile(long[] ordered, double p) =>
        ordered.Length == 0 ? null : ordered[(int)Math.Ceiling(p * ordered.Length) - 1];

    public static Statistics From(IReadOnlyList<Dispatch> log)
    {
        if (log.Count == 0) throw new ArgumentException("Журнал пуст.", nameof(log));
        var waits = log.Where(x => x.Job.IsLarge).Select(x => x.WaitMs).Order().ToArray();
        int covered = log.Count(x =>
            x.Job.Request.LowerMs <= x.Job.ServiceMs && x.Job.ServiceMs <= x.Job.Request.UpperMs);

        return new Statistics(
            log.Average(x => x.LatencyMs),
            log.Average(x => x.WaitMs),
            log.Max(x => x.FinishMs) - log.Min(x => x.Job.Request.ArrivalMs),
            waits.Length, Quantile(waits, 0.95), Quantile(waits, 0.99),
            log.Average(x => Math.Abs(x.Job.Request.PredictionMs - x.Job.ServiceMs)),
            (double)covered / log.Count,
            OvertakeStats.From(log),
            log.Count(x => x.Reason == Reason.Aging),
            log.Average(x => x.DecisionTicks) * 1_000_000 / Stopwatch.Frequency);
    }
}
