namespace PhotoQueue.Core;

public static class Scheduler
{
    /// <summary>
    /// Очередь отсортирована по (ArrivalMs, Id). Объект с известной длительностью
    /// передать сюда нельзя. При равных прогнозах выигрывает более раннее задание.
    /// </summary>
    public static Decision Choose(IReadOnlyList<Pending> queue, long nowMs, Policy policy,
        long? maxWaitMs = null, MarginCurve? margins = null)
    {
        ArgumentNullException.ThrowIfNull(queue);
        if (queue.Count == 0)
            throw new ArgumentException("Для выбора нужна непустая очередь.", nameof(queue));
        if (!Enum.IsDefined(policy))
            throw new ArgumentOutOfRangeException(nameof(policy));
        if (maxWaitMs is < 0)
            throw new ArgumentOutOfRangeException(nameof(maxWaitMs));
        if (UsesCurve(policy)) ArgumentNullException.ThrowIfNull(margins);

        if (policy == Policy.Fifo) return new(0, 0, Reason.Fifo);
        if (maxWaitMs is long threshold && nowMs - queue[0].ArrivalMs >= threshold)
            return new(0, 0, Reason.Aging);

        if (policy is Policy.Prefix or Policy.Adaptive or Policy.MinGain)
            return BestAdmissible(queue, margins, policy, queue.Count);

        int candidate = Shortest(queue, queue.Count, out double shortest);

        if (candidate == 0) return new(0, 0, Reason.Head);
        if (policy == Policy.Spjf) return new(candidate, candidate, Reason.Shortest);

        if (policy == Policy.Gain)
        {
            double total = 0;
            for (int i = 0; i < candidate; i++) total += queue[i].PredictionMs;
            return shortest * margins!.Ratio(candidate) < total / candidate
                ? new(candidate, candidate, Reason.GroupGain)
                : new(0, candidate, Reason.Overlap);
        }

        bool original = policy == Policy.Interval;
        double limit = original ? queue[candidate].UpperMs
            : shortest * margins!.Ratio(candidate);
        for (int i = 0; i < candidate; i++)
        {
            double prior = original ? queue[i].LowerMs : queue[i].PredictionMs;
            if (!(limit < prior)) return new(0, candidate, Reason.Overlap);
        }
        return new(candidate, candidate, Reason.Separated);
    }

    internal static Decision ByRank(IReadOnlyList<Pending> queue, long nowMs,
        Func<Pending, long, double> rank, long? threshold)
    {
        if (threshold is long t && nowMs - queue[0].ArrivalMs >= t) return new(0, 0, Reason.Aging);
        int best = 0;
        double minimum = double.PositiveInfinity;
        for (int i = 0; i < queue.Count; i++)
        {
            double score = rank(queue[i], nowMs);
            if (!double.IsFinite(score)) throw new ArgumentException("Некорректный приоритет.", nameof(rank));
            if (score >= minimum) continue;
            best = i;
            minimum = score;
        }
        return new(best, best, best == 0 ? Reason.Head : Reason.Rank);
    }

    private static int Shortest(IReadOnlyList<Pending> queue, int count, out double shortest)
    {
        int candidate = 0;
        shortest = queue[0].PredictionMs;
        for (int i = 1; i < count; i++)
        {
            double prediction = queue[i].PredictionMs;
            if (prediction >= shortest) continue;
            candidate = i;
            shortest = prediction;
        }
        return candidate;
    }

    // Участники закрытой группы занимают начало очереди. Её границу нельзя
    // пересчитывать после каждого назначения, иначе в неё попадут новые работы.
    internal static Decision ProtectedChoice(IReadOnlyList<Pending> queue, long nowMs, long threshold,
        ProtectionOrder order, int workers, ref int remaining, long arrivalWindowMs = 0,
        long? baseThreshold = null)
    {
        if (remaining == 0)
        {
            long cutoff = order is ProtectionOrder.Cohort or ProtectionOrder.CohortPrefix
                ? nowMs - threshold : queue[0].ArrivalMs;
            // Сравниваем только уже защищённые работы при открытии. Новых не ждём.
            // Ограничиваем слагаемое до сложения, чтобы избежать переполнения.
            if (arrivalWindowMs > 0) cutoff += Math.Min(arrivalWindowMs, nowMs - threshold - cutoff);
            while (remaining < queue.Count && queue[remaining].ArrivalMs <= cutoff) remaining++;
        }
        if (order == ProtectionOrder.CohortPrefix)
            return BestAdmissible(queue, null, Policy.Prefix, remaining) with { Reason = Reason.Aging };
        // Сравниваем с общим числом исполнителей. Выбор LPT для последних
        // назначений имеет приоритет над возвратом к FIFO при ожидании 2T.
        if (order is (ProtectionOrder.LastLPT or ProtectionOrder.CutoffLPT) && remaining <= workers)
        {
            int longest = 0;
            for (int i = 1; i < remaining; i++)
                if (queue[i].PredictionMs > queue[longest].PredictionMs) longest = i;
            return new(longest, longest, Reason.Aging);
        }
        // Момент открытия может меняться. Граница FIFO внутри группы всегда равна 2T.
        long t = baseThreshold ?? threshold;
        if (order is (ProtectionOrder.Cutoff or ProtectionOrder.CutoffLPT)
            && nowMs - queue[0].ArrivalMs - t >= t)
            return new(0, 0, Reason.Aging);
        int candidate = Shortest(queue, remaining, out _);
        return new(candidate, candidate, Reason.Aging);
    }

    public static bool UsesCurve(Policy policy) =>
        policy is Policy.IntervalK or Policy.Adaptive or Policy.Gain or Policy.MinGain;

    // Для MinGain величина k × (минимальный прогноз впереди − прогноз кандидата)
    // должна покрыть запас на одну пару. Это критерий по прогнозам, без гарантии
    // фактической экономии. При k = 1 он совпадает с Adaptive.
    public static double RequiredRatio(Policy policy, MarginCurve curve, int k)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(k);
        return policy == Policy.MinGain ? 1 + (curve.Ratio(1) - 1) / k : curve.Ratio(k);
    }

    // Если j не короче по прогнозу всех своих предшественников, строгая проверка
    // заведомо не пройдёт. Достаточно одного прохода и минимума на префиксе.
    private static Decision BestAdmissible(IReadOnlyList<Pending> queue,
        MarginCurve? margins, Policy policy, int count)
    {
        bool original = policy == Policy.Prefix;
        int shortest = 0, best = 0;
        var first = queue[0];
        double shortestMs = first.PredictionMs;
        double minimum = original ? first.LowerMs : shortestMs;
        for (int i = 1; i < count; i++)
        {
            var job = queue[i];
            double prediction = job.PredictionMs;
            if (prediction < shortestMs)
            {
                shortest = i;
                shortestMs = prediction;
                double limit = original ? job.UpperMs : prediction * RequiredRatio(policy, margins!, i);
                if (limit < minimum) best = i;
            }
            double lower = original ? job.LowerMs : prediction;
            if (lower < minimum) minimum = lower;
        }

        if (shortest == 0) return new(0, 0, Reason.Head);
        if (best == 0) return new(0, shortest, Reason.Overlap);
        return new(best, shortest, best == shortest ? Reason.Separated : Reason.Alternative);
    }
}
