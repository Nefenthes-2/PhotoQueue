using PhotoQueue.Core;
using PhotoQueue.Bounds;
using PhotoQueue.Sim;

internal static class ArrivalTests
{
    private static Job Photo(int id, long arrival, int duration) =>
        new(new Pending(id, arrival, duration, duration, duration), duration, duration >= 800);

    private static void Check(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Ошибка проверки окна поступления.");
    }

    private static IReadOnlyList<Dispatch> Run(Job[] data, long width, int m = 1,
        ProtectionOrder order = ProtectionOrder.Cutoff) =>
        Simulator.Run(data, m, Policy.Spjf, 100, measure: false, order: order, arrivalWindowMs: width);

    public static void Boundary()
    {
        var input = new[] { Photo(1,0,200), Photo(2,10,90), Photo(3,60,20), Photo(4,61,1) };
        var chosen = Run(input,50)[1];
        Check(chosen.StartMs == 200 && chosen.Job.Request.Id == 3 && chosen.ProtectedRemaining == 2);
        Check(Run(input,49)[1].Job.Request.Id == 2);
        Check(Run(input,51)[1].Job.Request.Id == 4);
        Check(Run(input,0)[1].Job.Request.Id == 2);
        var age = new[] { Photo(1,0,150), Photo(2,10,80), Photo(3,50,5), Photo(4,51,2) };
        var limited = Run(age,long.MaxValue)[1];
        Check(limited.ProtectedRemaining == 2 && limited.Job.Request.Id == 3);
        input[0] = Photo(1,0,210);
        Check(Run(input,50)[1].Job.Request.Id == 2); // ровно 2T
    }

    public static void Frozen()
    {
        var input = new[] { Photo(1,0,180), Photo(2,10,10), Photo(3,60,70), Photo(4,61,1) };
        var rows = Run(input,50);
        Check(rows[1].ProtectedRemaining == 2 && rows[1].Job.Request.Id == 2);
        // Старейшей стала №3. №4 моложе её на 1 мс, но группа уже закрыта.
        Check(rows[2].StartMs == 190 && rows[2].ProtectedRemaining == 1 && rows[2].Job.Request.Id == 3);
        var both = new[] { Photo(1,0,170), Photo(2,0,170), Photo(3,10,9), Photo(4,60,30), Photo(5,61,1) };
        var exact = Run(both,50,2,ProtectionOrder.CutoffLPT);
        Check(exact[2].StartMs == exact[3].StartMs && exact[2].Job.Request.Id == 4 &&
              exact[3].Job.Request.Id == 3 && exact[2].ProtectedRemaining == 2);
        Check(exact[2].Assigned.Count == 1 && exact[2].EarlierStart.Count == 0);
        Check(Run([Photo(1,0,1), Photo(2,5,1)],50)[0].StartMs == 0);
        int errors = 0;
        try { Run(input,-1); } catch (ArgumentOutOfRangeException) { errors++; }
        try { Run(input,1,1,ProtectionOrder.Cohort); } catch (ArgumentException) { errors++; }
        Check(errors == 2);
    }

    public static void Shift()
    {
        var c = new ArrivalDesign(1000,1,1,2,10,.97,.45,.9,2000,3000,.2,50,[1],["jitter"]);
        const int seed = 7521;
        var nominal = c.Generate(seed,0,false,false);
        var spaced = c.Generate(seed,1,false,false);
        var jitter = c.Generate(seed,null,false,false);
        var bursts = c.Generate(seed,null,true,false);
        Check(jitter.OriginalIds.Distinct().Count() == 1000 && jitter.Offsets.All(x=>x is >= 0 and <= 50));
        Check(!jitter.OriginalIds.SequenceEqual(nominal.OriginalIds));
        Check(jitter.OriginalIds.Zip(jitter.Offsets).OrderBy(x=>x.First)
            .SequenceEqual(bursts.OriginalIds.Zip(bursts.Offsets).OrderBy(x=>x.First)));
        for (int i = 0; i < c.Jobs; i++)
        {
            var j = jitter.Jobs[i];
            var original = nominal.Jobs[jitter.OriginalIds[i]-1];
            Check(j.Request.Id == i + 1 && j.Request.ArrivalMs == original.Request.ArrivalMs + jitter.Offsets[i]);
            Check(j with { Request = j.Request with { Id = original.Request.Id, ArrivalMs = original.Request.ArrivalMs } }
                == original);
            Check(spaced.Jobs[i].Request.ArrivalMs == nominal.Jobs[i].Request.ArrivalMs + i%10);
            if (i > 0) Check(j.Request.ArrivalMs >= jitter.Jobs[i-1].Request.ArrivalMs);
        }
    }

    public static void Equivalence()
    {
        var c = new ArrivalDesign(150,1,1,2,10,.97,.45,.9,2000,3000,.2,50,[0,1,51],["jitter"]);
        foreach (int seed in Enumerable.Range(9301,24))
        foreach (int gap in new[] { 0,1,51 })
        foreach (int workers in new[] { 1,2,4 })
        {
            var data = c.Generate(seed,gap,false,false).Jobs;
            var baseline = Simulator.Run(data,workers,Policy.Spjf,100,measure:false);
            foreach (var order in new[] {ProtectionOrder.Cutoff,ProtectionOrder.CutoffLPT})
            {
                var old = Run(data,0,workers,order);
                var expanded = Run(data,50,workers,order);
                if (gap > 0) Check(old.SequenceEqual(baseline));
                if (gap != 1) Check(expanded.SequenceEqual(old));
            }
        }
    }

    public static void SharedGenerator()
    {
        var c = new ArrivalDesign(300,1,1,2,10,.97,.45,.9,2000,3000,.2,50,[1],["jitter"]);
        foreach (bool irregular in new[] { false, true })
        foreach (bool adjacent in new[] { false, true })
        foreach (int gap in new[] { 0,1,5,20,50,51,100,1000 })
        {
            const int seed = 9197;
            var sample = Workload.Generate(seed,c.Jobs,2,10,c.Load,c.Sigma,c.Coverage,c.CalibrationCount,
                compareMethods: true,adjacentSizes: adjacent,irregularArrivals: irregular,batchStepMs: gap);
            Check(sample.Jobs.SequenceEqual(c.Generate(seed,gap,irregular,adjacent).Jobs));
            var methods = StudyPlan.Methods(3000,includeCohorts:true,includeTieBreaks:true,includeArrivalWindows:true);
            foreach (var m in methods.Where(m=>m.ArrivalWindowMs>0))
            {
                var canonical = Simulator.Run(sample.Jobs,2,Policy.Spjf,3000,measure:false,
                    order:m.Name.Contains("LPT") ? ProtectionOrder.CutoffLPT : ProtectionOrder.Cutoff,
                    arrivalWindowMs:50);
                Check(m.Run(sample.Jobs,2,false).SequenceEqual(canonical));
            }
        }
    }
}
