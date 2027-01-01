namespace PhotoQueue.Core;

public enum Policy { Fifo, Spjf, Interval, IntervalK, Prefix, Adaptive, Gain, MinGain }
public enum Reason { Fifo, Aging, Head, Shortest, Separated, Overlap, Alternative, GroupGain, Rank, Guard }
public enum ProtectionOrder { Oldest, SameTime, Cohort, CohortPrefix, Cutoff, LastLPT, CutoffLPT }

// Планировщик видит только сведения, доступные до начала загрузки.
public sealed record Pending(int Id, long ArrivalMs, double PredictionMs, double LowerMs, double UpperMs);

// Индексы в исходной очереди. CandidateIndex — предложение до проверки
// интервалов, Index — фактический выбор. Для LPT кандидат имеет наибольший прогноз.
public readonly record struct Decision(int Index, int CandidateIndex, Reason Reason);

public sealed record Job(Pending Request, long ServiceMs, bool IsLarge);

public readonly record struct Crossings(int Count, int Inversions, int Ties)
{
    public bool Wrong => Inversions > 0;
    public bool Tied => Inversions == 0 && Ties > 0;
}

public sealed record Dispatch(
    Job Job, int Worker, long StartMs, int QueueLength, int CandidateId, int K,
    Reason Reason, Crossings Assigned, Crossings EarlierStart, long DecisionTicks, int ProtectedRemaining = 0)
{
    public long? MemoryThresholdMs { get; init; }
    public GuardProbe? Probe { get; init; }
    public long FinishMs => checked(StartMs + Job.ServiceMs);
    public long WaitMs => StartMs - Job.Request.ArrivalMs;
    public long LatencyMs => FinishMs - Job.Request.ArrivalMs;
    public bool Overtaken => Assigned.Count > 0;
    public bool Alternative => Overtaken && Assigned.Count != K;
    public int Inversions => Assigned.Inversions;
    public int Ties => Assigned.Ties;
    public bool Wrong => Assigned.Wrong;
    public bool Tied => Assigned.Tied;
}
