using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PhotoQueue.Core;
using PhotoQueue.Sim;

namespace PhotoQueue.Bounds;

public sealed record ConfirmDesign(int Jobs,int[] Seeds,string[] Modes,int[] Counts,int CutoffMs,
    int ShiftMs,int ScaleMs,int DeadlineMs,int ToleranceMs,string Control,string Target,string[] Names)
{
    internal static ConfirmDesign Read(string path)
    {
        var c=JsonSerializer.Deserialize<ConfirmDesign>(File.ReadAllText(path),ExperimentConfig.JsonOptions);
        if (c is not { Jobs:10000, Seeds:[361001,371001,381001,391001,401001,411001,421001],
            Modes:["main","four","bursts","adjacent","noisy","exact","moderate"],Counts:[1000,100,100,100,100,100,100],
            CutoffMs:250,ShiftMs:8000,ScaleMs:2400,DeadlineMs:6000,ToleranceMs:50,Control:"Boost-5000@6000",
            Target:"Range",Names:["FIFO","SPJF+T","Interval+T","SPJF@6000","Boost-5000@6000",
                                  "Boost-2400@6000","Step","Range"] })
            throw new ArgumentException("Ожидается фиксированный план configs/confirm.json.");
        return c;
    }
}

public static class ConfirmStudy
{
    private static void Compare(string mode,int seed,string id,IReadOnlyList<Dispatch> log,TextWriter output)
    {
        long moves=0,inversions=0,ties=0;
        int choices=0,errors=0;
        foreach (var d in log)
        {
            if (!d.Overtaken) continue;
            choices++;
            moves+=d.Assigned.Count;
            inversions+=d.Assigned.Inversions;
            ties+=d.Assigned.Ties;
            if (d.Assigned.Wrong) errors++;
        }
        output.WriteLine($"{mode},{seed},{id},{choices},{errors},{moves},{inversions},{ties}");
    }

    public static void Run(string config,string prior,string output)
    {
        var c=ConfirmDesign.Read(config);
        var limits=CeilingDesign.Read(prior);
        var plan=CeilingStudy.Plan(limits);
        var folder=Directory.CreateDirectory(output).FullName;
        if (Directory.EnumerateFileSystemEntries(folder).Any()) throw new IOException("Ожидается новая папка.");
        string At(string name)=>Path.Combine(folder,name);
        StreamWriter Create(string name)=>new(new FileStream(At(name),FileMode.CreateNew),new UTF8Encoding(false));
        File.Copy(config,At("config.json"));
        File.Copy(prior,At("ceiling.json"));
        int count=0;
        using (var runs=Create("runs.csv"))
        using (var blocks=Create("blocks.csv"))
        using (var jobs=Create("jobs.csv"))
        using (var trace=Create("trace.csv"))
        using (var costs=Create("delays.csv"))
        using (var overtakes=Create("overtakes.csv"))
        {
            CeilingStudy.Headers(runs,jobs,trace,blocks);
            costs.WriteLine("mode,seed,method,large_late,small_late,large_excess,small_excess,first_late,crossings,first_excess,cross_excess");
            overtakes.WriteLine("mode,seed,method,choices,errors,moves,inversions,ties");
            for(int k=0;k<c.Modes.Length;k++)
            {
                string mode=c.Modes[k];
                int workers=mode=="four"?4:2;
                for(int i=0;i<c.Counts[k];i++)
                {
                    int seed=c.Seeds[k]+i;
                    Job[] input=Workload.Generate(seed,c.Jobs,workers,10,mode=="moderate"?.85:.97,
                        mode=="exact"?0:mode=="noisy"?.9:.45,limits.Coverage,limits.CalibrationCount,
                        limits.LargeShare,adjacentSizes:mode=="adjacent",irregularArrivals:mode is "bursts" or "adjacent",
                        batchStepMs:1).Jobs;
                    if (i==0) CeilingStudy.Inputs(jobs,mode,seed,input);
                    IReadOnlyList<Dispatch>? point=null;
                    foreach (string id in c.Names)
                    {
                        var log=plan.Run(id,input,workers);
                        if (mode=="exact")
                        {
                            if (id=="Step") point=log;
                            if (id=="Range" && (point is null || !point.SequenceEqual(log)))
                                throw new InvalidDataException("При точных прогнозах два ранга должны совпадать.");
                        }
                        CeilingStudy.Measure(mode,seed,id,input,log,limits,runs,blocks,i==0?trace:null);
                        BenefitStudy.Delays(costs,mode,seed,id,c.DeadlineMs,input,log);
                        Compare(mode,seed,id,log,overtakes);
                        count++;
                    }
                    if ((i+1)%100==0) Console.WriteLine($"{mode} · {i+1}/{c.Counts[k]} · всего прогонов {count}");
                }
            }
        }
        var files=new[] {"config.json","ceiling.json","runs.csv","trace.csv","jobs.csv","blocks.csv","delays.csv","overtakes.csv"};
        var manifest=new {
            schema=1,runs=count,build=typeof(ConfirmStudy).Module.ModuleVersionId,
            coreBuild=typeof(Scheduler).Module.ModuleVersionId,simBuild=typeof(Workload).Module.ModuleVersionId,
            runtime=Environment.Version.ToString(),
            sha256=files.ToDictionary(f=>f, f=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(At(f)))))
        };
        using var stream=new FileStream(At("manifest.json"),FileMode.CreateNew);
        JsonSerializer.Serialize(stream,manifest,ExperimentConfig.JsonOptions);
    }
}
