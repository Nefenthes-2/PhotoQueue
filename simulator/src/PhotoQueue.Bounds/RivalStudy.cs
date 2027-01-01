using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PhotoQueue.Core;
using PhotoQueue.Sim;

namespace PhotoQueue.Bounds;

public sealed record RivalDesign(int Jobs, int BatchSize, int BatchStepMs, int Workers, double Load,
    double Sigma, double LargeShare, double Coverage, int CalibrationCount, int Threshold, int WindowMs,
    int ToleranceMs, int TrainSeed, int TrainCount, int CheckSeed, int CheckCount, int GridSeed, int GridCount,
    int[] GridWorkers, double[] GridLoads, double[] GridSigmas, int[] Thresholds, int[] ScalesMs,
    int[] AgeHundredths, int Memory, int CeilingMs, int[] Blocks, int[] ReservesMs, int LongJobs)
{
    public static RivalDesign Read(string path)
    {
        var c = JsonSerializer.Deserialize<RivalDesign>(File.ReadAllText(path), ExperimentConfig.JsonOptions);
        if (c is not { Jobs: 1000, BatchSize: 10, BatchStepMs: 1, Workers: 2, Load: .97, Sigma: .45,
            LargeShare: .2, Coverage: .9, CalibrationCount: 2000, Threshold: 3000, WindowMs: 50, ToleranceMs: 50,
            TrainSeed: 221001, TrainCount: 100, CheckSeed: 231001, CheckCount: 300, GridSeed: 241001, GridCount: 30,
            GridWorkers: [2,4], GridLoads: [.6,.85,.97], GridSigmas: [.15,.45,.9], Memory: 1000, CeilingMs: 12000,
            LongJobs: 10000, Blocks: [1,5,10,20,40,60,80,100], ReservesMs: [500,1000,1500,2000,2500,3000,3500,4000],
            Thresholds: [1500,2000,2400,2600,2800,2900,3000,3100,3200,3300,3400,3500,3750,4000,4500,5000,6000],
            ScalesMs: [50,100,150,200,300,450,600,800,1000,1250,1500,1750,2000,2500,3000,5000,10000],
            AgeHundredths: [2,4,5,10,15,20,30,40,50,75,100,150,200,300,500,1000,2000,5000] })
            throw new ArgumentException("Ожидается зафиксированный план configs/rivals.json.");
        return c;
    }
}

public static class RivalStudy
{
    internal sealed record Mode(string Name, int Workers, double Load, double Sigma, int Count,
        int FirstSeed, int Jobs = 1000, int Batch = 10, int Step = 1, bool Random = false, bool Adjacent = false);

    private static IEnumerable<Mode> Modes(RivalDesign c, bool train)
    {
        var main = new Mode(train ? "train" : "check", c.Workers, c.Load, c.Sigma,
            train ? c.TrainCount : c.CheckCount, train ? c.TrainSeed : c.CheckSeed);
        yield return main;
        if (train) yield break;
        var grid = main with { FirstSeed = c.GridSeed, Count = c.GridCount };
        foreach (int w in c.GridWorkers)
        foreach (double load in c.GridLoads)
        foreach (double sigma in c.GridSigmas)
            yield return grid with { Name = $"w{w}r{load*100:0}s{sigma*100:0}", Workers = w, Load = load, Sigma = sigma };
        yield return grid with { Name = "single", Batch = 1, Step = 0 };
        yield return grid with { Name = "gap51", Step = 51 };
        yield return grid with { Name = "bursts", Random = true };
        yield return grid with { Name = "adjacent", Random = true, Adjacent = true };
        yield return grid with { Name = "long", Jobs = c.LongJobs };
    }

    // Для HRRN добавление единицы и обращение знака сводят максимум к минимуму.
    public static double Hrrn(Pending job, long now) => -(now - job.ArrivalMs) / job.PredictionMs;

    public static double Boost(Pending job, double scale) => PriorityPlan.Boost(job,scale);

    internal sealed record Rule(string Id, string Family, int? Threshold, int Parameter = 0, int Reserve = 0)
    {
        public IReadOnlyList<Dispatch> Run(RivalDesign c, Job[] jobs, int workers)
        {
            if (Family is "HRRN" or "Boost" or "Linear")
            {
                Func<Pending, long, double> rank = Family switch
                {
                    "HRRN" => Hrrn,
                    "Boost" => (j, _) => Boost(j, Parameter),
                    _ => (j, t) => j.PredictionMs - Parameter / 100d * (t - j.ArrivalMs)
                };
                return Simulator.RunByRank(jobs, workers, rank, Threshold);
            }
            Policy policy = Family switch
            {
                "FIFO" => Policy.Fifo, "Interval" => Policy.Interval, "Prefix" => Policy.Prefix, _ => Policy.Spjf
            };
            ProtectionOrder order = Family switch
            {
                "Cohort" => ProtectionOrder.Cohort, "Cutoff50LPT" => ProtectionOrder.CutoffLPT,
                "Cutoff50" or "Peak50" => ProtectionOrder.Cutoff, _ => ProtectionOrder.Oldest
            };
            WaitMemory? memory = Family is "Peak" or "Peak50"
                ? new WaitMemory(Parameter, c.Memory, Reserve, c.CeilingMs) : null;
            return Simulator.Run(jobs, workers, policy, Threshold, measure: false, order: order,
                arrivalWindowMs: order is ProtectionOrder.Cutoff or ProtectionOrder.CutoffLPT ? c.WindowMs : 0,
                memory: memory);
        }
    }

    internal static IEnumerable<Rule> Grid(RivalDesign c)
    {
        yield return new("FIFO", "FIFO", null);
        foreach (int? t in new int?[] { null }.Concat(c.Thresholds.Select(i => (int?)i)))
        {
            string suffix = t is null ? "" : t == c.Threshold ? "+T" : $"@{t}";
            yield return new("SPJF" + suffix, "SPJF", t);
            yield return new("HRRN" + suffix, "HRRN", t);
            foreach (int scale in c.ScalesMs) yield return new($"Boost-{scale}{suffix}", "Boost", t, scale);
            foreach (int a in c.AgeHundredths) yield return new($"Linear-{a}{suffix}", "Linear", t, a);
        }
        foreach (string family in new[] { "Interval", "Prefix", "Cohort", "Cutoff50", "Cutoff50LPT" })
            yield return new(family + "+T", family, c.Threshold);
        foreach (string family in new[] { "Peak", "Peak50" })
        foreach (int b in c.Blocks)
        foreach (int h in c.ReservesMs)
            yield return new($"{family}-{b}-{h}", family, c.Threshold, b, h);
    }

    internal static void Measure(Mode mode, int seed, Rule rule, IReadOnlyList<Dispatch> plan,
        TextWriter runs, TextWriter? trace)
    {
        static long P99(List<long> waits)
        {
            if (waits.Count == 0) throw new InvalidDataException("Пустой класс работ.");
            waits.Sort();
            return waits[(99 * waits.Count + 99) / 100 - 1];
        }
        var large = new List<long>();
        var small = new List<long>();
        long total = 0, max = 0, last = 0, first = long.MaxValue;
        int protectedCount = 0, moves = 0, raised = 0;
        for (int i = 0; i < plan.Count; i++)
        {
            var d = plan[i];
            (d.Job.IsLarge ? large : small).Add(d.WaitMs);
            first = Math.Min(first, d.Job.Request.ArrivalMs);
            total += d.LatencyMs;
            max = Math.Max(max, d.WaitMs);
            last = Math.Max(last, d.FinishMs);
            if (d.ProtectedRemaining > 0) { protectedCount++; if (d.Overtaken) moves++; }
            if (d.MemoryThresholdMs > rule.Threshold) raised++;
            trace?.WriteLine($"{mode.Name},{rule.Id},{i+1},{d.Job.Request.Id},{d.StartMs},{d.Worker}," +
                $"{d.Assigned.Count},{d.ProtectedRemaining},{d.MemoryThresholdMs}");
        }
        runs.WriteLine($"{mode.Name},{seed},{rule.Id},{plan.Count},{large.Count},{total},{P99(large)}," +
            $"{P99(small)},{max},{last-first},{protectedCount},{moves},{raised}");
    }

    public static void Run(string phase, string config, string output, string[] chosen)
    {
        bool train = phase == "train";
        if (phase is not ("train" or "check") || train != (chosen.Length == 0))
            throw new ArgumentException("Для контроля передайте список, зафиксированный на подборе.");
        RivalDesign c = RivalDesign.Read(config);
        var all = Grid(c).ToDictionary(rule => rule.Id);
        if (chosen.Distinct().Count() != chosen.Length || chosen.Any(id => !all.ContainsKey(id)))
            throw new ArgumentException("Неизвестный или повторяющийся метод.");
        Rule[] rules = train ? all.Values.ToArray() : chosen.Select(id => all[id]).ToArray();
        var folder = Directory.CreateDirectory(output).FullName;
        if (Directory.EnumerateFileSystemEntries(folder).Any()) throw new IOException("Нужна новая или пустая папка.");
        string At(string name) => Path.Combine(folder, name);
        StreamWriter Create(string name) => new(new FileStream(At(name), FileMode.CreateNew), new UTF8Encoding(false));
        File.Copy(config, At("config.json"));
        int count = 0;
        using (var runs = Create("runs.csv"))
        using (var inputs = Create("jobs.csv"))
        using (var trace = Create("trace.csv"))
        using (var table = Create("rules.csv"))
        {
            table.WriteLine("method,family,threshold_ms,parameter,reserve_ms");
            foreach (var r in rules) table.WriteLine($"{r.Id},{r.Family},{r.Threshold},{r.Parameter},{r.Reserve}");
            runs.WriteLine("mode,seed,method,jobs,large,sum_ms,p99_ms,small_ms,max_ms,party_ms,protected,moves,raised");
            inputs.WriteLine("mode,seed,id,arrival_ms,service_ms,large,prediction,lower,upper");
            trace.WriteLine("mode,method,step,id,start_ms,worker,position,remaining,memory_threshold_ms");
            foreach (Mode mode in Modes(c, train))
            for (int offset = 0; offset < mode.Count; offset++)
            {
                int seed = mode.FirstSeed + offset;
                Job[] jobs = Workload.Generate(seed, mode.Jobs, mode.Workers, mode.Batch, mode.Load, mode.Sigma,
                    c.Coverage, c.CalibrationCount, c.LargeShare, adjacentSizes: mode.Adjacent,
                    irregularArrivals: mode.Random, batchStepMs: mode.Step).Jobs;
                if (offset == 0)
                    foreach (Job j in jobs)
                    {
                        var p = j.Request;
                        inputs.WriteLine($"{mode.Name},{seed},{p.Id},{p.ArrivalMs},{j.ServiceMs},{(j.IsLarge?1:0)}," +
                            $"{p.PredictionMs},{p.LowerMs},{p.UpperMs}");
                    }
                foreach (Rule rule in rules)
                {
                    var plan = rule.Run(c, jobs, mode.Workers);
                    Measure(mode, seed, rule, plan, runs, offset == 0 ? trace : null);
                    count++;
                }
                if (offset == mode.Count - 1 || (offset + 1) % (train ? 20 : 100) == 0)
                    Console.WriteLine($"{mode.Name} · потоков {offset + 1}/{mode.Count} · всего прогонов {count}");
            }
        }
        var manifest = new
        {
            schema = 1, phase, runs = count, build = typeof(RivalStudy).Module.ModuleVersionId,
            coreBuild = typeof(Scheduler).Module.ModuleVersionId, simBuild = typeof(Workload).Module.ModuleVersionId,
            runtime = Environment.Version.ToString(),
            sha256 = new[] { "config.json", "rules.csv", "jobs.csv", "trace.csv", "runs.csv" }
                .ToDictionary(f => f, f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(At(f)))))
        };
        using var file = new FileStream(At("manifest.json"), FileMode.CreateNew);
        JsonSerializer.Serialize(file, manifest, ExperimentConfig.JsonOptions);
    }
}
