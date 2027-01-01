using PhotoQueue.Core;

namespace PhotoQueue.Sim;

// Общая реализация для воспроизводимых серий и локальной интерактивной проверки.
public sealed record PriorityPlan(int ThresholdMs = 3000, int CapMs = 6000, int WindowMs = 50,
    int Block = 10, int Memory = 1000, int BoostScaleMs = 1500, int BoostThresholdMs = 4000,
    int HardBoundMs = 1800)
{
    public static double Boost(Pending job, double scale)
    {
        double x = job.PredictionMs / scale;
        // Вычисляем log(1-exp(-x)) без потери значимости для очень малых x.
        double log = x < 1e-7 ? Math.Log(job.PredictionMs) - Math.Log(scale) - x / 2
                              : Math.Log(1 - Math.Exp(-x));
        return job.ArrivalMs + scale * log;
    }

    public IReadOnlyList<Dispatch> Run(string id, Job[] jobs, int workers, bool measure = false)
    {
        if (id is "Range" or "RangeJob" or "Step")
            return new IntervalRank(250,8000,2400,id=="Step").Run(jobs,workers,6000,id=="RangeJob",measure);
        if (id == "Boost-2400@6000")
            return Simulator.RunByRank(jobs,workers,(j,_)=>Boost(j,2400),6000,measure);
        if (id == "SPJF@6000")
            return Simulator.Run(jobs,workers,Policy.Spjf,6000,measure:measure);
        if (id is "Boost-5000@6000" or "BoostJob" or "BoostNext")
        {
            StartGuard? check = id switch
            {
                "BoostJob" => new(GuardMode.JobUpper,6000),
                "BoostNext" => new(GuardMode.NextUpper,6000),
                _ => null
            };
            return Simulator.RunByRank(jobs,workers,(j,_)=>Boost(j,5000),6000,measure,check);
        }
        if (id is "Boost-1500" or "Boost-1250@4000" or "Boost-1500@4000")
        {
            int scale = id == "Boost-1250@4000" ? 1250 : BoostScaleMs;
            return Simulator.RunByRank(jobs, workers, (j,_) => Boost(j,scale),
                id == "Boost-1500" ? null : BoostThresholdMs, measure);
        }
        bool guarded = Enum.TryParse<GuardMode>(id,out var guard) && Enum.IsDefined(guard) && guard.ToString() == id;
        var policy = id switch
        {
            "FIFO" => Policy.Fifo, "Interval+T" => Policy.Interval, "Prefix+T" => Policy.Prefix,
            "SPJF" or "SPJF+T" or "Peak50-2T" or "Peak50-4T" or "Peak-2T" or "Cutoff50+T" => Policy.Spjf,
            _ when guarded => Policy.Spjf,
            _ => throw new ArgumentException("Неизвестный метод.", nameof(id))
        };
        bool window = guarded || id is "Cutoff50+T" or "Peak50-2T" or "Peak50-4T";
        WaitMemory? memory = guarded || id is "Peak50-2T" or "Peak50-4T" or "Peak-2T"
            ? new(Block,Memory,ThresholdMs,id=="Peak50-4T" ? 4*ThresholdMs : CapMs) : null;
        return Simulator.Run(jobs,workers,policy,id is "FIFO" or "SPJF" ? null : ThresholdMs,measure:measure,
            order:window ? ProtectionOrder.Cutoff : ProtectionOrder.Oldest,
            arrivalWindowMs:window ? WindowMs : 0,memory:memory,
            guard:guarded ? new StartGuard(guard,CapMs,HardBoundMs) : null);
    }
}

public sealed record HeadRisk(int FirstLate, int Deferred, int Crossings, long ExcessMs, long LargestMs,
    int Tests, int Refusals, int Missed, int Violations)
{
    // Вызывать для правил без обгона головы от deadline и с последовательной
    // нумерацией заданий в порядке приёма, как в Workload.Generate.
    public static HeadRisk Measure(string id, long deadline, Job[] jobs, IReadOnlyList<Dispatch> log,
        Action<int,GuardProbe>? onProbe = null)
    {
        // Для каждой головы есть одно первое наблюдение и одно назначение.
        // В момент пропуска смотрим вперёд только для проверки уже принятого решения.
        bool guarded = Enum.TryParse<GuardMode>(id,out _) || id is "BoostJob" or "BoostNext" or "RangeJob";
        int firstLate=0, deferred=0, crossings=0, tests=0, refusals=0, missed=0, violations=0;
        long firstAge=-1, excess=0, largest=0;
        int next=0;
        var issued=new bool[jobs.Length];
        double lastError=0;
        for (int i=0; i<log.Count; i++)
        {
            var d=log[i];
            while (issued[next]) next++;
            var head=jobs[next].Request;
            long age=d.StartMs-head.ArrivalMs;
            if (firstAge<0) firstAge=age;
            if (d.Probe is { } p)
            {
                if (p.AgeMs!=age || p.Allowed!=d.Overtaken) throw new InvalidDataException("Проверка обгона расходится с журналом.");
                onProbe?.Invoke(i+1,p);
                tests++;
                if (!p.Allowed) refusals++;
            }
            if (d.Overtaken)
            {
                if (age>=deadline) throw new InvalidDataException("Обгон после 2T.");
                if (d.Probe is { } passed)
                {
                    long actual=log[i+1].StartMs-d.StartMs;
                    lastError=Math.Max(0,actual-passed.DelayMs);
                    if (lastError>0) missed++;
                }
                else if (guarded) throw new InvalidDataException("Отсутствует оценка обгона.");
            }
            else
            {
                if (firstAge>deadline) firstLate++;
                if (i>0 && log[i-1].Overtaken) deferred++;
                if (firstAge<deadline && age>deadline)
                {
                    crossings++;
                    excess+=age-deadline;
                    largest=Math.Max(largest,age-deadline);
                }
                if (guarded && age>Math.Max(firstAge,deadline+lastError)+1e-8) violations++;
                firstAge=-1;
                lastError=0;
            }
            issued[d.Job.Request.Id-1]=true;
        }
        if (firstLate + crossings != log.Count(d => d.WaitMs > deadline))
            throw new InvalidDataException("Состав всех превышений срока не совпадает с журналом ожиданий.");
        if (violations!=0 || (id=="Hard" && (missed!=0 || crossings!=0)))
            throw new InvalidDataException("Нарушена оценка старта старейшего.");
        return new(firstLate,deferred,crossings,excess,largest,tests,refusals,missed,violations);
    }
}
