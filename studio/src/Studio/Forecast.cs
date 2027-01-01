namespace Studio;

public sealed record Training(string BatchId, int FitCount, int CalibrationCount, double Factor);

// Optional correction to the engineering estimate. Model input never includes this
// batch, actual service times for pending jobs, names or predicted class labels.
public sealed record Forecast(Training Training, double[] Coefficients, HashSet<string> Exclude)
{
    public static bool Compatible(Settings old, Settings next) =>
        old.Workers == next.Workers && old.Threads == next.Threads &&
        old.Recipe.Fit == next.Recipe.Fit && old.Recipe.Transparent == next.Recipe.Transparent &&
        old.Recipe.Watermark.Length == next.Recipe.Watermark.Length &&
        old.Recipe.Versions.SequenceEqual(next.Recipe.Versions);

    private static double[] Features(Header h, long bytes) =>
    [
        1, Math.Log(1 + h.Width * (double)h.Height / 1e6), Math.Log(1 + bytes / 65536d),
        h.Format == "webp" ? 1 : 0, h.Format == "png" ? 1 : 0
    ];

    private static double Correct(double baseline, double[] weights, Header h, long bytes)
    {
        double[] x = Features(h, bytes);
        double value = 0;
        for (int i = 0; i < x.Length; i++) value += x[i] * weights[i];
        return Math.Clamp(baseline * Math.Exp(Math.Clamp(value, -2.3, 2.3)), 1, 180000);
    }

    public (double Prediction, double Factor, bool Applied) Predict(Header h, long bytes, double baseline, string digest)
        => Exclude.Contains(digest) ? (baseline, 2.2, false)
            : (Correct(baseline, Coefficients, h, bytes), Training.Factor, true);

    public static Forecast? Train(BatchInfo info, IEnumerable<Photo> photos)
    {
        // Skip the first job per process to limit cold-start distortion. Split by
        // digest before fitting: repeated files can never cross the split.
        var data = photos.Where(p => p.State == "done" && p.Sha256 != null)
            .GroupBy(p => p.Worker).SelectMany(g => g.OrderBy(p => p.Order).Skip(1))
            .DistinctBy(p => p.Sha256).OrderBy(p => p.Sha256, StringComparer.Ordinal).ToArray();
        if (data.Length < 40) return null;
        static Header Image(Photo p) => new(p.Format!, p.Width, p.Height);
        static double Actual(Photo p) => Math.Max(1, p.End!.Value - p.Start!.Value);
        double Base(Photo p) => Predictor.Estimate(Image(p), info.Settings.Recipe, p.Bytes).Prediction;
        var training = data.Where((_, i) => i % 4 != 0).ToArray();
        var calibration = data.Where((_, i) => i % 4 == 0).ToArray();
        const int n = 5;
        var gram = new double[n, n + 1];
        foreach (var photo in training)
        {
            double[] x = Features(Image(photo), photo.Bytes);
            double label = Math.Log(Actual(photo) / Base(photo));
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++) gram[i, j] += x[i] * x[j];
                gram[i, n] += x[i] * label;
            }
        }
        // Ridge penalty 1, excluding the intercept. Positive definite for n_train > 0.
        for (int i = 1; i < n; i++) gram[i, i]++;
        for (int i = 0; i < n; i++)
        {
            var pivot = gram[i, i];
            for (int j = i; j <= n; j++) gram[i, j] /= pivot;
            for (int row = 0; row < n; row++)
            {
                if (row == i) continue;
                var k = gram[row, i];
                for (int j = i; j <= n; j++) gram[row, j] -= k * gram[i, j];
            }
        }
        double[] weights = Enumerable.Range(0, n).Select(i => gram[i, n]).ToArray();
        var deviations = calibration.Select(p => Math.Abs(Math.Log(Actual(p) /
            Correct(Base(p), weights, Image(p), p.Bytes)))).Order().ToArray();
        int quantile = (int)Math.Ceiling(.9 * deviations.Length) - 1;
        double factor = Math.Exp(deviations[quantile]);
        return new(new(info.Id, training.Length, calibration.Length, factor), weights,
            data.Select(p => p.Sha256!).ToHashSet());
    }
}
