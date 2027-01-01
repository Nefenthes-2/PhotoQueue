using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PhotoQueue.Core;
using PhotoQueue.Sim;

namespace PhotoQueue.Bounds;

public sealed record CeilingDesign(int MainSeed, int ExtraSeed, int Repetitions, int ThresholdMs, int CapMs,
    int WindowMs, int Block, int Memory, int BoostScaleMs, int BoostThresholdMs, double LargeShare,
    double Coverage, int CalibrationCount, int ToleranceMs, string[] Scenarios)
{
    public static CeilingDesign Read(string path)
    {
        var c = JsonSerializer.Deserialize<CeilingDesign>(File.ReadAllText(path), ExperimentConfig.JsonOptions);
        if (c is not { MainSeed:251001, ExtraSeed:261001, Repetitions:300, ThresholdMs:3000,
            CapMs:6000, WindowMs:50, Block:10, Memory:1000, BoostScaleMs:1500, BoostThresholdMs:4000,
            LargeShare:.2, Coverage:.9, CalibrationCount:2000, ToleranceMs:50,
            Scenarios:["check","long","switch","bursts","adjacent","four","moderate","gap51","noisy","single"] })
            throw new ArgumentException("Ожидается фиксированный план configs/ceiling.json.");
        return c;
    }

    public Job[] Stream(string mode, int seed)
    {
        int count = mode is "long" or "switch" ? 10000 : 1000;
        var jobs = Workload.Generate(seed, count, mode == "four" ? 4 : 2, mode == "single" ? 1 : 10,
            mode == "moderate" ? .85 : .97, mode == "noisy" ? .9 : .45, Coverage, CalibrationCount, LargeShare,
            adjacentSizes: mode == "adjacent", irregularArrivals: mode is "bursts" or "adjacent",
            batchStepMs: mode == "gap51" ? 51 : mode == "single" ? 0 : 1).Jobs;
        if (mode == "switch")
        {
            double period = 10*Workload.MeanServiceMs(LargeShare)/2;
            for (int i = 0; i < jobs.Length; i++)
            {
                int group = i / 10;
                int high = Math.Clamp(group - 300, 0, 300);
                double instant = period * ((group - high) / .60 + high / 1.10);
                long arrival = (long)Math.Round(instant, MidpointRounding.AwayFromZero) + i%10;
                jobs[i] = jobs[i] with { Request = jobs[i].Request with { ArrivalMs = arrival } };
            }
        }
        return jobs;
    }
}

public static class CeilingStudy
{
    private static readonly string[] Names =
    [
        "SPJF+T", "Boost-1500@4000", "Peak50-2T", "Peak50-4T", "Peak-2T", "Cutoff50+T",
        "Boost-1250@4000", "FIFO", "SPJF", "Boost-1500"
    ];

    public static PriorityPlan Plan(CeilingDesign c, int hardBoundMs=1800) =>
        new(c.ThresholdMs,c.CapMs,c.WindowMs,c.Block,c.Memory,c.BoostScaleMs,c.BoostThresholdMs,hardBoundMs);

    public static long Quantile(List<long> waits)
    {
        if (waits.Count == 0) throw new InvalidDataException("Пустой класс.");
        waits.Sort();
        return waits[(99*waits.Count+99)/100-1];
    }

    internal static void Headers(TextWriter runs, TextWriter jobs, TextWriter trace, TextWriter blocks)
    {
        runs.WriteLine("mode,seed,method,jobs,large,sum_ms,p99_ms,small_ms,max_ms,party_ms,protected,moves,raised,old,late");
        jobs.WriteLine("mode,seed,id,arrival_ms,service_ms,large,prediction,lower,upper");
        trace.WriteLine("mode,method,step,id,start_ms,worker,position,remaining,memory_threshold_ms,age_ms");
        blocks.WriteLine("mode,seed,method,block,large,p99_ms");
    }

    internal static void Inputs(TextWriter jobs, string mode, int seed, Job[] data)
    {
        foreach (var job in data)
        {
            var p = job.Request;
            jobs.WriteLine($"{mode},{seed},{p.Id},{p.ArrivalMs},{job.ServiceMs},{(job.IsLarge?1:0)}," +
                $"{p.PredictionMs},{p.LowerMs},{p.UpperMs}");
        }
    }

    internal static void Measure(string mode, int seed, string id, Job[] input, IReadOnlyList<Dispatch> plan,
        CeilingDesign c, TextWriter output, TextWriter blocks, TextWriter? trace, bool enforceCap = true)
    {
        var large = new List<long>();
        var small = new List<long>();
        var groups = Enumerable.Range(0,input.Length/1000).Select(_ => new List<long>()).ToArray();
        var issued = new bool[input.Length];
        long total = 0, max = 0, finish = 0;
        int protectedCount = 0, moves = 0, raised = 0, old = 0, late = 0, first = 0;
        for (int i = 0; i < plan.Count; i++)
        {
            var d = plan[i];
            int pos = d.Job.Request.Id-1;
            if (d.Job.IsLarge)
            {
                large.Add(d.WaitMs);
                groups[pos/1000].Add(d.WaitMs);
            }
            else small.Add(d.WaitMs);
            total += d.LatencyMs;
            max = Math.Max(max, d.WaitMs);
            finish = Math.Max(finish, d.FinishMs);
            if (d.MemoryThresholdMs > c.ThresholdMs) raised++;
            if (d.ProtectedRemaining != 0) { protectedCount++; if (d.Overtaken) moves++; }

            // Порядок идентификаторов совпадает с порядком поступления. Вычисляем
            // возраст старейшего независимо от записанной позиции выбранной работы.
            while (issued[first]) first++;
            long age = d.StartMs - input[first].Request.ArrivalMs;
            if (age >= c.CapMs)
            {
                old++;
                if (pos != first) late++;
            }
            if (issued[pos] || (pos != first) != d.Overtaken)
                throw new InvalidDataException("Неверный порядок запусков.");
            issued[pos] = true;
            trace?.WriteLine($"{mode},{id},{i+1},{pos+1},{d.StartMs},{d.Worker},{d.Assigned.Count}," +
                $"{d.ProtectedRemaining},{d.MemoryThresholdMs},{age}");
        }
        if (enforceCap && id is not ("Peak50-4T" or "SPJF" or "Boost-1500") && late != 0)
            throw new InvalidDataException("Обгон старейшего после 2T.");
        output.WriteLine($"{mode},{seed},{id},{input.Length},{large.Count},{total},{Quantile(large)}," +
            $"{Quantile(small)},{max},{finish-input[0].Request.ArrivalMs},{protectedCount},{moves},{raised},{old},{late}");
        for (int i = 0; i < groups.Length; i++)
            blocks.WriteLine($"{mode},{seed},{id},{i+1},{groups[i].Count},{Quantile(groups[i])}");
    }

    public static void Run(string config, string output)
    {
        CeilingDesign c = CeilingDesign.Read(config);
        PriorityPlan plan = Plan(c);
        var folder = Directory.CreateDirectory(output).FullName;
        if (Directory.EnumerateFileSystemEntries(folder).Any()) throw new IOException("Нужна новая или пустая папка.");
        string At(string name) => Path.Combine(folder, name);
        StreamWriter Create(string name) => new(new FileStream(At(name), FileMode.CreateNew), new UTF8Encoding(false));
        File.Copy(config, At("config.json"));
        int count = 0;
        using (var runs = Create("runs.csv"))
        using (var jobs = Create("jobs.csv"))
        using (var trace = Create("trace.csv"))
        using (var blocks = Create("blocks.csv"))
        {
            Headers(runs, jobs, trace, blocks);
            foreach (string mode in c.Scenarios)
            {
                for (int i = 0; i < c.Repetitions; i++)
                {
                    int seed = (mode == "check" ? c.MainSeed : c.ExtraSeed) + i;
                    var data = c.Stream(mode,seed);
                    if (i == 0) Inputs(jobs,mode,seed,data);
                    foreach (string name in Names)
                    {
                        var log = plan.Run(name,data,mode == "four" ? 4 : 2);
                        Measure(mode,seed,name,data,log,c,runs,blocks,i==0 ? trace : null);
                        count++;
                    }
                }
                Console.WriteLine($"{mode} · всего прогонов {count}");
            }
        }
        var manifest = new
        {
            schema = 1, runs = count, build = typeof(CeilingStudy).Module.ModuleVersionId,
            coreBuild = typeof(Scheduler).Module.ModuleVersionId, simBuild = typeof(Workload).Module.ModuleVersionId,
            runtime = Environment.Version.ToString(),
            sha256 = new[] { "config.json", "jobs.csv", "trace.csv", "runs.csv", "blocks.csv" }
                .ToDictionary(f => f, f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(At(f)))))
        };
        using var file = new FileStream(At("manifest.json"), FileMode.CreateNew);
        JsonSerializer.Serialize(file, manifest, ExperimentConfig.JsonOptions);
    }
}
