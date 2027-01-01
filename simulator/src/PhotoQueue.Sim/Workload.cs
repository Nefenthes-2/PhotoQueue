using PhotoQueue.Core;

namespace PhotoQueue.Sim;

public sealed record Calibration(double LogRadius, MarginCurve? Curve, double ErrorRms = 0);

public sealed record Workload(Job[] Jobs, double LogRadius, MarginCurve? Curve = null, double ErrorRms = 0)
{
    private readonly record struct Ranges(int SmallMin, int SmallMax, int LargeMin, int LargeMax)
    {
        public int Duration(Random random, bool large) => large
            ? random.Next(LargeMin, LargeMax + 1) : random.Next(SmallMin, SmallMax + 1);
        public double Mean(double share) => (1 - share) * (SmallMin + SmallMax) / 2
            + share * (LargeMin + LargeMax) / 2;
    }

    // При доле крупных 20% у двух смесей одно среднее, но разная форма распределения.
    private static Ranges Classes(bool adjacent) => adjacent
        ? new(80, 400, 401, 1479) : new(80, 220, 800, 1800);
    public static double MeanServiceMs(double largeShare, bool adjacentSizes = false) =>
        Classes(adjacentSizes).Mean(largeShare);

    public static ServiceProfile CreateProfile(int seed, int count, double largeShare, bool adjacentSizes = false)
    {
        var seeds = new Random(seed);
        for (int i = 0; i < 3; i++) seeds.Next();
        var random = new Random(seeds.Next()); // отдельная выборка длительностей
        var values = new long[count];
        var sizes = Classes(adjacentSizes);
        for (int i = 0; i < count; i++)
            values[i] = sizes.Duration(random, random.NextDouble() < largeShare);
        return new ServiceProfile(values);
    }

    public static Workload Generate(int seed, int count, int workers, int batchSize,
        double load, double sigma, double coverage, int calibrationCount,
        double largeShare = 0.2, bool compareMethods = false,
        bool adjacentSizes = false, bool irregularArrivals = false, int batchStepMs = 0)
    {
        var calibration = Calibrate(seed, sigma, coverage, calibrationCount, count, compareMethods);
        return Generate(seed, count, workers, batchSize, load, sigma, largeShare, calibration,
            adjacentSizes, irregularArrivals, batchStepMs);
    }

    internal static Workload Generate(int seed, int count, int workers, int batchSize, double load,
        double sigma, double largeShare, Calibration calibration,
        bool adjacentSizes = false, bool irregularArrivals = false, int batchStepMs = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(batchStepMs);
        // Изменение калибровки не должно менять длительности и ошибки в тестовом потоке.
        var seeds = new Random(seed);
        var durations = new Random(seeds.Next());
        var errors = new Random(seeds.Next());
        seeds.Next(); // поток калибровочных ошибок
        seeds.Next(); // поток калибровочных длительностей
        var periods = irregularArrivals ? new Random(seeds.Next()) : null;

        double radius = calibration.LogRadius;
        double lowerFactor = Math.Exp(-radius);
        double upperFactor = Math.Exp(radius);
        var sizes = Classes(adjacentSizes);
        double batchPeriodMs = batchSize * sizes.Mean(largeShare) / (load * workers);
        double latest = 0;
        var jobs = new Job[count];

        for (int i = 0; i < count; i++)
        {
            bool large = durations.NextDouble() < largeShare;
            int service = sizes.Duration(durations, large);
            if (i > 0 && i % batchSize == 0)
                latest = periods is null ? (i / batchSize) * batchPeriodMs
                    : latest - batchPeriodMs * Math.Log(1 - periods.NextDouble());
            long arrival = checked((long)Math.Round(latest, MidpointRounding.AwayFromZero) +
                (long)batchStepMs * (i % batchSize));
            double prediction = service * Math.Exp(sigma * StandardNormal(errors));
            var request = new Pending(i + 1, arrival, prediction,
                prediction * lowerFactor, prediction * upperFactor);
            jobs[i] = new Job(request, service, large);
        }

        // При длинном шаге следующая партия может начаться до конца предыдущей.
        // Перенумерация идёт до передачи массива всем сравниваемым методам.
        if (batchStepMs > 0 && batchSize > 1)
            jobs = jobs.OrderBy(j => j.Request.ArrivalMs).ThenBy(j => j.Request.Id)
                .Select((j,i) => j with { Request = j.Request with { Id = i + 1 } }).ToArray();
        return new Workload(jobs, radius, calibration.Curve, calibration.ErrorRms);
    }

    public static Calibration Calibrate(int seed, double sigma, double coverage, int count, int jobs,
        bool compareMethods)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(seed);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(jobs);
        if (!(coverage > 0 && coverage <= 1)) throw new ArgumentOutOfRangeException(nameof(coverage));
        if (!double.IsFinite(sigma) || sigma < 0) throw new ArgumentOutOfRangeException(nameof(sigma));
        var seeds = new Random(seed);
        seeds.Next(); // поток длительностей
        seeds.Next(); // поток тестовых ошибок
        var random = new Random(seeds.Next());

        // На калибровке имеются парные измерения. В модели ln(прогноз / факт) = σZ.
        var errors = new double[count];
        for (int i = 0; i < count; i++)
            errors[i] = sigma * StandardNormal(random);
        var curve = compareMethods ? MarginCurve.Calibrate(errors, coverage, Math.Max(1, jobs - 1)) : null;
        for (int i = 0; i < count; i++) errors[i] = Math.Abs(errors[i]);
        Array.Sort(errors);
        int rank = (int)Math.Ceiling(coverage * count);
        return new(errors[rank - 1], curve, Math.Sqrt(errors.Average(e => e * e)));
    }

    private static double StandardNormal(Random random)
    {
        // Преобразование Бокса — Мюллера. Аргумент логарифма лежит в (0, 1].
        double u = 1 - random.NextDouble();
        double angle = Math.Tau * random.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(angle);
    }

    public static Job[] Counterexample()
    {
        static Job Exact(int id, long arrival, long service, bool large = false) =>
            new(new Pending(id, arrival, service, service, service), service, large);

        // A, B, C поступают в момент 0, D, E, F, G — через 10 секунд.
        return
        [
            Exact(1, 0, 10_000, large: true),
            Exact(2, 0, 2_000),
            Exact(3, 0, 1_000),
            Exact(4, 10_000, 1_000),
            Exact(5, 10_000, 1_000),
            Exact(6, 10_000, 1_000),
            Exact(7, 10_000, 1_000)
        ];
    }
}
