using PhotoQueue.Core;
using PhotoQueue.Bounds;

internal static class BoundTests
{
    static Pending Estimate(int id, int lo, int hi) => new(id, 0, (lo + hi) / 2.0, lo, hi);
    static OtherWorker Busy(int r) => new(Estimate(500, r + 10, r + 20), 10);

    static void Check(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Неверная оценка переноса.");
    }

    // Прямые сортировки и вложенная сумма из определения D_H.
    static (double Gain, bool Same) Compare(int[] jobs, int j, int residual, int h)
    {
        (int sum, int[] end) Simulate(int[] duration)
        {
            int[] state = [0, residual];
            int sum = 0;
            foreach (int d in duration)
            {
                sum += state[0];
                state[0] += d;
                Array.Sort(state);
            }
            return (sum, state);
        }
        var (w, x) = Simulate(jobs);
        var (v, y) = Simulate([jobs[j], ..jobs[..j], ..jobs[(j+1)..]]);
        int d = 0;
        for (int step = 1; step <= h; step++)
        {
            int worst = 0;
            for (int i = 0; i < Math.Min(step, 2); i++)
                worst = Math.Max(worst, y[i] - x[i]);
            d += worst;
        }
        return (w - v - d, x.SequenceEqual(y));
    }

    public static void PairBoxes()
    {
        int accepted = 0;
        for (int l = 1; l <= 6; l++)
        for (int u = l; u <= 7; u++)
        for (int q = 1; q <= 6; q++)
        for (int r = 0; r <= 8; r++)
        for (int h = 0; h <= 5; h++)
        {
            var queue = new[] { Estimate(1,l,u), Estimate(2,1,q) }
                .Concat(Enumerable.Range(3,h).Select(x=>Estimate(x,1,1))).ToArray();
            var assessment = BoundedMove.AssessPair(queue, Busy(r));
            bool always = true, equal = true;
            for (int p = l; p <= u; p++)
            for (int b = 1; b <= q; b++)
            for (int t = r; t <= r+2; t++)
            {
                var (value, same) = Compare([p,b], 1, t, h);
                always &= value > 0;
                equal &= value > 0 && same;
            }
            Check(always == assessment.MovesCoupled && equal == assessment.MovesEqual);
            if (always) accepted++;
        }
        Check(accepted > 0);
    }

    public static void Examples()
    {
        Pending[] pair = [Estimate(1,200,800), Estimate(2,20,80)];
        var yes = BoundedMove.Assess(pair, Busy(900), 2);
        Check(!yes.MovesLiteral && yes.MovesEqual && yes.MovesCoupled && yes.EqualLower == 120);
        var finite = BoundedMove.Assess(pair, Busy(550), 2);
        Check(!finite.MovesEqual && finite.MovesCoupled && finite.CoupledLower == 120);
        Check(!BoundedMove.AssessPair(pair, default).MovesCoupled);
        Check(BoundedMove.AssessPair(pair, Busy(800)).MovesEqual);
        Check(!BoundedMove.AssessPair(pair, Busy(80)).MovesCoupled);
        Check(!BoundedMove.AssessPair([..pair, Estimate(3,10,20), Estimate(4,10,20)], Busy(160)).MovesCoupled);
        Check(BoundedMove.AssessPair(pair, Busy(160)).MovesCoupled);
        Check(!BoundedMove.AssessPair([Estimate(1,80,400),pair[1]], Busy(800)).MovesCoupled);
        var expired = BoundedMove.Assess(pair, new(Estimate(3,10,20),20), 2);
        Check(expired.Expired && !expired.MovesLiteral && !expired.MovesEqual && !expired.MovesCoupled);
    }

    public static void PrefixBoxes()
    {
        var rng = new Random(19823);
        int accepted = 0, changed = 0;
        for (int repetition = 0; repetition < 1200; repetition++)
        {
            int n = rng.Next(2,7);
            int k = rng.Next(1,n);
            int h = rng.Next(0,5);
            int r = rng.Next(0,35);
            var q = Enumerable.Range(0,n).Select(i=> i==k ? Estimate(i+1,1,2) :
                Estimate(i+1,rng.Next(3,7),rng.Next(7,11))).ToArray();
            var score = BoundedMove.Assess(q,Busy(r),h);
            Check(score.Position == k);
            Check(!score.MovesEqual || score.MovesCoupled);
            if (score.MovesCoupled) accepted++;
            if (score.MovesCoupled && !score.MovesEqual) changed++;
            for (int mask = 0; mask < 1<<n; mask++)
            for (int t = r; t <= r+1; t++)
            {
                var jobs = q.Select((item,i)=>(int)((mask & 1<<i)==0 ? item.LowerMs : item.UpperMs)).ToArray();
                var (value, same) = Compare(jobs,k,t,h);
                if (score.CoupledLower is double lower) Check(value >= lower);
                if (score.MovesEqual) Check(value > 0 && same);
                if (score.MovesLiteral) Check(value > 0);
            }
        }
        Check(accepted > 10 && changed > 0);
    }

    public static void Groups()
    {
        var afterIdle = new[] { 1, 2, 100, 25, 200 }
            .Select((s,i)=>new Job(new Pending(i+1,i<2?0:800,s,s,s),s,true)).ToArray();
        Trial.Run(afterIdle, Variant.Fifo, 100, 2, new Diagnostics(),
            Simulator.Run(afterIdle, 2, Policy.Fifo, measure: false));
        var jobs = new[] { 200, 201, 60, 10, 5, 400, 180, 5, 3, 60, 20, 1, 150, 5, 4, 1, 15, 3 }
            .Select((s,i)=>new Job(new Pending(i+1,i<2?0:1,s,s,s),s,true)).ToArray();
        foreach (var method in new[] {Variant.Pair, Variant.PairEqual})
        {
            var diag = new Diagnostics();
            Trial.Run(jobs, method, 100, 2, diag);
            Check(diag.Moves > 0 && diag.Moves == diag.Covered && diag.MissedScore == 0);
            Check(diag.Groups.Count == 1 && diag.Groups.Changed == diag.Groups.Wins && diag.Groups.Losses == 0);
        }
    }
}
