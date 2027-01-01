using PhotoQueue.Core;
using PhotoQueue.Lab;
using PhotoQueue.Sim;

internal static class IntervalRankTests
{
    private static void Check(bool success)
    {
        if (!success) throw new InvalidOperationException("Ошибка проверки ранга по интервалу.");
    }

    private static Pending JobAt(double p, double radius=0, int arrival=0) =>
        new(1,arrival,p,p*Math.Exp(-radius),p*Math.Exp(radius));

    public static void Shape()
    {
        var rule=new IntervalRank(250,8000,2400);
        Check(rule.Fraction(JobAt(250))==1 && rule.Fraction(JobAt(251))==0);
        Check(rule.Fraction(new Pending(1,0,180,120,250))==1);
        Check(rule.Fraction(new Pending(1,0,380,250,460))==0);
        Check(Math.Abs(rule.Fraction(JobAt(250,.75))-.5)<1e-12);
        Check((rule with { PointOnly=true }).Fraction(JobAt(250,.75))==1);
        Check((rule with { ShiftMs=0 }).Score(JobAt(250,.75))==PriorityPlan.Boost(JobAt(250),2400));
        Check((rule with { ScaleMs=0 }).Score(JobAt(75,.2,600))==-7400);
    }

    public static void Equivalent()
    {
        const double tau=2400;
        var rule=new IntervalRank(250,8000,2400);
        foreach (double r in new[]{0d,.1,.75,1.5})
        {
            double last=double.NegativeInfinity;
            for (int p=10;p<=5000;p+=5)
            {
                var job=JobAt(p,r,5999);
                double portion=rule.Fraction(job);
                double formula=r==0 ? (p<=250?1:0) : Math.Clamp((Math.Log(250d/p)+r)/(2*r),0d,1d);
                Check(Math.Abs(portion-formula)<1e-12);
                double adjusted=-tau*Math.Log(1-(1-Math.Exp(-p/tau))*Math.Exp(-8000*portion/tau));
                Check(Math.Abs(rule.Score(job)-PriorityPlan.Boost(JobAt(adjusted,0,5999),tau))<1e-7);
                Check(last<rule.Score(job));
                last=rule.Score(job);
            }
            Check(rule.Score(JobAt(50,r,5999))<rule.Score(JobAt(1500,r)));
        }
    }

    // Две независимые пары с разницей приёма 1000 мс. Радиус ln 2 остаётся
    // положительным даже в варианте с фактом, совпавшим с прогнозом.
    public static void FixedThreshold()
    {
        static Job Photo(int id,int arrival,int prediction,int actual) =>
            new(new Pending(id,arrival,prediction,prediction/2d,prediction*2d),actual,actual>=800);
        var rank=new IntervalRank(250,8000,2400);
        foreach (bool reversed in new[] { false,true })
        {
            Job[] jobs=[
                Photo(1,0,1100,1100),Photo(2,0,1500,1500),
                Photo(3,100,160,reversed?100:160),Photo(4,1100,128,reversed?200:128),
                Photo(5,2000,1100,1100),Photo(6,2000,1500,1500),
                Photo(7,2100,220,reversed?110:220),Photo(8,3100,176,reversed?220:176)
            ];
            Check(jobs.All(x=>x.Request.LowerMs<=x.ServiceMs && x.ServiceMs<=x.Request.UpperMs));
            var plain=(rank with {ShiftMs=0}).Run(jobs,2,6000,false);
            var soft=rank.Run(jobs,2,6000,false);
            Check(plain.Select(x=>x.Job.Request.Id).SequenceEqual(new[]{1,2,3,4,5,6,7,8}));
            Check(soft.Select(x=>x.Job.Request.Id).SequenceEqual(new[]{1,2,4,3,5,6,8,7}));
            long baseline=plain.Sum(x=>x.LatencyMs);
            Check(baseline-soft.Sum(x=>x.LatencyMs)==(reversed ? -210 : 76));
            // Меняется только множество заявок с прогнозом <= h. Достаточно
            // проверить h ниже минимума и все различные значения прогнозов.
            long best=long.MaxValue;
            foreach (int h in new[] {1,128,160,176,220,1100,1500})
            {
                var step=(rank with {PointOnly=true,CutoffMs=h}).Run(jobs,2,6000,false);
                var order=step.Select(x=>x.Job.Request.Id).ToArray();
                Check((order[2]==4)==(h is >=128 and <160));
                Check((order[6]==8)==(h is >=176 and <220));
                best=Math.Min(best,step.Sum(x=>x.LatencyMs));
            }
            Check(best-soft.Sum(x=>x.LatencyMs)==(reversed ? -210 : 32));
        }
    }

    // У восьми заданий Boost с другим масштабом может повторить Range.
    // В третьей паре обгон сдвигает только последнее назначение.
    public static void ThirdPair()
    {
        static Job Make(int id,int a,int p)=>new(new Pending(id,a,p,p/2d,p*2d),p,p>=800);
        Job[] jobs=[
            Make(1,0,1100),Make(2,0,1500),Make(3,100,160),Make(4,1100,128),
            Make(5,2000,1100),Make(6,2000,1500),Make(7,2100,220),Make(8,3100,176),
            Make(9,4000,1100),Make(10,4000,1180),Make(11,4100,120),Make(12,5100,80),
            Make(13,5220,80),Make(14,5260,80)
        ];
        var plan=new PriorityPlan();
        var soft=plan.Run("Range",jobs,2);
        var boost=plan.Run("Boost-5000@6000",jobs,2);
        var step=new IntervalRank(190,8000,2400,true).Run(jobs,2,6000,false);
        Check(soft.Take(8).Select(x=>x.Job.Request.Id).SequenceEqual(
            boost.Take(8).Select(x=>x.Job.Request.Id)));
        Check(soft[10].Job.Request.Id==11 && boost[10].Job.Request.Id==12);
        Check(soft[^1].StartMs==5260 && boost[^1].StartMs==5300);
        Check(soft.Sum(x=>x.StartMs)==41464 && step.Sum(x=>x.StartMs)==41496);
        Check(boost.Sum(x=>x.LatencyMs)-soft.Sum(x=>x.LatencyMs)==40);
        Check(step.Sum(x=>x.LatencyMs)-soft.Sum(x=>x.LatencyMs)==32);
    }

    public static void Controls()
    {
        var data=Workload.Generate(361001,10000,2,10,.97,.45,.9,2000,.2,batchStepMs:1).Jobs;
        var plan=new PriorityPlan();
        foreach (int scale in new[] {2400,5000})
            Check(new IntervalRank(250,0,scale).Run(data,2,6000,false)
                .SequenceEqual(plan.Run($"Boost-{scale}@6000",data,2)));
        var result=plan.Run("Range",data,2);
        var risk=HeadRisk.Measure("Range",6000,data,result);
        Check(result.Sum(x=>x.LatencyMs)==24145680 && risk.Crossings==160 && risk.FirstLate==1018);
        var exact=Workload.Generate(411001,1000,2,10,.97,0,.9,2000,.2,batchStepMs:1).Jobs;
        Check(plan.Run("Step",exact,2).SequenceEqual(plan.Run("Range",exact,2)));
        Check(plan.Run("Range",data,2).All(x=>x.Probe is null));
        Check(plan.Run("RangeJob",data,2).Where(x=>x.Overtaken).All(x=>x.Probe is {Allowed:true}));
    }

    public static void Live()
    {
        var settings=new PriorityRequest(361001,10000,1,2,10,1,.97,.45,.2,50,10,false,false);
        var map=PriorityLab.Run(settings).Rows.ToDictionary(x=>x.Method);
        Check(map["Range"] is { SumMs:24145680, P99Ms:9495, Late:1178 });
        Check(map["Step"].SumMs==24414727 && map["Boost-2400@6000"].SumMs==24831551);
        Check(map["Boost-5000@6000"].SumMs==24398026 && map["SPJF@6000"].SumMs==24883795);
        var second=PriorityLab.Run(settings with { Seed=341001 }).Rows.ToDictionary(x=>x.Method);
        Check(second["BoostJob"].SumMs==17699616 && second["BoostNext"].SumMs==17773422);
        Check(second["RangeJob"].SumMs==17841318 && second["Range"].SumMs==17507304);
    }
}
