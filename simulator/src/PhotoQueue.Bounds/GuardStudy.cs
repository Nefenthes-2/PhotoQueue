using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PhotoQueue.Core;
using PhotoQueue.Sim;

namespace PhotoQueue.Bounds;

public sealed record GuardDesign(int MainSeed, int LongSeed, int GridSeed, int Repetitions,
    string[] Modes, string[] Rules, int DeadlineMs, int HardBoundMs)
{
    public static GuardDesign Read(string path)
    {
        var c = JsonSerializer.Deserialize<GuardDesign>(File.ReadAllText(path), ExperimentConfig.JsonOptions);
        if (c is not { MainSeed:271001, LongSeed:281001, GridSeed:291001, Repetitions:300,
            Modes:["check","long","noisy","four","bursts","adjacent"],
            Rules:["SPJF+T","Boost-1500@4000","Peak50-2T","Point","JobUpper","NextUpper","Wide","Hard"],
            DeadlineMs:6000, HardBoundMs:1800 })
            throw new ArgumentException("Ожидается фиксированный план configs/guard.json.");
        return c;
    }
}

public static class GuardStudy
{
    internal static void Risk(string mode, int seed, string id, int deadlineMs, Job[] jobs,
        IReadOnlyList<Dispatch> log, TextWriter output, TextWriter? probes)
    {
        var r=HeadRisk.Measure(id,deadlineMs,jobs,log,probes is null ? null :
            (i,p)=>probes.WriteLine($"{mode},{id},{i},{p.CandidateId},{p.AgeMs},{p.DelayMs},{(p.Allowed?1:0)}"));
        output.WriteLine($"{mode},{seed},{id},{r.FirstLate},{r.Deferred},{r.Crossings},{r.ExcessMs},{r.LargestMs}," +
            $"{r.Tests},{r.Refusals},{r.Missed},{r.Violations}");
    }

    public static void Run(string config, string priorConfig, string output)
    {
        GuardDesign c=GuardDesign.Read(config);
        CeilingDesign prior=CeilingDesign.Read(priorConfig);
        PriorityPlan plan=CeilingStudy.Plan(prior,c.HardBoundMs);
        var folder=Directory.CreateDirectory(output).FullName;
        if (Directory.EnumerateFileSystemEntries(folder).Any()) throw new IOException("Нужна новая или пустая папка.");
        string At(string name) => Path.Combine(folder,name);
        StreamWriter Create(string name) => new(new FileStream(At(name),FileMode.CreateNew),new UTF8Encoding(false));
        File.Copy(config,At("config.json"));
        File.Copy(priorConfig,At("ceiling.json"));
        int count=0;
        using (var runs=Create("runs.csv"))
        using (var blocks=Create("blocks.csv"))
        using (var inputs=Create("jobs.csv"))
        using (var trace=Create("trace.csv"))
        using (var probes=Create("probes.csv"))
        using (var risk=Create("risk.csv"))
        {
            CeilingStudy.Headers(runs,inputs,trace,blocks);
            probes.WriteLine("mode,method,step,candidate,age_ms,delay_ms,allowed");
            risk.WriteLine("mode,seed,method,first_late,deferred,crossings,excess_ms,largest_ms,tests,refusals,missed,violations");
            foreach (string mode in c.Modes)
            {
                for (int i=0;i<c.Repetitions;i++)
                {
                    int seed=(mode=="check"?c.MainSeed:mode=="long"?c.LongSeed:c.GridSeed)+i;
                    Job[] jobs=prior.Stream(mode,seed);
                    if (i==0) CeilingStudy.Inputs(inputs,mode,seed,jobs);
                    foreach (string id in c.Rules)
                    {
                        var log=plan.Run(id,jobs,mode=="four"?4:2);
                        CeilingStudy.Measure(mode,seed,id,jobs,log,prior,runs,blocks,i==0?trace:null);
                        Risk(mode,seed,id,c.DeadlineMs,jobs,log,risk,i==0?probes:null);
                        count++;
                    }
                }
                Console.WriteLine($"{mode} · всего прогонов {count}");
            }
        }
        var manifest=new
        {
            schema=1, runs=count, build=typeof(GuardStudy).Module.ModuleVersionId,
            coreBuild=typeof(Scheduler).Module.ModuleVersionId, simBuild=typeof(Workload).Module.ModuleVersionId,
            runtime=Environment.Version.ToString(),
            sha256=new[] { "config.json","ceiling.json","runs.csv","jobs.csv","trace.csv","blocks.csv","probes.csv","risk.csv" }
                .ToDictionary(f=>f, f=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(At(f)))))
        };
        using var file=new FileStream(At("manifest.json"),FileMode.CreateNew);
        JsonSerializer.Serialize(file,manifest,ExperimentConfig.JsonOptions);
    }
}
