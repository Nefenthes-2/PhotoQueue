using System.Diagnostics;

namespace Scheduling;

public readonly record struct Sample(Ticket Ticket, int Service, bool Large);
public readonly record struct Assignment(int Order, int Id, int Worker, long Start, long End, long Arrival,
    int Queue, int Position, string Reason, double Rank, double Prediction, double Lower, double Upper,
    bool Large, int Candidate, int GroupSize);
public record Scenario(int Count = 10000, int Seed = 361001, int Workers = 2,
    double Load = .97, double Sigma = .45, double LargeShare = .2, int Burst = 10,
    int Repeats = 1, bool Irregular = false, bool Adjacent = false)
{
    public void Validate()
    {
        if (Workers is < 1 or > 8 || Seed is < 0 or > 2_000_000_000 ||
            Count is < 1 or > 100_000 || Repeats is < 1 or > 1000 || (long)Count * Repeats > 10_000_000 ||
            Load is < .1 or > 1.5 || Sigma is < 0 or > 1.5 || LargeShare is < 0 or > 1 ||
            !double.IsFinite(Load + Sigma + LargeShare) || Burst is < 1 or > 100)
            throw new ArgumentException("Проверьте параметры. Допустимо до 100 000 заданий за прогон и 10 млн за серию.");
    }

    // Same independent random streams, interval calibration and one-millisecond
    // intra-batch spacing as PhotoQueue.Sim.Workload and ConfirmStudy.
    public Sample[] Generate(int iteration = 0)
    {
        Validate();
        var seeds = new Random(checked(Seed + iteration));
        var durations = new Random(seeds.Next());
        var errors = new Random(seeds.Next());
        var calibration = new Random(seeds.Next());
        seeds.Next();
        var periods = new Random(seeds.Next());
        static double Normal(Random r) =>
            Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(Math.Tau * r.NextDouble());
        var deviations = new double[2000];
        for (int i = 0; i < deviations.Length; i++) deviations[i] = Math.Abs(Sigma * Normal(calibration));
        Array.Sort(deviations);
        double lower = Math.Exp(-deviations[1799]), upper = Math.Exp(deviations[1799]);
        double mean = Adjacent ? (1 - LargeShare) * 240 + LargeShare * 940
            : (1 - LargeShare) * 150 + LargeShare * 1300;
        double period = Burst * mean / (Load * Workers);
        double latest = 0;
        var samples = new Sample[Count];
        bool ordered = true;
        for (int i = 0; i < samples.Length; i++)
        {
            bool large = durations.NextDouble() < LargeShare;
            int service = Adjacent ? (large ? durations.Next(401, 1480) : durations.Next(80, 401))
                : (large ? durations.Next(800, 1801) : durations.Next(80, 221));
            if (i > 0 && i % Burst == 0)
                latest = Irregular ? latest - period * Math.Log(1 - periods.NextDouble()) : i / Burst * period;
            long time = (long)Math.Round(latest, MidpointRounding.AwayFromZero) + i % Burst;
            double prediction = service * Math.Exp(Sigma * Normal(errors));
            samples[i] = new(new(i + 1, time, prediction, prediction * lower, prediction * upper), service, large);
            if (i > 0 && time < samples[i - 1].Ticket.Arrival) ordered = false;
        }
        if (!ordered)
            samples = samples.OrderBy(x => x.Ticket.Arrival).ThenBy(x => x.Ticket.Id)
                .Select((s, i) => s with { Ticket = s.Ticket with { Id = i + 1 } }).ToArray();
        return samples;
    }
}

public record Measurements(int Count, double Mean, double Wait, double P95, double? LargeP99,
    double? LargeWait, int LargeCount, int Late, int LargeLate, double Duration, double MaxWait,
    int Reordered, int Protected, double AvgQueue);

public sealed record RunResult(Measurements Metrics, List<Assignment> Trace, double Elapsed);

public static class Experiment
{
    // Samples must be in acceptance order, with consecutive ids starting at 1.
    public static RunResult Run(Sample[] input, int workers, string policy, int traceLimit = 0,
        CancellationToken token = default)
    {
        if (input.Length == 0 || workers is < 1 or > 8) throw new ArgumentException("Нет заданий или исполнителей.");
        var watch = Stopwatch.StartNew();
        var free = new long[workers];
        var queue = new ReadyQueue(policy);
        var trace = new List<Assignment>(Math.Min(input.Length, traceLimit));
        var stats = new Statistics(input.Length);
        int next = 0;
        while (stats.Count < input.Length)
        {
            token.ThrowIfCancellationRequested();
            long now = free.Min();
            if (queue.Count == 0) now = Math.Max(now, input[next].Ticket.Arrival);
            while (next < input.Length && input[next].Ticket.Arrival <= now)
            {
                if (input[next].Ticket.Id != next + 1) throw new ArgumentException("Неверная нумерация.");
                queue.Add(input[next++].Ticket);
            }
            for (int w = 0; w < workers && queue.Count > 0; w++)
            {
                if (free[w] > now) continue;
                var pick = queue.Peek(now);
                queue.Pop(pick);
                var t = pick.Ticket;
                // The duration is first read AFTER committing the dispatch.
                Sample job = input[t.Id - 1];
                free[w] = checked(now + job.Service);
                stats.Add(t.Arrival, now, free[w], job.Large, pick.Position, pick.ProtectedCount, pick.Length);
                if (trace.Count < traceLimit)
                    trace.Add(new(stats.Count, t.Id, w + 1, now, free[w], t.Arrival, pick.Length, pick.Position,
                        pick.Reason, pick.Score, t.Prediction, t.Lower, t.Upper, job.Large, pick.CandidateId, pick.ProtectedCount));
            }
        }
        return new(stats.Finish(), trace, watch.Elapsed.TotalMilliseconds);
    }
}

public sealed class Statistics(int capacity)
{
    private readonly double[] waits = new double[capacity], largeWaits = new double[capacity];
    private int large, late, largeLate, ahead, protectedCount;
    private double sum, totalWait, largeSum, last, first = double.MaxValue, length;
    public int Count { get; private set; }

    public void Add(double arrival, double start, double end, bool isLarge, int position, int group, int queue)
    {
        double wait = start - arrival;
        sum += end - arrival;
        first = Math.Min(first, arrival);
        last = Math.Max(last, end);
        totalWait += wait;
        waits[Count++] = wait;
        if (wait > 6000) late++;
        if (isLarge)
        {
            largeWaits[large++] = wait;
            largeSum += wait;
            if (wait > 6000) largeLate++;
        }
        if (position > 0) ahead++;
        if (group > 0) protectedCount++;
        length += queue;
    }

    public Measurements Finish()
    {
        if (Count == 0) throw new InvalidOperationException("Нет завершённых заданий.");
        Array.Sort(waits, 0, Count);
        Array.Sort(largeWaits, 0, large);
        static double Quantile(double[] data, int n, double p) => data[(int)Math.Ceiling(n * p) - 1];
        return new(Count, sum / Count, totalWait / Count, Quantile(waits, Count, .95),
            large == 0 ? null : Quantile(largeWaits, large, .99), large == 0 ? null : largeSum / large,
            large, late, largeLate, last - first, waits[Count - 1], ahead, protectedCount, length / Count);
    }
}
