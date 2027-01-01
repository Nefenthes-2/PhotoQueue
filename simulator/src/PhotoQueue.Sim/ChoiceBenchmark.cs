using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using PhotoQueue.Core;

namespace PhotoQueue.Sim;

/// <summary>Отдельный замер времени принятия одного решения на заранее созданных очередях.</summary>
public static class ChoiceBenchmark
{
    private const int Seed = 141001, QueueCount = 64, Repetitions = 15, TargetMs = 8;
    private static readonly int[] Lengths = [4, 16, 64, 256];
    private sealed record Rule(string Name, Policy? Policy);
    private static readonly Rule[] Rules =
    [
        new("FIFO", Policy.Fifo), new("SPJF", Policy.Spjf), new("Interval", Policy.Interval),
        new("Prefix", Policy.Prefix), new("MinGain", Policy.MinGain), new("PrefixDirect", null)
    ];

    private readonly record struct Sample(int Passes, long Ticks, uint Checksum, long Allocated)
    {
        public long Calls => (long)QueueCount * Passes;
        public double Ns => Ticks * 1e9 / Stopwatch.Frequency / Calls;
    }

    // Эталон проверяет кандидатов напрямую и не хранит минимум нижних границ.
    public static Decision DirectPrefix(IReadOnlyList<Pending> queue)
    {
        ArgumentNullException.ThrowIfNull(queue);
        if (queue.Count == 0) throw new ArgumentException("Для проверки нужна непустая очередь.", nameof(queue));
        int shortest = 0, best = 0;
        for (int j = 1; j < queue.Count; j++)
        {
            var next = queue[j];
            if (next.PredictionMs < queue[shortest].PredictionMs) shortest = j;
            bool allowed = true;
            for (int i = 0; i < j; i++)
            {
                if (next.UpperMs < queue[i].LowerMs) continue;
                allowed = false;
                break;
            }
            if (allowed && (best == 0 || next.PredictionMs < queue[best].PredictionMs)) best = j;
        }
        if (shortest == 0) return new(0, 0, Reason.Head);
        if (best == 0) return new(0, shortest, Reason.Overlap);
        return new(best, shortest, best == shortest ? Reason.Separated : Reason.Alternative);
    }

    private static List<Pending>[] Queues(Workload sample, int length, bool descending)
    {
        var queues = new List<Pending>[QueueCount];
        for (int i = 0; i < QueueCount; i++)
        {
            var queue = new List<Pending>(length);
            for (int j = 0; j < length; j++)
            {
                if (!descending) queue.Add(sample.Jobs[i * Lengths[^1] + j].Request);
                else
                {
                    double p = 2 * (length - j) + i;
                    queue.Add(new(j + 1, 0, p, p, p));
                }
            }
            if (DirectPrefix(queue) != Scheduler.Choose(queue, 0, Policy.Prefix))
                throw new InvalidOperationException("Решения двух реализаций Prefix различаются.");
            queues[i] = queue;
        }
        return queues;
    }

    private static Sample Measure(List<Pending>[] queues, Policy? policy, MarginCurve curve, int passes)
    {
        uint checksum = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        long begin = Stopwatch.GetTimestamp();
        for (int pass = 0; pass < passes; pass++)
        {
            foreach (var queue in queues)
            {
                var choice = policy is Policy p ? Scheduler.Choose(queue, 0, p, margins: curve) : DirectPrefix(queue);
                checksum = unchecked(checksum * 31 + (uint)(choice.Index + choice.CandidateIndex + (int)choice.Reason));
            }
        }
        long elapsed = Stopwatch.GetTimestamp() - begin;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        return new(passes, elapsed, checksum, allocated);
    }

    public static void Run(string output, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(output);
        if (Directory.EnumerateFileSystemEntries(output).Any())
            throw new IOException("Для замера нужна новая или пустая папка.");
        int count = QueueCount * Lengths[^1];
        var sample = Workload.Generate(Seed, count, 1, count, 0.85, 0.45, 0.90, 2000, compareMethods: true);
        // До первого короткого блока прогреваем все ветви на очередях средней длины.
        foreach (bool ordered in new[] { false, true })
        {
            var warm = Queues(sample, 64, ordered);
            foreach (var rule in Rules)
            {
                token.ThrowIfCancellationRequested();
                _ = Measure(warm, rule.Policy, sample.Curve!, 256);
            }
        }
        string FileName(string name) => Path.Combine(output, name);
        using var timings = new StreamWriter(FileName("samples.csv"));
        using var summary = new StreamWriter(FileName("cost.csv"));
        timings.WriteLine("shape,length,rule,round,position,calls,ticks,ns_per_choice,allocated_bytes,checksum");
        summary.WriteLine("shape,length,rule,median_ns,p10_ns,p90_ns,bytes_per_choice");
        Console.WriteLine("Замер выбора на C# · медиана времени одного решения, нс");
        Console.WriteLine($"{"Очередь",-18} {"n",4}" + string.Concat(Rules.Select(x => $"{x.Name,14}")));
        foreach (bool descending in new[] { false, true })
        foreach (int length in Lengths)
        {
            var queues = Queues(sample, length, descending);
            string shape = descending ? "descending" : "mixed";
            int[] passes = new int[Rules.Length];
            var results = Rules.Select(_ => new List<Sample>(Repetitions)).ToArray();
            for (int i = 0; i < Rules.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                int n = 1;
                // Время подготовки и поиска длины блока не попадает в выборку.
                while (Measure(queues, Rules[i].Policy, sample.Curve!, n).Ticks * 1000d <
                       TargetMs * Stopwatch.Frequency && n < 1 << 18) n *= 2;
                passes[i] = n;
                _ = Measure(queues, Rules[i].Policy, sample.Curve!, n);
            }
            for (int round = 0; round < Repetitions; round++)
            for (int pos = 0; pos < Rules.Length; pos++)
            {
                token.ThrowIfCancellationRequested();
                int i = (round + pos) % Rules.Length;
                var m = Measure(queues, Rules[i].Policy, sample.Curve!, passes[i]);
                if (round > 0 && results[i][0].Checksum != m.Checksum)
                    throw new InvalidOperationException("Результат выбора изменился при повторении.");
                results[i].Add(m);
                timings.WriteLine(FormattableString.Invariant(
                    $"{shape},{length},{Rules[i].Name},{round + 1},{pos + 1},{m.Calls},{m.Ticks},{m.Ns:R},{m.Allocated},{m.Checksum}"));
            }
            Console.Write($"{(descending ? "По убыванию" : "Смешанная"),-18} {length,4}");
            for (int i = 0; i < Rules.Length; i++)
            {
                var values = results[i].Select(m => m.Ns).Order().ToArray();
                double median = values[Repetitions / 2];
                double allocated = (double)results[i].Sum(x => x.Allocated) / results[i].Sum(x => x.Calls);
                summary.WriteLine(FormattableString.Invariant(
                    $"{shape},{length},{Rules[i].Name},{median:R},{values[1]:R},{values[^2]:R},{allocated:R}"));
                Console.Write($"{median,14:F1}");
            }
            Console.WriteLine();
        }
        timings.Flush();
        summary.Flush();
        var info = new
        {
            seed = Seed, queues = QueueCount, lengths = Lengths, repetitions = Repetitions,
            targetMs = TargetMs, stopwatchFrequency = Stopwatch.Frequency,
            os = RuntimeInformation.OSDescription, runtime = RuntimeInformation.FrameworkDescription,
            architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            logicalProcessors = Environment.ProcessorCount,
            build = typeof(Scheduler).Module.ModuleVersionId,
            simBuild = typeof(ChoiceBenchmark).Module.ModuleVersionId
        };
        File.WriteAllText(FileName("environment.json"), JsonSerializer.Serialize(info, ExperimentConfig.JsonOptions));
        Console.WriteLine($"Сохранено в {Path.GetFullPath(output)}");
        Console.WriteLine("Это время выбора в программе. В модельную задержку оно не включено.");
    }
}
