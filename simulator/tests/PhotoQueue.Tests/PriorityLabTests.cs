using PhotoQueue.Lab;

internal static class PriorityLabTests
{
    private static void Check(bool success)
    {
        if (!success) throw new InvalidOperationException("Ошибка воспроизведения новой серии в лаборатории.");
    }

    private static readonly PriorityRequest Settings=new(281001,10000,1,2,10,1,.97,.45,.2,50,10,false,false);

    public static void Reproduce()
    {
        var result=PriorityLab.Run(Settings);
        var map=result.Rows.ToDictionary(r=>r.Method);
        Check(map.Count==21 && map.Values.All(r=>r.Jobs==10000 && r.Large==1985));
        Check(map["SPJF+T"].SumMs==42349496 && map["Boost-1500@4000"].SumMs==41220875);
        Check(map["Peak50-2T"].SumMs==40591978 && map["Peak50-2T"].Crossings==70);
        Check(map["JobUpper"].SumMs==40585405 && map["JobUpper"].Crossings==0);
        Check(map["NextUpper"] is { SumMs:40640207, P99Ms:13753, Late:2480, FirstLate:2477, Refusals:166 });
        Check(result.Examples.Any(x=>x is { Method:"NextUpper", Step:6451, Candidate:6454, AgeMs:5897,
            Allowed:true, ActualMs:108 }));
    }

    public static void Validate()
    {
        var settings=Settings with { Jobs=100, LargeShare=0, WindowMs=0, Repetitions=2 };
        var z=PriorityLab.Run(settings);
        Check(z.Rows.Count==42 && z.Rows.All(r=>r.P99Ms==null && r.Large==0));
        int errors=0;
        try { PriorityLab.Run(settings with { Repetitions=31 }); } catch (ArgumentException) { errors++; }
        try { PriorityLab.Run(settings with { Seed=int.MaxValue }); } catch (ArgumentException) { errors++; }
        try { PriorityLab.Run(settings with { Block=0 }); } catch (ArgumentException) { errors++; }
        try { PriorityLab.Run(settings,new CancellationToken(true)); } catch (OperationCanceledException) { errors++; }
        Check(errors==4);
    }
}
