using PhotoQueue.Core;

internal static class GuardTests
{
    private static Pending Request(int id,long a,double prediction,double upper) =>
        new(id,a,prediction,prediction/2,upper);

    private static void Check(bool success)
    {
        if (!success) throw new InvalidOperationException("Ошибка оценки до следующего старта.");
    }

    public static void Edges()
    {
        var guard=new StartGuard(GuardMode.NextUpper,6000);
        var head=Request(1,0,1200,2400);
        var j=Request(2,1,100,200);
        Check(guard.Check(5800,head,j,0,[null]).Allowed);
        Check(!guard.Check(5801,head,j,0,[null]).Allowed);
        Check(guard.Check(5999,head,j,0,[null,null]).Allowed);
        Check(!guard.Check(6000,head,j,0,[null,null]).Allowed);
        // Исполнитель занят дольше своей верхней оценки или ровно столько.
        foreach (int upper in new[]{500,900})
            Check(!guard.Check(5900,head,j,0,[null,new(5000,upper)]).Allowed);
        var test=guard.Check(5900,head,j,0,[null,new(5000,1000),new(4600,1100)]);
        Check(test.DelayMs==100 && test.Allowed);
        Check(guard.Upper(j)==200 && (guard with { Mode=GuardMode.Wide }).Upper(j)==400);
        Check(!(guard with { Mode=GuardMode.JobUpper }).Check(5900,head,j,0,[null,null]).Allowed);
    }

    public static void NoOracle()
    {
        // У двух входов одинаковы доступные сведения и различен действительный
        // остаток другого процесса. Оценка и выбор должны совпадать.
        IReadOnlyList<Dispatch> Run(int real,int upper)
        {
            Job[] jobs=[new(Request(1,0,100,100),5900,true),new(Request(2,0,200,upper),real,true),
                new(Request(3,1,1000,2000),1200,true),new(Request(4,2,100,200),200,false)];
            return Simulator.Run(jobs,2,Policy.Spjf,null,measure:false,guard:new(GuardMode.NextUpper,6000));
        }
        foreach (int upper in new[]{5800,6000,6300})
        {
            var a=Run(5901,upper);
            var b=Run(6500,upper);
            Check(a[2].StartMs==5900 && a[2].Probe==b[2].Probe && a[2].Job.Request.Id==b[2].Job.Request.Id);
            Check(a[2].Probe?.Allowed==(upper==6000));
            if (upper==6000) Check(a[3].WaitMs<6000 && b[3].WaitMs>6000);
        }
    }

    public static void ExtraChoice()
    {
        static Job Photo(int id, int t, int p) => new(new Pending(id,t,p,p,p),p,false);
        // Пустая система, два исполнителя. Начальный поток создаёт ту же очередь
        // A,B,C,D,E при разнице в 100 мс между освобождениями процессов.
        foreach (bool swap in new[] {false,true})
        {
            var data=Enumerable.Range(1,14).Select(id=>Photo(id,0,id<=6?1000:id==7?1400:1500))
                .Concat([Photo(15,3000,300),Photo(16,3001,200),Photo(17,3060,swap?100:400),
                         Photo(18,3061,swap?400:100),Photo(19,3062,100)]).ToArray();
            Dispatch[] Run(GuardMode guard) =>
                Simulator.Run(data,2,Policy.Spjf,3000,measure:false,order:ProtectionOrder.Cutoff,
                    arrivalWindowMs:50,memory:new WaitMemory(10,1000,3000,6000),
                    guard:new StartGuard(guard,6000)).ToArray();
            var job=Run(GuardMode.JobUpper);
            var all=Run(GuardMode.NextUpper);
            Check(job[14].StartMs==8900 && all[14].StartMs==8900);
            Check(!job[14].Overtaken && all[14].Overtaken && all[15].WaitMs==6000);
            if (!swap)
            {
                Check(job.Skip(14).Select(d=>d.StartMs-8900).SequenceEqual(new long[]{0,100,300,300,400}));
                Check(all.Skip(14).Select(d=>d.StartMs-8900).SequenceEqual(new long[]{0,100,200,400,500}));
            }
            Check(job.Sum(d=>d.LatencyMs)==97116 && all.Sum(d=>d.LatencyMs)==(swap?97016:97216));
        }
    }

    public static void Group()
    {
        Job[] data=[new(Request(1,0,100,200),5900,true),new(Request(2,1,1200,1800),300,true),
                    new(Request(3,2,100,200),150,false),new(Request(4,80,5,10),10,false)];
        var log=Simulator.Run(data,1,Policy.Spjf,3000,measure:false,order:ProtectionOrder.Cutoff,
            arrivalWindowMs:50,guard:new(GuardMode.NextUpper,6000));
        Check(log[1].Probe is { CandidateId:3, Allowed:false } && log[1].Job.Request.Id==2);
        Check(log[1].ProtectedRemaining==2 && log[2].ProtectedRemaining==1 && log[2].Job.Request.Id==3);
        Check(log[2].WaitMs>6000); // Голову впервые увидели уже поздно.
    }
}
