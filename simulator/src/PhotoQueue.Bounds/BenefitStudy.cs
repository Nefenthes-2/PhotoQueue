using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PhotoQueue.Core;
using PhotoQueue.Sim;

namespace PhotoQueue.Bounds;

public sealed record BenefitDesign(int TrainSeed,int TrainCount,int LongSeed,int ShortSeed,int Repetitions,
    int[] Cutoffs,int[] Shifts,int[] Scales,string Control,string ShortControl,string Primary,int DeadlineMs,int ToleranceMs)
{
    internal static BenefitDesign Read(string path)
    {
        var c=JsonSerializer.Deserialize<BenefitDesign>(File.ReadAllText(path),ExperimentConfig.JsonOptions);
        if (c is not { TrainSeed:311001,TrainCount:100,LongSeed:341001,ShortSeed:351001,Repetitions:300,
            Cutoffs:[250,380,550],Shifts:[2000,4000,6000,8000],Scales:[0,1200,2400],
            Control:"Boost-5000@6000",ShortControl:"Boost-1500@4000",Primary:"BoostJob",
            DeadlineMs:6000,ToleranceMs:50 })
            throw new ArgumentException("Ожидается фиксированный план configs/benefit.json.");
        return c;
    }

    public IEnumerable<IntervalRank> Ranks() =>
        from q in Cutoffs from b in Shifts from t in Scales select new IntervalRank(q,b,t);
}

public static class BenefitStudy
{
    private static StreamWriter Create(string folder,string name) =>
        new(new FileStream(Path.Combine(folder,name),FileMode.CreateNew),new UTF8Encoding(false));

    private static int Train(string folder,BenefitDesign c,CeilingDesign limits)
    {
        var mode = new RivalStudy.Mode("train",2,.97,.45,c.TrainCount,c.TrainSeed,10000);
        var plan = CeilingStudy.Plan(limits);
        using var output=Create(folder,"runs.csv");
        output.WriteLine("mode,seed,method,jobs,large,sum_ms,p99_ms,small_ms,max_ms,party_ms,protected,moves,raised");
        int count=0;
        for (int i=0;i<c.TrainCount;i++)
        {
            int seed=c.TrainSeed+i;
            var input=limits.Stream("long",seed);
            foreach (var id in new[]{"SPJF+T",c.Control,c.Primary})
            {
                var log=plan.Run(id,input,2);
                RivalStudy.Measure(mode,seed,new(id,"control",c.DeadlineMs),log,output,null);
                count++;
            }
            foreach (var r in c.Ranks())
            {
                string id=$"Range-{r.CutoffMs}-{r.ShiftMs}-{r.ScaleMs}";
                var log=r.Run(input,2,c.DeadlineMs,true);
                RivalStudy.Measure(mode,seed,new(id,"Range",c.DeadlineMs),log,output,null);
                count++;
            }
            if ((i+1)%25==0) Console.WriteLine($"Подбор сдвига · {i+1}/{c.TrainCount}");
        }
        return count;
    }

    internal static void Delays(TextWriter output,string mode,int seed,string id,int deadline,
        Job[] input,IReadOnlyList<Dispatch> log)
    {
        // Отдельно проходим фактические запуски и первые появления в голове.
        int head=0,large=0,small=0,firstCount=0,crossCount=0;
        long largeSum=0,smallSum=0,firstSum=0,crossSum=0;
        var issued=new bool[input.Length];
        for (int i=0;i<log.Count;i++)
        {
            var d=log[i];
            while (issued[head]) head++;
            if (i==0 || !log[i-1].Overtaken)
            {
                long first=d.StartMs-input[head].Request.ArrivalMs-deadline;
                if (first>0) { firstCount++; firstSum+=first; }
            }
            if (d.Overtaken)
            {
                long due=input[head].Request.ArrivalMs+deadline;
                if (d.StartMs>=due) throw new InvalidDataException("Старейшего обошли после срока.");
                if (log[i+1].StartMs>due) { crossCount++; crossSum+=log[i+1].StartMs-due; }
            }
            if (d.WaitMs>deadline)
            {
                if (d.Job.IsLarge) { large++; largeSum+=d.WaitMs-deadline; }
                else { small++; smallSum+=d.WaitMs-deadline; }
            }
            issued[d.Job.Request.Id-1]=true;
        }
        if (large+small!=firstCount+crossCount || largeSum+smallSum!=firstSum+crossSum)
            throw new InvalidDataException("Разбиение длительности ожидания не совпало.");
        output.WriteLine($"{mode},{seed},{id},{large},{small},{largeSum},{smallSum},{firstCount},{crossCount},{firstSum},{crossSum}");
    }

    private static int Evaluate(string folder,BenefitDesign c,CeilingDesign limits,IntervalRank? rank)
    {
        bool old=rank is null;
        string[] ids=["SPJF+T",c.ShortControl,c.Control,"Peak50-2T","JobUpper","NextUpper"];
        if (!old) ids=[..ids,c.Primary,"BoostNext","Range","RangeJob"];
        var plan=CeilingStudy.Plan(limits);
        using var runs=Create(folder,"runs.csv");
        using var blocks=Create(folder,"blocks.csv");
        using var jobs=Create(folder,"jobs.csv");
        using var trace=Create(folder,"trace.csv");
        using var probes=Create(folder,"probes.csv");
        using var risk=Create(folder,"risk.csv");
        using var costs=Create(folder,"delays.csv");
        CeilingStudy.Headers(runs,jobs,trace,blocks);
        probes.WriteLine("mode,method,step,candidate,age_ms,delay_ms,allowed");
        risk.WriteLine("mode,seed,method,first_late,deferred,crossings,excess_ms,largest_ms,tests,refusals,missed,violations");
        costs.WriteLine("mode,seed,method,large_late,small_late,large_excess,small_excess,first_late,crossings,first_excess,cross_excess");
        int count=0;
        foreach (string mode in new[]{"long","short"})
        {
            int start=mode=="long" ? (old ? 321001 : c.LongSeed) : (old ? 331001 : c.ShortSeed);
            for (int i=0;i<c.Repetitions;i++)
            {
                int seed=start+i;
                var input=limits.Stream(mode,seed);
                if (i==0) CeilingStudy.Inputs(jobs,mode,seed,input);
                foreach (string id in ids)
                {
                    var log=id is "Range" or "RangeJob" ? rank!.Run(input,2,c.DeadlineMs,id=="RangeJob") :
                        plan.Run(id,input,2);
                    CeilingStudy.Measure(mode,seed,id,input,log,limits,runs,blocks,i==0?trace:null);
                    GuardStudy.Risk(mode,seed,id,c.DeadlineMs,input,log,risk,i==0?probes:null);
                    Delays(costs,mode,seed,id,c.DeadlineMs,input,log);
                    count++;
                }
            }
            Console.WriteLine($"{mode} · всего прогонов {count}");
        }
        return count;
    }

    public static void Run(string phase,string config,string prior,string output,string[] parameters)
    {
        var c=BenefitDesign.Read(config);
        var limits=CeilingDesign.Read(prior);
        IntervalRank? rank=null;
        if (phase=="check" && parameters.Length==3)
        {
            rank=new(int.Parse(parameters[0]),int.Parse(parameters[1]),int.Parse(parameters[2]));
            if (!c.Ranks().Contains(rank)) throw new ArgumentException("Варианта нет в плане.");
        }
        else if (phase is not ("train" or "past") || parameters.Length!=0)
            throw new ArgumentException("Неверная фаза или параметры.");
        var folder=Directory.CreateDirectory(output).FullName;
        if (Directory.EnumerateFileSystemEntries(folder).Any()) throw new IOException("Ожидается новая папка.");
        string At(string name)=>Path.Combine(folder,name);
        File.Copy(config,At("config.json"));
        File.Copy(prior,At("ceiling.json"));
        int runs=phase=="train"?Train(folder,c,limits):Evaluate(folder,c,limits,rank);
        var files=new[] {"config.json","ceiling.json","runs.csv"}.Concat(phase=="train" ? Array.Empty<string>() :
            new[] {"trace.csv","jobs.csv","probes.csv","risk.csv","blocks.csv","delays.csv"});
        var manifest=new {
            schema=1, phase, runs,
            rank=rank is null ? null : new { rank.CutoffMs, rank.ShiftMs, rank.ScaleMs },
            build=typeof(BenefitStudy).Module.ModuleVersionId,
            coreBuild=typeof(Scheduler).Module.ModuleVersionId, simBuild=typeof(Workload).Module.ModuleVersionId,
            runtime=Environment.Version.ToString(),
            sha256=files.ToDictionary(f=>f, f=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(At(f)))))
        };
        using var stream=new FileStream(At("manifest.json"),FileMode.CreateNew);
        JsonSerializer.Serialize(stream,manifest,ExperimentConfig.JsonOptions);
    }
}
