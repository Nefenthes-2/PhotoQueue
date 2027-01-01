namespace PhotoQueue.Core;

public interface IStagePriority
{
    double Mean { get; }
    double Score(long progress, double forecast);
}

/// <summary>
/// Эмпирическое распределение длительностей на независимой выборке.
/// После u мс работы учитываем только наблюдения с длительностью строго больше u.
/// </summary>
public sealed class ServiceProfile : IStagePriority
{
    private readonly long[] ordered;
    private readonly double[] suffix;

    public ServiceProfile(IEnumerable<long> observations)
    {
        ordered = observations.Order().ToArray();
        if (ordered.Length == 0 || ordered[0] <= 0)
            throw new ArgumentException("Нужны положительные измерения длительности.", nameof(observations));
        suffix = new double[ordered.Length + 1];
        for (int i = ordered.Length - 1; i >= 0; i--) suffix[i] = suffix[i + 1] + ordered[i];
    }

    public double Mean => suffix[0] / ordered.Length;

    double IStagePriority.Score(long progress, double forecast) => Remaining(progress, forecast);

    public IEnumerable<(long ServiceMs, int Count)> Histogram() =>
        ordered.GroupBy(x => x).Select(group => (group.Key, group.Count()));

    public double Remaining(long progress, double forecast)
    {
        if (progress == 0) return forecast;
        return ObservedRemaining(progress) ?? Math.Max(1, forecast - progress);
    }

    public double? ObservedRemaining(long progress)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(progress);
        int left = 0, right = ordered.Length;
        while (left < right)
        {
            int middle = left + (right - left) / 2;
            if (ordered[middle] <= progress) left = middle + 1;
            else right = middle;
        }
        return left == ordered.Length ? null
            : suffix[left] / (ordered.Length - left) - progress;
    }

    // При высокой загрузке пауза задерживает и следующие задания. 1/(1−ρ) —
    // эвристический множитель для цены возобновления, а не наблюдаемая задержка.
    public static double SwitchPenalty(long cost, double estimatedLoad)
    {
        if (cost == 0) return 0;
        return estimatedLoad >= 1 ? double.PositiveInfinity : cost / (1 - estimatedLoad);
    }
}
