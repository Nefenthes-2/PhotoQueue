namespace PhotoQueue.Core;

public readonly record struct StageScores(double Expected, double Index);

/// <summary>
/// Таблица рангов на границах этапов. Для каждой возможной выполненной части и
/// точки на шкале ln(прогноза) оцениваем остаток и дискретный ранг Гиттинса.
/// На входе только независимые наблюдения, квант и оценка разброса ошибок.
/// </summary>
public sealed class ConditionalTable
{
    public const int Resolution = 32;
    private readonly int quantum;
    private readonly int firstKnot;
    private readonly StageScores[][] table;

    public IStagePriority Posterior { get; }
    public IStagePriority Index { get; }
    public int Rows => table.Length;
    public int Columns => Rows == 0 ? 0 : table[0].Length;

    private sealed class Priority(ConditionalTable owner, double mean, bool index) : IStagePriority
    {
        public double Mean => mean;
        public double Score(long progress, double forecast)
        {
            var pair = owner.Evaluate(progress, forecast);
            return index ? pair.Index : pair.Expected;
        }
    }

    public ConditionalTable(ServiceProfile profile, int quantumMs, double errorRms)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantumMs);
        if (!double.IsFinite(errorRms) || errorRms < 0) throw new ArgumentOutOfRangeException(nameof(errorRms));
        quantum = quantumMs;
        Posterior = new Priority(this, profile.Mean, false);
        Index = new Priority(this, profile.Mean, true);
        if (errorRms == 0)
        {
            table = [];
            return;
        }

        // В корзину b входят длительности b*q < S <= (b+1)*q.
        var samples = profile.Histogram().Select(x => (x.ServiceMs, x.Count,
            Log: Math.Log(x.ServiceMs), Bin: checked((int)((x.ServiceMs - 1) / quantum)))).ToArray();
        int n = checked(samples[^1].Bin + 1);
        firstKnot = (int)Math.Floor(Math.Max(-745, samples[0].Log - 4 * errorRms) * Resolution);
        int lastKnot = (int)Math.Ceiling(Math.Min(710, samples[^1].Log + 4 * errorRms) * Resolution);
        table = new StageScores[n][];
        for (int b = 0; b < n; b++) table[b] = new StageScores[lastKnot - firstKnot + 1];

        var logs = new double[samples.Length];
        var mass = new double[n];
        var duration = new double[n];
        var maxLog = new double[n];
        for (int knot = firstKnot; knot <= lastKnot; knot++)
        {
            double x = (double)knot / Resolution;
            Array.Fill(maxLog, double.NegativeInfinity);
            for (int i = 0; i < samples.Length; i++)
            {
                double z = (x - samples[i].Log) / Math.Max(errorRms, 1e-12);
                logs[i] = -0.5 * z * z;
                int b = samples[i].Bin;
                maxLog[b] = Math.Max(maxLog[b], logs[i]);
            }
            for (int b = n - 2; b >= 0; b--) maxLog[b] = Math.Max(maxLog[b], maxLog[b + 1]);
            double pivot = double.PositiveInfinity;
            int first = 0;
            for (int level = 0; level < n; level++)
            {
                // Веса для всех уровней пропорциональны одним и тем же числам.
                // Обычно считаем их раз на столбец. Если в хвосте пропадает
                // точность, заново нормируем сдвигом на максимум логарифма.
                if (maxLog[level] < pivot - 400)
                {
                    while (samples[first].Bin < level) first++;
                    pivot = maxLog[level];
                    Array.Clear(mass);
                    Array.Clear(duration);
                    for (int i = first; i < samples.Length; i++)
                    {
                        var s = samples[i];
                        double w = s.Count * Math.Exp(logs[i] - pivot);
                        mass[s.Bin] += w;
                        duration[s.Bin] += s.ServiceMs * w;
                    }
                }
                table[level][knot - firstKnot] = Scores(level, mass, duration);
            }
        }
    }

    private StageScores Scores(int level, double[] mass, double[] duration)
    {
        double total = 0, sum = 0;
        for (int b = level; b < mass.Length; b++)
        {
            total += mass[b];
            sum += duration[b];
        }
        double done = (long)level * quantum;
        double expected = sum / total - done;
        double best = expected, completed = 0, work = 0;
        for (int b = level; b < mass.Length - 1; b++)
        {
            completed += mass[b];
            work += duration[b] - done * mass[b];
            if (completed == 0) continue;
            // Уложившиеся в горизонт тратят остаток целиком. Остальные получают
            // только h мс. Нормирующая сумма сокращается в отношении E / P.
            double horizon = (long)(b + 1 - level) * quantum;
            best = Math.Min(best, (work + horizon * (total - completed)) / completed);
        }
        return new(expected, best);
    }

    public StageScores Evaluate(long progress, double forecast)
    {
        if (progress < 0 || progress % quantum != 0) throw new ArgumentOutOfRangeException(nameof(progress));
        if (!(forecast > 0) || !double.IsFinite(forecast)) throw new ArgumentOutOfRangeException(nameof(forecast));
        long level = progress / quantum;
        if (level >= Rows)
        {
            double remaining = Math.Max(1, forecast - progress);
            return new(remaining, remaining);
        }
        var row = table[level];
        double at = Math.Clamp(Math.Log(forecast) * Resolution - firstKnot, 0, row.Length - 1);
        int left = (int)at;
        if (left == row.Length - 1) return row[left];
        double t = at - left;
        var a = row[left];
        var b = row[left + 1];
        return new((1-t)*a.Expected + t*b.Expected, (1-t)*a.Index + t*b.Index);
    }
}
