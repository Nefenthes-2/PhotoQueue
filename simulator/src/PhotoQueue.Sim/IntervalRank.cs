using PhotoQueue.Core;

namespace PhotoQueue.Sim;

/// <summary>Дополнительный сдвиг ранга по положению прогнозного интервала относительно ориентира.</summary>
public sealed record IntervalRank(int CutoffMs, int ShiftMs, int ScaleMs, bool PointOnly = false)
{
    public double Fraction(Pending j)
    {
        if (PointOnly) return j.PredictionMs <= CutoffMs ? 1 : 0;
        if (j.UpperMs <= CutoffMs) return 1;
        if (j.LowerMs >= CutoffMs) return 0;
        double low = Math.Log(j.LowerMs), high = Math.Log(j.UpperMs);
        if (high == low) return .5; // Границы неразличимы с точностью логарифма.
        return Math.Clamp((Math.Log(CutoffMs)-low)/(high-low),0,1);
    }

    public double Score(Pending j)
    {
        double baseRank = ScaleMs == 0 ? j.ArrivalMs : PriorityPlan.Boost(j, ScaleMs);
        return ShiftMs == 0 ? baseRank : baseRank - ShiftMs * Fraction(j);
    }

    public IReadOnlyList<Dispatch> Run(Job[] input, int workers, int deadlineMs, bool guarded, bool measure=false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(CutoffMs);
        ArgumentOutOfRangeException.ThrowIfNegative(ScaleMs);
        ArgumentOutOfRangeException.ThrowIfNegative(ShiftMs);
        // Оценки вычисляем лениво. До появления снимка в очереди его прогноз здесь не читается.
        var cache = new Dictionary<int,double>(input.Length);
        double Rank(Pending j, long now)
        {
            if (!cache.TryGetValue(j.Id, out double value))
                cache[j.Id] = value = Score(j);
            return value;
        }
        return Simulator.RunByRank(input,workers,Rank,deadlineMs,measure,
            guarded ? new StartGuard(GuardMode.JobUpper,deadlineMs) : null);
    }
}
