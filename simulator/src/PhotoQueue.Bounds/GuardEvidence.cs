using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PhotoQueue.Core;
using PhotoQueue.Sim;

namespace PhotoQueue.Bounds;

/// <summary>Послепрогонная проверка не меняет ни одного назначения планировщика.</summary>
public static class GuardEvidence
{
    private static void Inspect(string mode, int seed, string name, int workers, Job[] jobs,
        IReadOnlyList<Dispatch> log, StartGuard guard, TextWriter output, TextWriter records)
    {
        int errors=0, candidates=0, busy=0;
        long last=-1;
        double totalError=0;
        var seen=new HashSet<int>();
        var recent=new Dispatch?[workers];
        long total=0;
        for (int i=0;i<log.Count;i++)
        {
            var d=log[i];
            double error=d.Job.ServiceMs-guard.Upper(d.Job.Request);
            if (error>0) {errors++;totalError+=error;}
            if (d.Probe is {Allowed:true} probe && log[i+1].WaitMs>guard.DeadlineMs &&
                !log[i+1].Overtaken)
            {
                var next=log[i+1];
                long now=d.StartMs, deadline=next.Job.Request.ArrivalMs+guard.DeadlineMs;
                Dispatch cause=d;
                double delay=guard.Upper(d.Job.Request);
                if (guard.Mode!=GuardMode.JobUpper)
                    for (int w=0;w<workers;w++)
                    {
                        if (w+1==d.Worker || recent[w] is not { } prev) continue;
                        double rest=guard.Upper(prev.Job.Request)-(now-prev.StartMs);
                        if (rest>0 && rest<delay) {cause=prev;delay=rest;}
                    }
                double upper=guard.Upper(cause.Job.Request);
                long excess=next.StartMs-deadline;
                bool fromNew=cause.Job.Request.Id==d.Job.Request.Id;
                if (fromNew) candidates++; else busy++;
                if (delay!=probe.DelayMs || now-last<0 || !seen.Add(cause.Job.Request.Id) ||
                    !(delay>0 && delay<=deadline-now && deadline<next.StartMs && next.StartMs<=cause.FinishMs) ||
                    cause.Job.ServiceMs-upper+1e-8<excess)
                    throw new InvalidDataException("Неверное сопоставление просрочки и ошибки прогноза.");
                total+=excess;
                last=next.StartMs;
                records.WriteLine($"{mode},{seed},{name},{i+1},{next.Job.Request.Id},{d.Job.Request.Id}," +
                    $"{cause.Job.Request.Id},{cause.StartMs},{upper},{cause.Job.ServiceMs},{now},{deadline}," +
                    $"{next.StartMs},{excess}");
            }
            recent[d.Worker-1]=d;
        }
        if (total>totalError+1e-8 || candidates+busy>errors)
            throw new InvalidDataException("Превышена общая оценка.");
        output.WriteLine($"{mode},{seed},{name},{log.Sum(d=>d.LatencyMs)},{errors},{totalError}," +
            $"{candidates},{busy},{total}");
    }

    public static void Run(string config,string priorConfig,string folder)
    {
        var c=GuardDesign.Read(config);
        var prior=CeilingDesign.Read(priorConfig);
        var plan=CeilingStudy.Plan(prior,c.HardBoundMs);
        var dir=Directory.CreateDirectory(folder);
        if (dir.EnumerateFileSystemInfos().Any()) throw new IOException("Нужна новая папка.");
        string At(string name)=>Path.Combine(dir.FullName,name);
        using (var output=new StreamWriter(new FileStream(At("totals.csv"),FileMode.CreateNew),new UTF8Encoding(false)))
        using (var records=new StreamWriter(new FileStream(At("events.csv"),FileMode.CreateNew),new UTF8Encoding(false)))
        {
            output.WriteLine("mode,seed,method,sum_ms,errors,under_ms,candidate,busy,excess_ms");
            records.WriteLine("mode,seed,method,step,head,selected,witness,start_ms,upper_ms,service_ms,now_ms,deadline_ms,next_ms,excess_ms");
            foreach (string mode in c.Modes)
            {
                int workers=mode=="four"?4:2;
                int first=mode=="check"?c.MainSeed:mode=="long"?c.LongSeed:c.GridSeed;
                for (int seed=first;seed<first+c.Repetitions;seed++)
                {
                    var jobs=prior.Stream(mode,seed);
                    foreach (var g in Enum.GetValues<GuardMode>())
                    {
                        var log=plan.Run(g.ToString(),jobs,workers);
                        Inspect(mode,seed,g.ToString(),workers,jobs,log,
                            new StartGuard(g,c.DeadlineMs,c.HardBoundMs),output,records);
                    }
                }
                Console.WriteLine(mode+" · соответствие проверено");
            }
        }
        var meta=new
        {
            schema=1, build=typeof(GuardEvidence).Module.ModuleVersionId, core=typeof(StartGuard).Module.ModuleVersionId,
            runtime=Environment.Version.ToString(),
            sha256=new[] { "totals.csv","events.csv" }.ToDictionary(f=>f,
                f=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(At(f)))))
        };
        File.WriteAllText(At("manifest.json"),JsonSerializer.Serialize(meta,ExperimentConfig.JsonOptions));
    }

    // Время выбора измеряется отдельно от детерминированных таблиц по задержке.
    public static void Timings(string priorConfig,string folder,bool ranks=false)
    {
        var prior=CeilingDesign.Read(priorConfig);
        var plan=CeilingStudy.Plan(prior);
        var dir=Directory.CreateDirectory(folder);
        if (dir.EnumerateFileSystemInfos().Any()) throw new IOException("Нужна новая папка.");
        string At(string name)=>Path.Combine(dir.FullName,name);
        string[] names=ranks
            ? ["FIFO","SPJF+T","Interval+T","SPJF@6000","Boost-5000@6000","Boost-2400@6000","Step","Range"]
            : ["SPJF+T","Boost-1500@4000","Cutoff50+T","Peak50-2T","JobUpper","NextUpper","Wide","Hard"];
        using var output=new StreamWriter(new FileStream(At("timing.csv"),FileMode.CreateNew),new UTF8Encoding(false));
        output.WriteLine("block,position,seed,method,jobs,decision_ticks,sim_ticks,sum_ms");
        for (int b=-4;b<32;b++)
        {
            int seed=301001+b;
            var jobs=prior.Stream("long",seed);
            for (int i=0;i<names.Length;i++)
            {
                string name=names[(i+b+names.Length)%names.Length];
                long begin=Stopwatch.GetTimestamp();
                // Для четырёх вариантов ранга одинаковое ленивое кеширование в рамках одного потока.
                var log=ranks && name is ("Boost-5000@6000" or "Boost-2400@6000")
                    ? new IntervalRank(250,0,name=="Boost-5000@6000"?5000:2400).Run(jobs,2,6000,false,true)
                    : plan.Run(name,jobs,2,measure:true);
                long elapsed=Stopwatch.GetTimestamp()-begin;
                if (b<0) continue;
                output.WriteLine($"{b+1},{i+1},{seed},{name},{log.Count},{log.Sum(d=>d.DecisionTicks)},"+
                    $"{elapsed},{log.Sum(d=>d.LatencyMs)}");
            }
        }
        var meta=new
        {
            schema=1, build=typeof(GuardEvidence).Module.ModuleVersionId, core=typeof(StartGuard).Module.ModuleVersionId,
            frequency=Stopwatch.Frequency,runtime=Environment.Version.ToString(),
            framework=RuntimeInformation.FrameworkDescription, system=RuntimeInformation.OSDescription,
            architecture=RuntimeInformation.ProcessArchitecture.ToString(),logicalProcessors=Environment.ProcessorCount,
            utc=DateTimeOffset.UtcNow, warmup=4, blocks=32, workers=2, fixedRanks=ranks
        };
        File.WriteAllText(At("environment.json"),JsonSerializer.Serialize(meta,ExperimentConfig.JsonOptions));
    }
}
