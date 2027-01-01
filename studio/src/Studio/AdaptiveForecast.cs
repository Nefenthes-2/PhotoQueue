namespace Studio;

// Operational mode only. A fixed study still uses Predictor/Forecast exactly as
// before. Timing evidence here is restricted to completed, compatible work.
internal sealed class AdaptiveForecast
{
    internal sealed record Point(string Digest, string Format, double Pixels, double Bytes,
        double Fill, double Base, double Actual, long End);
    private readonly Point[] history;
    private readonly Dictionary<string, Point> known;
    private readonly List<Point> recent = [];
    private readonly Recipe recipe;
    private readonly bool verifyReference;
    private readonly double? coldReference;

    public AdaptiveForecast(Recipe recipe, IEnumerable<Photo>? previous = null, bool verifyReference = false)
    {
        this.recipe = recipe;
        this.verifyReference = verifyReference;
        var finished = (previous ?? []).Where(Completed).OrderBy(p => p.Order).ToArray();
        var seen = new HashSet<int>();
        var warm = new List<Point>();
        var starts = new List<double>();
        foreach (var p in finished)
        {
            bool first = seen.Add(p.Worker);
            if (p.Dispatch?.First ?? first) starts.Add(Actual(p));
            else warm.Add(ToPoint(p));
        }
        // Each past original has at most one vote, regardless of duplicate files.
        history = warm.GroupBy(x => x.Digest).Select(g =>
            g.First() with { Actual = Median(g.Select(x => x.Actual)) }).ToArray();
        known = history.ToDictionary(x => x.Digest);
        if (history.Length != 0)
        {
            var steady = Median(history.Select(x => x.Actual));
            var slow = starts.Where(x => x > 2 * steady).ToArray();
            if (slow.Length != 0) coldReference = Median(slow);
        }
    }

    private static bool Completed(Photo p) => p.State == "done" && p.Start != null && p.End != null
        && p.Sha256 != null && p.Format != null && p.Height > 0 && p.Width > 0;
    private static double Actual(Photo p) => Math.Max(1L, p.End!.Value - p.Start!.Value);
    private static double Median(IEnumerable<double> values)
    {
        var a = values.Order().ToArray();
        return (a[(a.Length - 1) / 2] + a[a.Length / 2]) * .5;
    }
    private double Fill(Photo p)
    {
        // Fraction of the output rectangle containing photo content, ignoring
        // padded borders. Using geometry avoids inspecting the image pixels.
        if (recipe.Fit != "pad") return 1;
        double area = 0, filled = 0;
        foreach (var v in recipe.Versions)
        {
            var zoom = Math.Min((double)v.Width / p.Width, (double)v.Height / p.Height);
            filled += p.Width * (double)p.Height * zoom * zoom;
            area += v.Width * (double)v.Height;
        }
        return filled / area;
    }

    private Point ToPoint(Photo p)
    {
        double baseline = p.BasePrediction ?? Predictor.Estimate(new(p.Format!,p.Width,p.Height),recipe,p.Bytes).Prediction;
        return new(p.Sha256!, p.Format!, p.Width * (double)p.Height, p.Bytes, Fill(p),
            baseline, Actual(p), p.End!.Value);
    }

    private double Nearest(Photo p, Point[] observations)
    {
        var pixels = p.Width * (double)p.Height;
        var fill = Fill(p);
        var baseline = p.BasePrediction!.Value;
        // Only five neighbours are needed. Avoid allocating/sorting one array
        // per admitted input for the full 2000-file case.
        Span<double> distance = stackalloc double[5];
        Span<double> prices = stackalloc double[5];
        int n = 0;
        foreach (var q in observations)
        {
            var d = .65 * Math.Abs(Math.Log(pixels / q.Pixels))
                + Math.Abs(Math.Log((p.Bytes + 20000d) / (q.Bytes + 20000d)))
                + 2 * Math.Abs(fill - q.Fill) + (p.Format == q.Format ? 0 : 1.75);
            if (n == 5 && d >= distance[4]) continue;
            int k = Math.Min(n,4);
            while (k > 0 && d < distance[k - 1])
            {
                distance[k] = distance[k - 1];
                prices[k] = prices[k - 1];
                k--;
            }
            distance[k] = d;
            prices[k] = q.Actual * Math.Clamp(baseline / q.Base, .6, 1.8);
            n = Math.Min(5, n + 1);
        }
        double sum = 0, weights = 0;
        for (int i = 0; i < n; i++)
        {
            double w = 1 / Math.Pow(.25 + distance[i], 2);
            sum += w * prices[i];
            weights += w;
        }
        return n > 0 ? sum / weights : baseline;
    }

    public (double Value, string Source) Reference(Photo p)
    {
        if (p.Calibrated) return (p.Prediction,"learned");
        if (p.Sha256 != null && known.TryGetValue(p.Sha256, out var same)) return (same.Actual,"reference");
        return history.Length > 0 ? (Nearest(p,history),"similar") : (p.BasePrediction!.Value,"initial");
    }

    // All updates are under the existing host lock. A new measurement cannot
    // change the score of a ticket that has already been inserted into the queue.
    public void Observe(Photo p)
    {
        if (!Completed(p) || p.Dispatch is not { First: false } || p.ReferencePrediction is not > 0) return;
        var entry = ToPoint(p) with { Base = p.ReferencePrediction.Value };
        recent.RemoveAll(x => x.Digest == entry.Digest);
        recent.Add(entry);
        if (recent.Count > 32) recent.RemoveAt(0);
    }

    public Reading Estimate(Photo p, long at, bool cold = false)
    {
        var peers = recent.AsEnumerable().Reverse().Where(x => x.End < at && x.Digest != p.Sha256)
            .Take(8).ToArray();
        var source = p.ReferenceSource ?? p.AdmissionSource ?? "initial";
        double reference = p.ReferencePrediction ?? p.Prediction;
        if (verifyReference && (source is "reference" or "similar") && peers.Length < 3)
        {
            double baseline = p.BasePrediction!.Value;
            return new(baseline, "unconfirmed", peers.Length, cold, false, baseline/reference);
        }
        if (cold && coldReference.HasValue && !verifyReference)
            return new(coldReference.Value, "cold", 0, true, false, 1);
        if ((source is "initial" or "live") && peers.Length >= 2)
        {
            double result = Nearest(p, peers);
            return new(Math.Clamp(result, 1, 180000), "live", peers.Length, cold, false, result/reference);
        }
        // Work rate can change between batches. Use only *earlier* completed
        // observations with their original unadjusted reference, not the last
        // adjusted prediction (which would create a feedback loop).
        double scale = 1;
        if ((source is "learned" or "similar" or "reference") && peers.Length >= 3)
        {
            double observed = Median(peers.Select(x => x.Actual / x.Base));
            if (source != "learned" || observed is < .8 or > 1.25)
                scale = Math.Clamp(observed, .2, 5);
        }
        return new(Math.Clamp(reference * scale, 1, 180000), source, peers.Length, cold, source == "reference", scale);
    }
}
