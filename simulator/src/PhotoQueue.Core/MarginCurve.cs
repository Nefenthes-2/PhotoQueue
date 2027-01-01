using System.Numerics;

namespace PhotoQueue.Core;

/// <summary>
/// Минимальный разрыв между логарифмами прогнозов для обхода k заданий.
/// Таблица полностью строится до приёма тестовых заданий.
/// </summary>
public sealed class MarginCurve
{
    private readonly double[] gaps;
    private readonly double[] ratios;

    private MarginCurve(double[] values)
    {
        gaps = values;
        ratios = Array.ConvertAll(values, Math.Exp);
        if (!double.IsFinite(ratios[^1]))
            throw new ArgumentOutOfRangeException(nameof(values), "Слишком большой разрыв между прогнозами.");
    }

    public static MarginCurve Constant(double logGap)
    {
        if (!double.IsFinite(logGap) || logGap < 0)
            throw new ArgumentOutOfRangeException(nameof(logGap));
        return new([logGap]);
    }

    // k = 1, 2, 3..4, 5..8, ... У постоянной кривой одна ступень.
    private int Level(int k)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(k);
        int level = gaps.Length == 1 ? 0 : 32 - BitOperations.LeadingZeroCount((uint)(k - 1));
        if (level >= gaps.Length)
            throw new ArgumentOutOfRangeException(nameof(k), "Для такой очереди недостаточно ступеней калибровки.");
        return level;
    }

    public double LogGap(int k) => gaps[Level(k)];
    public double Ratio(int k) => ratios[Level(k)];

    public IReadOnlyList<double> LogGaps => Array.AsReadOnly(gaps);

    public static MarginCurve Calibrate(IEnumerable<double> logErrors, double coverage, int maxK)
    {
        ArgumentNullException.ThrowIfNull(logErrors);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxK);
        if (!(coverage > 0 && coverage <= 1)) throw new ArgumentOutOfRangeException(nameof(coverage));
        double[] sample = logErrors.Order().ToArray();
        if (sample.Length == 0 || !sample.All(double.IsFinite))
            throw new ArgumentException("Для калибровки нужны конечные логарифмические ошибки.", nameof(logErrors));

        var gaps = new List<double>();
        int n = sample.Length;
        var powers = new double[n + 1];
        for (int i = 0; i <= n; i++) powers[i] = (double)i / n;

        // Условно на ошибке кандидата e: P(max e_i − e <= d) = F(e + d)^k.
        // Оба указателя движутся только вперёд по отсортированной выборке.
        bool Reaches(double gap)
        {
            double total = 0;
            int right = 0;
            foreach (double error in sample)
            {
                while (right < n && sample[right] - error <= gap) right++;
                total += powers[right];
            }
            return total >= coverage * n;
        }

        for (long k = 1; ; k *= 2)
        {
            double low = 0;
            double high = sample[^1] - sample[0];
            if (Reaches(0)) high = 0;
            else if (coverage < 1)
            {
                // Возвращаем именно границу эмпирической ступени, без запаса из-за округления.
                for (int iteration = 0; iteration < 48; iteration++)
                {
                    double middle = (low + high) / 2;
                    if (Reaches(middle)) high = middle;
                    else low = middle;
                }
                int right = 0;
                double edge = 0;
                foreach (double error in sample)
                {
                    while (right < n && sample[right] - error <= high) right++;
                    edge = Math.Max(edge, sample[right - 1] - error);
                }
                high = edge;
            }
            gaps.Add(high);
            if (k >= maxK) break;
            for (int i = 0; i <= n; i++) powers[i] *= powers[i];
        }
        return new(gaps.ToArray());
    }
}
