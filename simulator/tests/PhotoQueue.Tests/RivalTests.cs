using PhotoQueue.Core;
using PhotoQueue.Bounds;
using PhotoQueue.Sim;

internal static class RivalTests
{
    private static void Check(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Ошибка проверки приоритета или памяти.");
    }

    private static Job J(int id, long t, int p, int? duration = null) =>
        new(new Pending(id, t, p, p, p), duration ?? p, p >= 800);

    public static void Rank()
    {
        var input = new[] { J(1,0,100), J(2,10,180), J(3,50,100) };
        // Отношения 90/180 и 50/100 равны. Более ранний сохраняет приоритет.
        Check(Simulator.RunByRank(input, 1, RivalStudy.Hrrn)[1].Job.Request.Id == 2);
        input[2] = J(3,50,99,5000);
        Check(Simulator.RunByRank(input, 1, RivalStudy.Hrrn)[1].Job.Request.Id == 3);
        Check(Simulator.RunByRank(input, 1, RivalStudy.Hrrn, 90)[1].Job.Request.Id == 2);
        Check(RivalStudy.Boost(input[2].Request, 1500) < RivalStudy.Boost(input[1].Request, 1500));
        Check(double.IsFinite(RivalStudy.Boost(new Pending(4,0,double.Epsilon,0,1),1500)));
        var q = Workload.Generate(7,300,4,10,.97,.45,.9,200,batchStepMs:1).Jobs;
        var a = Simulator.Run(q, 4, Policy.Spjf, 3000, measure:false);
        var b = Simulator.RunByRank(q, 4, (j,_) => j.PredictionMs, 3000);
        Check(a.Select(d => (d.StartMs,d.Worker,d.Job)).SequenceEqual(b.Select(d => (d.StartMs,d.Worker,d.Job))));
        int errors = 0;
        try { Simulator.RunByRank(input,1,(_,_) => double.NaN); } catch (ArgumentException) { errors++; }
        try { Simulator.RunByRank(input,1,null!); } catch (ArgumentNullException) { errors++; }
        Check(errors == 2);
    }

    public static void History()
    {
        var random = new Random(132);
        foreach (int block in new[] {1,2,5,12})
        foreach (int capacity in new[] {block,block+1,60})
        {
            var peak = new WaitMemory(block,capacity,10,120).Start(25);
            var buffer = new List<long>();
            for (int i=0; i<500; i++)
            {
                long exact = Enumerable.Range(0, Math.Max(0, buffer.Count-block+1))
                    .Select(k => buffer.Skip(k).Take(block).Sum()/block).DefaultIfEmpty().Max();
                Check(peak.PeakMs == exact && peak.ThresholdMs == Math.Clamp(exact-10,25,120));
                long wait = i%40 < 15 ? random.Next(200) : 0;
                peak.Observe(wait);
                buffer.Add(wait);
                if (buffer.Count>capacity) buffer.RemoveAt(0);
            }
        }
        var high = new WaitMemory(2,3,0,long.MaxValue).Start(1);
        high.Observe(long.MaxValue);
        Check(high.ThresholdMs == 1);
        high.Observe(long.MaxValue);
        Check(high.ThresholdMs == long.MaxValue);
        high.Observe(0);
        high.Observe(0);
        Check(high.ThresholdMs == long.MaxValue/2);
        high.Observe(0);
        Check(high.ThresholdMs == 1);
    }

    public static void Timing()
    {
        // №2 ждёт 500 мс. Порог для него всё ещё 100, следующий получает 400.
        var jobs = new[] { J(1,0,501), J(2,1,1), J(3,200,30), J(4,201,2) };
        var settings = new WaitMemory(1,1000,100,400);
        IReadOnlyList<Dispatch> Run(WaitMemory memory) =>
            Simulator.Run(jobs,1,Policy.Spjf,100,measure:false,order:ProtectionOrder.Cutoff,
                arrivalWindowMs:50,memory:memory);
        var plan = Run(settings);
        Check(plan[1].MemoryThresholdMs == 100 && plan[2].MemoryThresholdMs == 400);
        Check(plan[2].StartMs == 502 && plan[2].Job.Request.Id == 4 && plan[2].Reason == Reason.Shortest);
        var capped = Run(settings with {CeilingMs=200});
        Check(capped[2].Job.Request.Id == 3 && capped[2].Reason == Reason.Aging);
        var exact = Run(settings with {CeilingMs=300});
        Check(exact[2].ProtectedRemaining == 2 && exact[2].Job.Request.Id == 3);
        Check(plan.SequenceEqual(Run(settings)));
        int errors = 0;
        try { new WaitMemory(2,1,0,400).Start(100); } catch (ArgumentOutOfRangeException) { errors++; }
        try { Simulator.Run(jobs,2,Policy.Fifo,100,memory:settings); } catch (ArgumentException) { errors++; }
        Check(errors == 2);
    }

    public static void Frozen()
    {
        // Первое назначение в защищённой группе повышает порог. Оставшийся
        // участник всё равно имеет приоритет перед чужим коротким заданием.
        var jobs = new[] { J(1,0,501), J(2,1,1), J(3,51,30), J(4,52,1) };
        var log = Simulator.Run(jobs,1,Policy.Spjf,100,measure:false,order:ProtectionOrder.Cutoff,
            arrivalWindowMs:50,memory:new WaitMemory(1,100,0,1000));
        Check(log[1].ProtectedRemaining == 2 && log[2].ProtectedRemaining == 1);
        Check(log[2].WaitMs < log[2].MemoryThresholdMs && log[2].Job.Request.Id == 3);
        var both = new[] { J(1,0,501), J(2,0,501), J(3,1,50), J(4,2,1) };
        var trace = Simulator.Run(both,2,Policy.Spjf,100,measure:false,
            memory:new WaitMemory(1,100,100,400));
        Check(trace[2].StartMs == trace[3].StartMs && trace[2].MemoryThresholdMs == 100 &&
            trace[3].MemoryThresholdMs == 400);
    }
}
