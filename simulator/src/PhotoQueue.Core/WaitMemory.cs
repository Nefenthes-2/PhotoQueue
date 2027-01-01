namespace PhotoQueue.Core;

/// <summary>Параметры одинаковы для всех потоков. История создаётся заново для каждого прогона.</summary>
public sealed record WaitMemory(int Window, int Capacity, long ReserveMs, long CeilingMs)
{
    public WaitPeak Start(long baseMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(baseMs);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Window);
        ArgumentOutOfRangeException.ThrowIfLessThan(Capacity, Window);
        ArgumentOutOfRangeException.ThrowIfNegative(ReserveMs);
        ArgumentOutOfRangeException.ThrowIfLessThan(CeilingMs, baseMs);
        return new WaitPeak(this, baseMs);
    }
}

/// <summary>Максимум скользящего среднего по полным окнам последних назначений.</summary>
public sealed class WaitPeak
{
    private readonly WaitMemory settings;
    private readonly long baseMs;
    private readonly Queue<long> recent = new();
    private readonly LinkedList<(long First, long Mean)> peaks = new();
    private long observed;
    private Int128 sum; // Сумма даже нескольких long.MaxValue может не поместиться в Int64.

    internal WaitPeak(WaitMemory settings, long baseMs)
    {
        this.settings = settings;
        this.baseMs = baseMs;
    }

    public long PeakMs => peaks.First?.Value.Mean ?? 0;
    public long ThresholdMs => Math.Clamp(PeakMs - settings.ReserveMs, baseMs, settings.CeilingMs);

    public void Observe(long waitMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(waitMs);
        observed++;
        recent.Enqueue(waitMs);
        sum += waitMs;
        if (recent.Count > settings.Window) sum -= recent.Dequeue();
        if (recent.Count < settings.Window) return;

        // Кандидаты хранятся по убыванию среднего. Каждое окно входит один раз
        // и покидает список не более одного раза, то есть O(1) амортизированно.
        long mean = (long)(sum / settings.Window);
        while (peaks.First is { } head && head.Value.First <= observed - settings.Capacity)
            peaks.RemoveFirst();
        while (peaks.Last is { } tail && tail.Value.Mean <= mean)
            peaks.RemoveLast();
        peaks.AddLast((observed - settings.Window + 1, mean));
    }
}
