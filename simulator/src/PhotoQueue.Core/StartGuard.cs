namespace PhotoQueue.Core;

public enum GuardMode { Point, JobUpper, NextUpper, Wide, Hard }

// В оценку занятости фактическая длительность задания не входит.
public readonly record struct Occupied(long StartMs, double UpperMs);
public sealed record GuardProbe(int CandidateId, long AgeMs, double DelayMs, bool Allowed);

public sealed record StartGuard(GuardMode Mode, long DeadlineMs, long? HardBoundMs = null)
{
    internal void Validate()
    {
        if (!Enum.IsDefined(Mode)) throw new ArgumentOutOfRangeException(nameof(Mode));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(DeadlineMs);
        if (Mode == GuardMode.Hard && HardBoundMs is null or <= 0)
            throw new ArgumentOutOfRangeException(nameof(HardBoundMs));
    }

    public double Upper(Pending job) => Mode switch
    {
        GuardMode.Point => job.PredictionMs,
        GuardMode.Wide => job.UpperMs * (job.UpperMs / job.PredictionMs),
        GuardMode.Hard => HardBoundMs ?? throw new ArgumentException("Не задана строгая граница."),
        _ => job.UpperMs
    };

    // Вызывается, только если предложен обгон. Остальные исполнители известны
    // по факту занятости и оценкам, сохранённым на их собственных стартах.
    public GuardProbe Check(long nowMs, Pending head, Pending candidate, int freeWorker,
        IReadOnlyList<Occupied?> workers)
    {
        double delay = Upper(candidate);
        if (Mode != GuardMode.JobUpper)
            for (int i = 0; i < workers.Count; i++)
            {
                if (i == freeWorker) continue;
                if (workers[i] is not { } busy) { delay = 0; break; }
                double remaining = busy.UpperMs - (nowMs - busy.StartMs);
                // Просроченная граница опровергнута фактом занятости.
                if (remaining > 0) delay = Math.Min(delay, remaining);
            }
        long age = nowMs - head.ArrivalMs;
        return new GuardProbe(candidate.Id, age, delay, age < DeadlineMs && delay <= DeadlineMs - age);
    }
}
