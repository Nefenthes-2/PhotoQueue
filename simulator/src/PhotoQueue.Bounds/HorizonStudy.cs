using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PhotoQueue.Core;
using PhotoQueue.Sim;

namespace PhotoQueue.Bounds;

/// <summary>Проверка выбранного варианта после настройки оппонента на той же длине потока.</summary>
public sealed record HorizonDesign(int TrainSeed, int TrainCount, int LongSeed, int ShortSeed, int CheckCount,
    int Jobs, int ShortJobs, int Workers, int BatchSize, int BatchStepMs, double Load, double Sigma, int ToleranceMs,
    int RobustSeed, int RobustResamples, string Reference, string Target, string ShortControl, string[] Fixed)
{
    internal static HorizonDesign Read(string path)
    {
        var p = JsonSerializer.Deserialize<HorizonDesign>(File.ReadAllText(path), ExperimentConfig.JsonOptions);
        if (p is not { TrainSeed: 311001, TrainCount: 100, LongSeed: 321001, ShortSeed: 331001, CheckCount: 300,
            Jobs: 10000, ShortJobs: 1000, Workers: 2, BatchSize: 10, BatchStepMs: 1, Load: .97, Sigma: .45,
            ToleranceMs: 50, RobustSeed: 3122026, RobustResamples: 20000, Reference: "SPJF+T", Target: "JobUpper",
            ShortControl: "Boost-1500@4000", Fixed: ["FIFO","SPJF","SPJF+T","Interval+T","Prefix+T",
                "Boost-1500@4000","Cutoff50+T","Peak50-2T","JobUpper","NextUpper"] })
            throw new ArgumentException("Ожидается фиксированный план configs/horizon.json.");
        return p;
    }
}

public static class HorizonStudy
{
    private static StreamWriter Create(string folder, string file) =>
        new(new FileStream(Path.Combine(folder, file), FileMode.CreateNew), new UTF8Encoding(false));

    private static int Train(string folder, HorizonDesign h, RivalDesign c, CeilingDesign limits, RivalStudy.Rule[] grid)
    {
        // Один и тот же симулятор и порядок обхода сетки. Распараллелены только независимые
        // повторы. Порядок записи определяет номер потока, а не момент завершения расчёта.
        var mode = new RivalStudy.Mode("train", h.Workers, h.Load, h.Sigma, h.TrainCount, h.TrainSeed, h.Jobs);
        var rows = new string[h.TrainCount];
        int done = 0;
        var options = new ParallelOptions { MaxDegreeOfParallelism = 3 };
        Parallel.For(0, h.TrainCount, options, i =>
        {
            int seed = h.TrainSeed+i;
            Job[] jobs = limits.Stream("long",seed);
            using var output = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
            foreach (var rule in grid)
            {
                var log = rule.Run(c,jobs,h.Workers);
                RivalStudy.Measure(mode,seed,rule,log,output,null);
            }
            rows[i] = output.ToString();
            int number = Interlocked.Increment(ref done);
            if (number % 5 == 0) Console.WriteLine($"Подбор · {number}/{h.TrainCount} потоков по {grid.Length} правил");
        });
        using var runs = Create(folder, "runs.csv");
        runs.WriteLine("mode,seed,method,jobs,large,sum_ms,p99_ms,small_ms,max_ms,party_ms,protected,moves,raised");
        foreach (var row in rows) runs.Write(row);
        using var rules = Create(folder, "rules.csv");
        rules.WriteLine("method,family,threshold_ms,parameter,reserve_ms");
        foreach (var rule in grid)
            rules.WriteLine($"{rule.Id},{rule.Family},{rule.Threshold},{rule.Parameter},{rule.Reserve}");
        return h.TrainCount * grid.Length;
    }

    private static int Check(string folder, HorizonDesign h, RivalDesign c, CeilingDesign limits,
        Dictionary<string,RivalStudy.Rule> grid, string[] methods)
    {
        var plan = CeilingStudy.Plan(limits);
        using var runs = Create(folder,"runs.csv");
        using var blocks = Create(folder,"blocks.csv");
        using var jobs = Create(folder,"jobs.csv");
        using var trace = Create(folder,"trace.csv");
        using var risk = Create(folder,"risk.csv");
        using var probes = Create(folder,"probes.csv");
        using var waits = Create(folder,"late.csv");
        CeilingStudy.Headers(runs,jobs,trace,blocks);
        probes.WriteLine("mode,method,step,candidate,age_ms,delay_ms,allowed");
        risk.WriteLine("mode,seed,method,first_late,deferred,crossings,excess_ms,largest_ms,tests,refusals,missed,violations");
        waits.WriteLine("mode,seed,method,over_ms,late,large_late");
        int count = 0;
        foreach (var (mode, firstSeed, n) in new[] {
                     ("replay",h.TrainSeed,1), ("long",h.LongSeed,h.CheckCount), ("short",h.ShortSeed,h.CheckCount) })
        {
            for (int i=0; i<n; i++)
            {
                int seed = firstSeed+i;
                var input = limits.Stream(mode == "short" ? "check" : "long",seed);
                if (i==0) CeilingStudy.Inputs(jobs,mode,seed,input);
                foreach (string id in methods)
                {
                    bool standard = grid.TryGetValue(id,out var rule);
                    var log = standard ? rule!.Run(c,input,h.Workers) : plan.Run(id,input,h.Workers);
                    bool capped = !standard || rule!.Threshold is not null || id=="FIFO";
                    CeilingStudy.Measure(mode,seed,id,input,log,limits,runs,blocks,i==0?trace:null,capped);
                    if (id is "JobUpper" or "NextUpper" or "Peak50-2T")
                        GuardStudy.Risk(mode,seed,id,limits.CapMs,input,log,risk,i==0?probes:null);
                    int late = 0, largeLate = 0;
                    foreach (var d in log)
                        if (d.WaitMs > limits.CapMs)
                        {
                            late++;
                            if (d.Job.IsLarge) largeLate++;
                        }
                    waits.WriteLine($"{mode},{seed},{id},{limits.CapMs},{late},{largeLate}");
                    count++;
                }
                if ((i+1)%100==0 || i+1==n) Console.WriteLine($"{mode} · {i+1}/{n} · всего прогонов {count}");
            }
        }
        return count;
    }

    public static void Run(string phase, string config, string gridFile, string limitsFile, string output,
        string[] names)
    {
        var h = HorizonDesign.Read(config);
        var c = RivalDesign.Read(gridFile);
        var limits = CeilingDesign.Read(limitsFile);
        var grid = RivalStudy.Grid(c).Where(r=>r.Family is "FIFO" or "SPJF" or "HRRN" or "Boost" or "Linear")
            .ToDictionary(r=>r.Id);
        if (grid.Count!=667 || c.LongJobs!=h.Jobs || c.Jobs!=h.ShortJobs || limits.ToleranceMs!=h.ToleranceMs)
            throw new InvalidDataException("Параметры подбора изменены.");
        if (phase is not ("train" or "check") || (phase=="train" && names.Length>0) ||
            (phase=="check" && (!names.Take(h.Fixed.Length).SequenceEqual(h.Fixed) ||
             names.Distinct().Count()!=names.Length || names.Skip(h.Fixed.Length).Any(k=>!grid.ContainsKey(k)))))
            throw new ArgumentException("Проверьте фазу и зафиксированный список методов.");
        string folder = Directory.CreateDirectory(output).FullName;
        if (Directory.EnumerateFileSystemEntries(folder).Any()) throw new IOException("Нужна новая или пустая папка.");
        string At(string name) => Path.Combine(folder,name);
        File.Copy(config,At("config.json"));
        File.Copy(gridFile,At("grid.json"));
        File.Copy(limitsFile,At("ceiling.json"));
        int runs = phase == "train" ? Train(folder,h,c,limits,grid.Values.ToArray())
            : Check(folder,h,c,limits,grid,names);
        var files = new[] { "config.json","grid.json","ceiling.json","runs.csv" }
            .Concat(phase=="train" ? new[] { "rules.csv" } :
                new[] { "jobs.csv","trace.csv","blocks.csv","late.csv","risk.csv","probes.csv" });
        var manifest = new {
            schema=1, phase, runs, build=typeof(HorizonStudy).Module.ModuleVersionId,
            coreBuild=typeof(Scheduler).Module.ModuleVersionId, simBuild=typeof(Workload).Module.ModuleVersionId,
            runtime=Environment.Version.ToString(),
            sha256=files.ToDictionary(f=>f, f=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(At(f)))))
        };
        using var stream = new FileStream(At("manifest.json"),FileMode.CreateNew);
        JsonSerializer.Serialize(stream,manifest,ExperimentConfig.JsonOptions);
    }
}
