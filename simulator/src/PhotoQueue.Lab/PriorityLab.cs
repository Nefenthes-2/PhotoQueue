using PhotoQueue.Core;
using PhotoQueue.Sim;

namespace PhotoQueue.Lab;

public sealed record PriorityRequest(int Seed, int Jobs, int Repetitions, int Workers, int BatchSize,
    int StepMs, double Load, double Sigma, double LargeShare, int WindowMs, int Block, bool Irregular, bool Adjacent)
{
    internal void Validate()
    {
        if (Seed < 0 || (long)Seed + Repetitions > int.MaxValue || Jobs is < 100 or > 10000 ||
            Repetitions is < 1 or > 30 || Workers is < 1 or > 8)
            throw new ArgumentException("Проверьте начальное значение, число снимков, повторов и исполнителей.");
        if (BatchSize is < 1 or > 100 || StepMs is < 0 or > 1000 || WindowMs is < 0 or > 1000 ||
            Block is < 1 or > 1000 || !(Load>=.1 && Load<=1.5 && Sigma>=0 && Sigma<=1.5 &&
            LargeShare>=0 && LargeShare<=1))
            throw new ArgumentException("Проверьте параметры потока, окна и прогноза.");
    }
}

public sealed record PriorityRow(int Seed, string Method, int Jobs, int Large, long SumMs,
    long? P99Ms, long PartyMs, int Late, int? FirstLate, int? Deferred, int? Crossings, int? Tests, int? Refusals);
public sealed record PriorityExample(int Seed, string Method, int Step, int Candidate, long AgeMs,
    double DelayMs, bool Allowed, long? ActualMs);
public sealed record PriorityResult(PriorityRequest Settings, List<PriorityRow> Rows, List<PriorityExample> Examples);

public static class PriorityLab
{
    private static readonly string[] Methods =
    [
        "FIFO", "SPJF", "Interval+T", "Prefix+T", "SPJF+T", "Boost-1500@4000",
        "Cutoff50+T", "Peak50-2T", "Point", "JobUpper", "NextUpper", "Wide", "Hard",
        "Boost-5000@6000", "BoostJob", "BoostNext", "Range", "RangeJob",
        "SPJF@6000", "Boost-2400@6000", "Step"
    ];

    public static PriorityResult Run(PriorityRequest s, CancellationToken token=default)
    {
        s.Validate();
        var rows=new List<PriorityRow>();
        var examples=new List<PriorityExample>();
        var plan=new PriorityPlan(WindowMs:s.WindowMs,Block:s.Block);
        for (int seed=s.Seed; seed<s.Seed+s.Repetitions; seed++)
        {
            token.ThrowIfCancellationRequested();
            var jobs=Workload.Generate(seed,s.Jobs,s.Workers,s.BatchSize,s.Load,s.Sigma,.9,2000,s.LargeShare,
                adjacentSizes:s.Adjacent,irregularArrivals:s.Irregular,batchStepMs:s.StepMs).Jobs;
            foreach (string method in Methods)
            {
                token.ThrowIfCancellationRequested();
                var log=plan.Run(method,jobs,s.Workers);
                var large=log.Where(d=>d.Job.IsLarge).Select(d=>d.WaitMs).Order().ToArray();
                long? p99=large.Length==0?null:large[(99*large.Length+99)/100-1];
                var risk=method=="SPJF"?null:HeadRisk.Measure(method,plan.CapMs,jobs,log);
                rows.Add(new PriorityRow(seed,method,log.Count,large.Length,log.Sum(d=>d.LatencyMs),p99,
                    log.Max(d=>d.FinishMs)-jobs[0].Request.ArrivalMs, log.Count(d=>d.WaitMs>plan.CapMs),
                    risk?.FirstLate,risk?.Deferred,risk?.Crossings,risk?.Tests,risk?.Refusals));
                if (risk?.Tests is > 0) Collect(seed,method,log,plan.CapMs,examples);
            }
        }
        return new PriorityResult(s,rows,examples);
    }

    private static void Collect(int seed, string method, IReadOnlyList<Dispatch> log, int deadline,
        List<PriorityExample> result)
    {
        PriorityExample? rejected=null, passed=null, miss=null;
        for (int i=0; i<log.Count; i++)
        {
            if (log[i].Probe is not { } p) continue;
            long? next=p.Allowed?log[i+1].StartMs-log[i].StartMs:null;
            if (p.Allowed && (next+p.AgeMs>deadline?miss is not null:passed is not null && passed.AgeMs>=p.AgeMs))
                continue;
            if (!p.Allowed && rejected!=null) continue;
            var point=new PriorityExample(seed,method,i+1,p.CandidateId,p.AgeMs,p.DelayMs,p.Allowed,next);
            if (!p.Allowed) rejected=point;
            else if (p.AgeMs+next>deadline) miss=point;
            else passed=point;
        }
        if (miss!=null) result.Add(miss);
        if (rejected!=null) result.Add(rejected);
        if (passed!=null) result.Add(passed);
    }
}
