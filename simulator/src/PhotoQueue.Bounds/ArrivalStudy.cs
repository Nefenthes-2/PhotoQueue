using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PhotoQueue.Core;
using PhotoQueue.Sim;

namespace PhotoQueue.Bounds;

/// <summary>Фиксированная проверка чувствительности к точному совпадению времени приёма.</summary>
public sealed record ArrivalDesign(int Jobs, int Repetitions, int FirstSeed, int Workers, int BatchSize,
    double Load, double Sigma, double Coverage, int CalibrationCount, long MaxWaitMs, double LargeShare,
    int WindowMs, int[] GapsMs, string[] RandomOffsets)
{
    public static ArrivalDesign Read(string path)
    {
        var c = JsonSerializer.Deserialize<ArrivalDesign>(File.ReadAllText(path), ExperimentConfig.JsonOptions);
        if (c is not { Jobs: 1000, Repetitions: 300, FirstSeed: 211001, Workers: 2, BatchSize: 10,
            Load: 0.97, Sigma: 0.45, Coverage: 0.9, CalibrationCount: 2000, MaxWaitMs: 3000,
            LargeShare: 0.2, WindowMs: 50, GapsMs: [0,1,5,20,50,51,100],
            RandomOffsets: ["jitter","bursts","adjacent"] })
            throw new ArgumentException("Для проверки зафиксированы параметры configs/arrivals.json.");
        return c;
    }

    // Вне планировщика сохраняем исходный номер и сдвиг для сопоставления фотографий.
    public (Job[] Jobs, int[] OriginalIds, int[] Offsets) Generate(int seed, int? gap, bool irregular, bool adjacent)
    {
        if (gap is < 0) throw new ArgumentOutOfRangeException(nameof(gap));
        var input = Workload.Generate(seed, Jobs, Workers, BatchSize, Load, Sigma, Coverage, CalibrationCount,
            LargeShare, adjacentSizes: adjacent, irregularArrivals: irregular).Jobs;
        // Первые пять потоков отведены под исходные длительности, ошибки, две
        // калибровочные выборки и периоды поступления в Workload.
        var seeds = new Random(seed);
        for (int i = 0; i < 5; i++) seeds.Next();
        var offsets = new Random(seeds.Next());
        var shifted = new (Job Job, int Offset)[input.Length];
        for (int i = 0; i < input.Length; i++)
        {
            var j = input[i];
            int shift = gap is int step ? checked(i % BatchSize * step) : offsets.Next(WindowMs + 1);
            var arrival = checked(j.Request.ArrivalMs + shift);
            shifted[i] = (j with { Request = j.Request with { ArrivalMs = arrival } }, shift);
        }
        var sorted = shifted.OrderBy(x => x.Job.Request.ArrivalMs).ThenBy(x => x.Job.Request.Id).ToArray();
        var data = sorted.Select((x, i) => x.Job with { Request = x.Job.Request with { Id = i + 1 } }).ToArray();
        return (data, sorted.Select(x => x.Job.Request.Id).ToArray(), sorted.Select(x => x.Offset).ToArray());
    }
}

public static class ArrivalStudy
{
    private sealed record Rule(string Name, Policy Policy = Policy.Spjf,
        ProtectionOrder Order = ProtectionOrder.Oldest, bool Window = false, bool Pair = false);

    private static readonly Rule[] Rules =
    [
        new("FIFO", Policy.Fifo), new("Interval+T", Policy.Interval), new("Prefix+T", Policy.Prefix),
        new("SPJF+T"), new("Cutoff+T", Order: ProtectionOrder.Cutoff),
        new("Cutoff50+T", Order: ProtectionOrder.Cutoff, Window: true),
        new("CutoffLPT+T", Order: ProtectionOrder.CutoffLPT),
        new("Cutoff50LPT+T", Order: ProtectionOrder.CutoffLPT, Window: true),
        new("Cohort+T", Order: ProtectionOrder.Cohort), new("CohortPrefix+T", Order: ProtectionOrder.CohortPrefix),
        new("Pair", Pair: true)
    ];

    private static Launch[] Assign(ArrivalDesign design, Job[] data, Rule rule, out Outcome? check)
    {
        if (rule.Pair)
        {
            var trace = new List<Launch>(data.Length);
            // У Pair горизонт зависит от размера группы. Фиксированный H не используется.
            check = Trial.Execute(data, Variant.Pair, design.MaxWaitMs, 0, new Diagnostics(), trace: trace);
            return trace.ToArray();
        }
        check = null;
        return Simulator.Run(data, design.Workers, rule.Policy,
            rule.Policy == Policy.Fifo ? null : design.MaxWaitMs, measure: false,
            order: rule.Order, arrivalWindowMs: rule.Window ? design.WindowMs : 0)
            .Select(d => new Launch(d.Job.Request.Id, d.StartMs, d.Worker, d.Assigned.Count, d.ProtectedRemaining))
            .ToArray();
    }

    private static void Compare(Launch[] a, Launch[] b)
    {
        if (!a.SequenceEqual(b)) throw new InvalidDataException("Нарушена эквивалентность расписаний.");
    }

    private static void Measure(string mode, int seed, string method, Job[] data, Launch[] schedule,
        Outcome? check, TextWriter output, TextWriter? trace)
    {
        var large = new List<long>();
        long sum = 0, max = 0, last = 0;
        int protectedCount = 0, passes = 0, maxGroup = 0;
        long first = data[0].Request.ArrivalMs;
        for (int i = 0; i < schedule.Length; i++)
        {
            var a = schedule[i];
            var job = data[a.Id - 1];
            long wait = a.Start - job.Request.ArrivalMs;
            if (wait < 0) throw new InvalidDataException("Назначение до поступления.");
            sum += wait + job.ServiceMs;
            last = Math.Max(last, a.Start + job.ServiceMs);
            max = Math.Max(max, wait);
            if (job.IsLarge) large.Add(wait);
            if (a.Protected > 0)
            {
                maxGroup = Math.Max(maxGroup, a.Protected);
                protectedCount++;
                if (a.Position > 0) passes++;
            }
            trace?.WriteLine(string.Join(",", mode, seed, method, i + 1, a.Id,
                a.Start, a.Worker, a.Position, a.Protected));
        }
        large.Sort();
        long p99 = large[(int)Math.Ceiling(.99 * large.Count) - 1];
        if (check is Outcome expected && new Outcome(sum, p99, last, passes) != expected)
            throw new InvalidDataException("Итог по журналу не совпадает с парным расчётом.");
        output.WriteLine(string.Join(",", mode, seed, method, data.Length, large.Count, sum,
            p99, max, last - first, protectedCount, passes, maxGroup));
    }

    public static void Run(string config, string output)
    {
        ArrivalDesign design = ArrivalDesign.Read(config);
        var folder = Directory.CreateDirectory(output).FullName;
        if (Directory.EnumerateFileSystemEntries(folder).Any()) throw new IOException("Нужна новая или пустая папка.");
        string At(string name) => Path.Combine(folder, name);
        StreamWriter Create(string name) => new(new FileStream(At(name), FileMode.CreateNew), new UTF8Encoding(false));
        File.Copy(config, At("config.json"));
        int count = 0;
        var modes = design.GapsMs.Select(step => $"gap{step}").Concat(design.RandomOffsets);
        using (var runs = Create("runs.csv"))
        using (var jobs = Create("jobs.csv"))
        using (var trace = Create("trace.csv"))
        {
            runs.WriteLine("mode,seed,method,jobs,large,sum_ms,p99_ms,max_ms,party_ms,protected,protected_moves,max_group");
            jobs.WriteLine("mode,seed,id,source_id,offset_ms,arrival_ms,work_ms,large,prediction,lower,upper");
            trace.WriteLine("mode,seed,method,step,id,start_ms,worker,position,remaining");
            foreach (string mode in modes)
            {
                int? gap = mode.StartsWith("gap", StringComparison.Ordinal) ? int.Parse(mode.AsSpan(3)) : null;
                for (int seed = design.FirstSeed; seed < design.FirstSeed + design.Repetitions; seed++)
                {
                    bool record = seed == design.FirstSeed;
                    var (data, original, offsets) = design.Generate(seed, gap,
                        irregular: mode is "bursts" or "adjacent", adjacent: mode == "adjacent");
                    if (record)
                        for (int i = 0; i < data.Length; i++)
                        {
                            var j = data[i];
                            var p = j.Request;
                            jobs.WriteLine(string.Join(",", mode, seed, p.Id, original[i], offsets[i], p.ArrivalMs,
                                j.ServiceMs, j.IsLarge ? 1 : 0, p.PredictionMs, p.LowerMs, p.UpperMs));
                        }

                    var schedules = new Dictionary<string, Launch[]>();
                    foreach (var r in Rules)
                    {
                        var log = Assign(design, data, r, out Outcome? check);
                        schedules.Add(r.Name, log);
                        Measure(mode, seed, r.Name, data, log, check, runs, record ? trace : null);
                        count++;
                    }
                    if (gap == 0)
                    {
                        Compare(schedules["Cutoff50+T"], schedules["Cutoff+T"]);
                        Compare(schedules["Cutoff50LPT+T"], schedules["CutoffLPT+T"]);
                    }
                    if (gap > 0)
                    {
                        Compare(schedules["Cutoff+T"], schedules["SPJF+T"]);
                        Compare(schedules["CutoffLPT+T"], schedules["SPJF+T"]);
                        if (gap > design.WindowMs)
                        {
                            Compare(schedules["Cutoff50+T"], schedules["SPJF+T"]);
                            Compare(schedules["Cutoff50LPT+T"], schedules["SPJF+T"]);
                        }
                    }
                }
                Console.WriteLine($"{mode} · всего прогонов {count}");
            }
        }
        var manifest = new
        {
            schema = 1, runs = count, build = typeof(ArrivalStudy).Module.ModuleVersionId,
            coreBuild = typeof(Scheduler).Module.ModuleVersionId, simBuild = typeof(Workload).Module.ModuleVersionId,
            runtime = Environment.Version.ToString(),
            sha256 = new[] { "config.json", "jobs.csv", "trace.csv", "runs.csv" }
                .ToDictionary(f => f, f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(At(f)))))
        };
        using var file = new FileStream(At("manifest.json"), FileMode.CreateNew);
        JsonSerializer.Serialize(file, manifest, ExperimentConfig.JsonOptions);
        Console.WriteLine(folder);
    }
}
