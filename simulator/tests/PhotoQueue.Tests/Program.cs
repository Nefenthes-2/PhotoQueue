using System.Text;
using PhotoQueue.Core;
using PhotoQueue.Sim;

Console.OutputEncoding = Encoding.UTF8;
var tests = new (string Name, Action Run)[]
{
    ("Семь заданий дают 21 и 22 секунды суммарной задержки", Counterexample),
    ("HRRN и Boost учитывают только доступные до старта сведения", RivalTests.Rank),
    ("Выбор перед 2T учитывает равенство, свободные процессы и истёкшие оценки", GuardTests.Edges),
    ("Дополнительный допустимый обгон может повысить сумму задержек даже при точных данных", GuardTests.ExtraChoice),
    ("Одинаковые прогнозы при разных действительных остатках дают одинаковый выбор", GuardTests.NoOracle),
    ("При отказе от обгона состав защищённой группы остаётся закрытым", GuardTests.Group),
    ("Доля интервала и порог корректны в том числе при точном прогнозе", IntervalRankTests.Shape),
    ("Единый радиус сохраняет порядок и допускает преобразование прогноза", IntervalRankTests.Equivalent),
    ("Две пары отличают ранг от любого постоянного порога при обоих знаках эффекта", IntervalRankTests.FixedThreshold),
    ("Третья пара отличает Range от настроенного Boost на 14 заданиях", IntervalRankTests.ThirdPair),
    ("Ранг проверен на 361001 и совпадает с порогом при нулевой ошибке", IntervalRankTests.Controls),
    ("Приоритеты воспроизводят контроль и два фильтра на одних входах", IntervalRankTests.Live),
    ("Живой расчёт воспроизводит поток 281001 и ошибку на шаге 6451", PriorityLabTests.Reproduce),
    ("Живой расчёт допускает пустой класс крупных и поддерживает отмену", PriorityLabTests.Validate),
    ("Пик средних совпадает с прямым перебором и забывает старые ожидания", RivalTests.History),
    ("Предел 2T исключает обгоны старейшего после 2T при 1, 2 и 4 исполнителях", CeilingTests.Cap),
    ("Порог меняется только после старта. 2T относится к защите", RivalTests.Timing),
    ("Память не разрушает закрытую группу и обновляется между одновременными стартами", RivalTests.Frozen),
    ("Окно приёма учитывает обе границы, T и 2T", ArrivalTests.Boundary),
    ("Закрытая группа близких поступлений не пополняется и не задерживает запуск", ArrivalTests.Frozen),
    ("Сдвиги поступлений сохраняют задания и их прогнозы", ArrivalTests.Shift),
    ("Крайние шаги приёма воспроизводят расписания без окна", ArrivalTests.Equivalence),
    ("Основной и отдельный генераторы сохраняют все задания при сдвиге поступлений", ArrivalTests.SharedGenerator),
    ("В лаборатории шаг и варианты Cutoff50 воспроизводятся по JSON", LabTests.Arrivals),
    ("Парное условие совпадает с перебором целочисленных интервалов", BoundTests.PairBoxes),
    ("Перенос при общей реализации, равенства и истёкшая оценка остатка", BoundTests.Examples),
    ("Достаточная оценка для переноса через k работ не превышает фактическую", BoundTests.PrefixBoxes),
    ("Повторные обмены при точных данных строго уменьшают задержку группы", BoundTests.Groups),
    ("При равном прогнозе сохраняется порядок поступления", StableOrder),
    ("Касание границ блокирует обгон", Touching),
    ("Частичного обгона и поиска второго кандидата нет", NoPartialMove),
    ("Разделённые интервалы разрешают обойти всю группу", StrictSeparation),
    ("Порог действует с момента равенства, до выбора кандидата", Aging),
    ("Поступление и два освобождения в один момент", Simultaneous),
    ("Пустая очередь и периоды простоя", Idle),
    ("Инверсии и равенства считаются отдельно", Mistakes),
    ("Отказ сохраняет k, но не считается обгоном", Rejection),
    ("Процентили крупных заданий и отсутствие крупных", Quantiles),
    ("Повторяемость и независимость потока от калибровки", Reproducible),
    ("Смена погрешности и режима поступления сохраняет длительности", MatchedInputs),
    ("Соседние диапазоны сохраняют среднее смеси и классы", AdjacentInputs),
    ("Случайные поступления воспроизводятся и не меняют оценки", IrregularInputs),
    ("При точных прогнозах Interval и SPJF совпадают", ExactPredictions),
    ("Все задания выполнены по одному разу, исполнители не пересекаются", Invariants),
    ("Ошибочные данные отклоняются", InvalidData),
    ("Нельзя назвать одновременный запуск более ранним", SimultaneousCrossings),
    ("При отказе глобальному минимуму возможен другой кандидат", SecondChoice),
    ("Калибровка совпадает с полным перебором малой выборки", ExactCalibration),
    ("Больше предшественников требует не меньшего разрыва", CalibrationSteps),
    ("Быстрый выбор совпадает с перебором всех пар", CompareWithBruteForce),
    ("Две реализации Prefix в замере дают одинаковые решения", BenchmarkPrefix),
    ("Исходная защита отдаёт приоритет голове после порога", ProtectedMethods),
    ("Защищённая группа не пополняется во время работы", ClosedGroup),
    ("Кандидат внутри группы должен пройти строгую проверку", GroupAlternative),
    ("Моменты освобождения не смешивают группы и одновременные старты", ConcurrentGroup),
    ("При точных прогнозах CohortPrefix совпадает с Cohort", ExactGroups),
    ("При различных временах правила равных поступлений совпадают с обычной защитой", DistinctArrivals),
    ("Порядок Cutoff меняется на границе 2T даже внутри группы", CutoffBoundary),
    ("При наступлении 2T выбор LPT имеет приоритет для последних исполнителей", LastWorkers),
    ("Равные максимумы и одновременные старты LPT", LargestTies),
    ("Порог 2T не переполняет часы модели", LongCutoff),
    ("Для защищённых групп нужны порог и исходный выбор SPJF", InvalidGroup),
    ("Gain может принять риск отдельной инверсии", GainTradeoff),
    ("Контрольная точка с паузой учитывает затраты ровно один раз", Checkpoint),
    ("Если приостановки нет, за возобновление не платим", NoResumeCost),
    ("Все варианты сохраняют объём работы на нескольких исполнителях", StageInvariants),
    ("Защита учитывает время, проведённое в паузах", PausedProtection),
    ("Данные подбора и проверки разделены", SeedSeparation),
    ("Доля разрешённых попыток объединяет счётчики до деления", AcceptanceControl),
    ("При отсутствии попыток доля не определена", EmptyControl),
    ("Одинаковые состояния FIFO различают отказ, альтернативу и инверсию", ProbeChoices),
    ("Строгое разделение при совпадении прогнозов и границ", StrictAdaptive),
    ("Отдельные классы нагрузки без крупных и без малых", ShareLimits),
    ("Одно задание и один исполнитель корректны во всех моделях", OneJob),
    ("MinGain меняет только порог при k больше единицы", MinGain),
    ("Остаток рассчитан только по более длинным наблюдениям", Residual),
    ("Residual учитывает затраты и не видит будущих поступлений", ResidualCost),
    ("Дискретный индекс совпадает с перебором горизонтов по наблюдениям", DirectIndex),
    ("Короткий горизонт может уменьшить ранг при смеси длительностей", EarlyExit),
    ("При точных прогнозах Posterior и Index совпадают на каждом шаге", ExactIndex),
    ("Условный профиль учитывает прогресс и пустой хвост выборки", ConditionalTails),
    ("Повторные кванты сохраняют всю работу и не используют будущие задания", ConditionalHistory),
    ("Число прогонов и параметры условной модели согласованы", ConditionalPlan),
    ("При равенстве границе Window завершает работу до конца", WindowBoundary),
    ("Window учитывает только других ожидающих и сохраняет приоритет T", WindowPriority),
    ("Window сохраняет работу, а решения принимаются до раскрытия факта", WindowHistory),
    ("Лаборатория воспроизводит расчёт ядра и суммирует обгоны всех потоков", LabTests.Risk),
    ("Сохранение сценария сохраняет разбиение выборок и параметры защиты", LabTests.Export),
    ("Ручная очередь и границы лаборатории", LabTests.Inputs),
    ("Контрольный пример доступен из лаборатории без изменения длительностей", LabTests.Demo),
    ("Лаборатория останавливает расчёт по отмене", LabTests.Cancel),
    ("Границы прогноза должны содержать точечную оценку", ForecastBounds)
};

int failures = 0;
foreach (var (name, run) in tests)
{
    try
    {
        run();
        Console.WriteLine($"  +  {name}");
    }
    catch (Exception e)
    {
        failures++;
        Console.Error.WriteLine($"  !  {name}\n{e}");
    }
}
Console.WriteLine($"Пройдено {tests.Length - failures} из {tests.Length}.");
return failures == 0 ? 0 : 1;

static void Check(bool ok)
{
    if (!ok) throw new InvalidOperationException("Условие проверки не выполнено.");
}

static void MustReject(Action action)
{
    try { action(); }
    catch (ArgumentException) { return; }
    throw new InvalidOperationException("Некорректный ввод принят.");
}

static Job J(int id, long duration, long arrival = 0, double? forecast = null, bool large = false)
{
    double p = forecast ?? duration;
    return new(new Pending(id, arrival, p, p, p), duration, large);
}

static void Counterexample()
{
    var jobs = Workload.Counterexample();
    var fifo = Simulator.Run(jobs, 2, Policy.Fifo);
    var interval = Simulator.Run(jobs, 2, Policy.Interval);
    Check(fifo.Sum(x => x.LatencyMs) == 21_000);
    Check(interval.Sum(x => x.LatencyMs) == 22_000);
    Check(interval.All(x => !x.Wrong));
    Check(interval.OrderBy(x => x.Job.Request.Id).Select(x => x.FinishMs)
        .SequenceEqual(new long[] { 11_000, 2_000, 1_000, 11_000, 12_000, 12_000, 13_000 }));
}

static void StableOrder()
{
    Job[] jobs = [J(3, 10), J(1, 15), J(2, 10)];
    foreach (var policy in new[] { Policy.Spjf, Policy.Interval })
    {
        var log = Simulator.Run(jobs, 1, policy);
        Check(log.Select(x => x.Job.Request.Id).SequenceEqual(new[] { 2, 3, 1 }));
    }
    Check(Simulator.Run(jobs, 1, Policy.Fifo)[0].Job.Request.Id == 1);
}

static void Touching()
{
    Pending[] q = [new(1, 0, 7, 5, 9), new(2, 0, 4, 3, 5)];
    Check(Scheduler.Choose(q, 0, Policy.Interval) == new Decision(0, 1, Reason.Overlap));
}

static void NoPartialMove()
{
    // B может обогнать A, но C с наименьшим прогнозом пересекается с B.
    Pending[] q = [new(1, 0, 12, 10, 14), new(2, 0, 6, 3, 8), new(3, 0, 4, 2, 5)];
    Check(Scheduler.Choose(q, 0, Policy.Interval) == new Decision(0, 2, Reason.Overlap));
    Check(Scheduler.Choose(q, 0, Policy.Spjf) == new Decision(2, 2, Reason.Shortest));
}

static void StrictSeparation()
{
    Pending[] q = [new(1, 0, 12, 10, 14), new(2, 0, 6, 5, 8), new(3, 0, 3, 2, 4)];
    Check(Scheduler.Choose(q, 0, Policy.Interval) == new Decision(2, 2, Reason.Separated));
}

static void Aging()
{
    Pending[] q = [J(1, 9, 10).Request, J(2, 1, 12).Request];
    foreach (var policy in new[] { Policy.Spjf, Policy.Interval })
    {
        Check(Scheduler.Choose(q, 14, policy, 5).Index == 1);
        Check(Scheduler.Choose(q, 15, policy, 5) == new Decision(0, 0, Reason.Aging));
        Check(Scheduler.Choose(q, 16, policy, 5).Index == 0);
    }
}

static void Simultaneous()
{
    Job[] jobs = [J(1, 5), J(2, 5), J(3, 20, 2), J(4, 2, 5), J(5, 1, 5)];
    var log = Simulator.Run(jobs, 2, Policy.Interval);
    Check(log[2].StartMs == 5 && log[2].Worker == 1 && log[2].Job.Request.Id == 5);
    Check(log[3].StartMs == 5 && log[3].Worker == 2 && log[3].Job.Request.Id == 4);
    Check(log[4].StartMs == 6 && log[4].Job.Request.Id == 3);
}

static void Idle()
{
    Check(Simulator.Run([], 3, Policy.Fifo).Count == 0);
    var log = Simulator.Run([J(2, 9, 100), J(1, 5, 15)], 3, Policy.Interval);
    Check(log.All(x => x.WaitMs == 0 && x.Worker == 1));
    Check(Statistics.From(log).MakespanMs == 94);
}

static void Mistakes()
{
    Job[] jobs = [J(1, 4, forecast: 12), J(2, 6, forecast: 10), J(3, 6, forecast: 1)];
    var log = Simulator.Run(jobs, 1, Policy.Interval);
    Check(log[0].K == 2 && log[0].Inversions == 1 && log[0].Ties == 1);
    Check(log[0].Wrong && !log[0].Tied);
    var tie = Simulator.Run([J(1, 5), J(2, 5, forecast: 3)], 1, Policy.Spjf);
    Check(OvertakeStats.From(tie) == new OvertakeStats(1, 1, 0, 1));
}

static void Rejection()
{
    Job[] jobs = [new(new Pending(1, 0, 8, 2, 9), 3, false), J(2, 7)];
    var log = Simulator.Run(jobs, 1, Policy.Interval);
    Check(log[0].CandidateId == 2 && log[0].K == 1 && log[0].Reason == Reason.Overlap);
    Check(OvertakeStats.From(log) == new OvertakeStats(1, 0, 0, 0));
}

static void Quantiles()
{
    var onlySmall = Statistics.From(Simulator.Run([J(1, 5)], 1, Policy.Fifo));
    Check(onlySmall.P95LargeWaitMs is null && onlySmall.P99LargeWaitMs is null);
    var jobs = Enumerable.Range(1, 100).Select(i => J(i, 1, large: true)).ToArray();
    var stats = Statistics.From(Simulator.Run(jobs, 1, Policy.Fifo));
    Check(stats.P95LargeWaitMs == 94 && stats.P99LargeWaitMs == 98);
    Check(stats.MeanLatencyMs == 50.5 && stats.MeanWaitMs == 49.5);
}

static void Reproducible()
{
    var x = Workload.Generate(7, 250, 2, 1, 0.85, 0.3, 0.9, 1000);
    var y = Workload.Generate(7, 250, 2, 1, 0.85, 0.3, 0.9, 1000);
    Check(x.Jobs.SequenceEqual(y.Jobs) && x.LogRadius == y.LogRadius);
    var z = Workload.Generate(7, 250, 2, 1, 0.85, 0.3, 0.75, 200);
    Check(x.Jobs.Zip(z.Jobs).All(p => p.First.ServiceMs == p.Second.ServiceMs
        && p.First.Request.PredictionMs == p.Second.Request.PredictionMs));
}

static void MatchedInputs()
{
    var x = Workload.Generate(9, 200, 2, 1, 0.85, 0, 0.9, 1000);
    var y = Workload.Generate(9, 200, 4, 10, 0.85, 0.5, 0.9, 1000);
    Check(x.LogRadius == 0 && y.LogRadius > 0);
    Check(x.Jobs.Zip(y.Jobs).All(p => p.First.ServiceMs == p.Second.ServiceMs));
    Check(y.Jobs[9].Request.ArrivalMs == 0 && y.Jobs[10].Request.ArrivalMs == 1118);
}

static void BenchmarkPrefix()
{
    var jobs = Workload.Generate(1545, 800, 1, 800, 0.9, 0.45, 0.9, 200).Jobs;
    foreach (var portion in jobs.Chunk(20))
    {
        var q = portion.Select(x => x.Request).ToList();
        Check(ChoiceBenchmark.DirectPrefix(q) == Scheduler.Choose(q, 0, Policy.Prefix));
    }
    var ordered = Enumerable.Range(1, 256).Select(i => J(i, 257 - i).Request).ToList();
    Check(ChoiceBenchmark.DirectPrefix(ordered) == new Decision(255, 255, Reason.Separated));
    Check(ChoiceBenchmark.DirectPrefix([J(1, 2).Request, J(2, 2).Request]) == new Decision(0, 0, Reason.Head));
    MustReject(() => ChoiceBenchmark.DirectPrefix([]));
}

static void AdjacentInputs()
{
    Check(Workload.MeanServiceMs(0.2) == 380 && Workload.MeanServiceMs(0.2, true) == 380);
    var original = Workload.Generate(2146, 1000, 4, 10, 0.85, 0.45, 0.9, 200);
    var modified = Workload.Generate(2146, 1000, 4, 10, 0.85, 0.45, 0.9, 200, adjacentSizes: true);
    Check(modified.Jobs.Any(j => !j.IsLarge && j.ServiceMs > 220));
    Check(modified.Jobs.Any(j => j.IsLarge && j.ServiceMs < 800));
    foreach (var (a,b) in original.Jobs.Zip(modified.Jobs))
    {
        Check(a.IsLarge == b.IsLarge && a.Request.ArrivalMs == b.Request.ArrivalMs);
        Check(Math.Abs(a.Request.PredictionMs / a.ServiceMs - b.Request.PredictionMs / b.ServiceMs) < 1e-10);
        Check(b.IsLarge ? b.ServiceMs is >= 401 and <= 1479 : b.ServiceMs is >= 80 and <= 400);
    }
    Check(Workload.CreateProfile(111, 100, 1, true).Histogram().All(x => x.Item1 is >= 401 and <= 1479));
    Check(Workload.CreateProfile(111, 100, 0, true).Histogram().All(x => x.Item1 is >= 80 and <= 400));
}

static void IrregularInputs()
{
    var original = Workload.Generate(4124, 1000, 2, 10, 0.97, 0.45, 0.9, 100);
    var a = Workload.Generate(4124, 1000, 2, 10, 0.97, 0.45, 0.9, 100, irregularArrivals: true);
    var b = Workload.Generate(4124, 1000, 2, 10, 0.97, 0.9, 0.9, 250,
        irregularArrivals: true, adjacentSizes: true);
    Check(a.Jobs[0].Request.ArrivalMs == 0);
    var differences = new HashSet<long>();
    for (int i = 0; i < a.Jobs.Length; i++)
    {
        var j = a.Jobs[i];
        long time = j.Request.ArrivalMs;
        Check(b.Jobs[i].Request.ArrivalMs == time);
        Check(j.ServiceMs == original.Jobs[i].ServiceMs && j.Request.PredictionMs == original.Jobs[i].Request.PredictionMs);
        if (i > 0 && i % 10 == 0) differences.Add(time - a.Jobs[i-1].Request.ArrivalMs);
        else Check(time == a.Jobs[i/10*10].Request.ArrivalMs);
    }
    Check(differences.Count > 10 && differences.Min() >= 0);
}

static void AcceptanceControl()
{
    var curve = MarginCurve.Constant(0);
    Workload[] training = [
        new([J(1, 200), J(2, 100)], 0, curve),
        new([J(1, 500), J(2, 100), J(3, 200), J(4, 300)], 0, curve)
    ];
    var byJobs = StudyPlan.FitControl(training, 1, 150, default);
    var byAttempts = StudyPlan.FitControl(training, 1, 150, default, byAcceptance: true);
    Check(byJobs[0].TargetRate == 4d / 6 && byJobs[1].TargetRate == 3d / 6);
    Check(byAttempts.All(x => x.TargetRate == 1 && x.MatchedRate == 1 && x.LogGap == 0));
    var real = Enumerable.Range(800, 4)
        .Select(seed => Workload.Generate(seed, 100, 2, 10, 0.9, 0.45, 0.9, 100, compareMethods: true))
        .ToArray();
    var match = StudyPlan.FitControl(real, 2, 3000, default, Policy.MinGain, true)[1];
    var log = real.SelectMany(x => Simulator.Run(x.Jobs, 2, Policy.MinGain, 3000, x.Curve)).ToArray();
    Check(match.TargetRate == (double)log.Count(x => x.Overtaken) / log.Count(x => x.K > 0));
    var control = real.SelectMany(x => Simulator.Run(x.Jobs, 2, Policy.Adaptive, 3000,
        MarginCurve.Constant(match.LogGap))).ToArray();
    Check(match.MatchedRate == (double)control.Count(x => x.Overtaken) / control.Count(x => x.K > 0));
}

static void EmptyControl()
{
    var sample = new Workload([J(1, 20)], 0, MarginCurve.Constant(0.5));
    Check(StudyPlan.FitControl([sample], 1, 10, default, byAcceptance: true)
        .All(x => x == new Match(0, null, null, 0)));
    var cfg = new ExperimentConfig(10, 1, 100, [1], [1], [1], [0], 0.9, 100, 10, false,
        CompareMethods: true, MatchByAcceptance: true);
    MustReject(cfg.Validate);
}

static void ProbeChoices()
{
    Job[] jobs = [J(1, 20, forecast: 200), J(2, 20, forecast: 100),
        new(new(3, 0, 90, 50, 110), 30, false)];
    var fifo = Simulator.Run(jobs, 2, Policy.Fifo);
    var common = new CommonQueue();
    var methods = StudyPlan.Methods(0, MarginCurve.Constant(0)).ToArray();
    common.Observe(fifo, methods);
    Check(common.Counts[("SPJF", 2, 2)] == new CommonQueue.CountsByChoice(1, 1, 0, 2, 0));
    Check(common.Counts[("Interval", 2, 0)] == new CommonQueue.CountsByChoice(1, 0, 0, 0, 0));
    Check(common.Counts[("Prefix", 2, 1)] == new CommonQueue.CountsByChoice(1, 0, 1, 0, 1));
    Check(common.Counts[("SPJF", 1, 1)].Decisions == 1);
    Check(common.Counts.Keys.All(x => !x.Policy.EndsWith("+T", StringComparison.Ordinal)));
    MustReject(() => common.Observe(Simulator.Run(jobs, 2, Policy.Spjf), methods));
}

static void ExactPredictions()
{
    var jobs = Workload.Generate(2027, 800, 4, 10, 0.95, 0, 0.9, 1000).Jobs;
    foreach (long? t in new long?[] { null, 3000 })
    {
        var a = Simulator.Run(jobs, 4, Policy.Spjf, t);
        var b = Simulator.Run(jobs, 4, Policy.Interval, t);
        Check(b.All(x => !x.Wrong && !x.Tied));
        Check(a.Zip(b).All(p => p.First.Job == p.Second.Job && p.First.StartMs == p.Second.StartMs));
    }
}

static void Invariants()
{
    foreach (int workers in new[] { 1, 2, 4 })
    foreach (Policy policy in Enum.GetValues<Policy>())
    {
        var input = Workload.Generate(81, 300, workers, 7, 1.2, 0.45, 0.9, 500, compareMethods: true);
        var jobs = input.Jobs;
        var log = Simulator.Run(jobs, workers, policy, 3000, input.Curve);
        Check(log.Count == jobs.Length && log.Select(x => x.Job.Request.Id).Distinct().Count() == jobs.Length);
        Check(log.All(x => x.WaitMs >= 0 && x.LatencyMs == x.WaitMs + x.Job.ServiceMs));
        foreach (var worker in log.GroupBy(x => x.Worker))
            Check(worker.Zip(worker.Skip(1)).All(p => p.First.FinishMs <= p.Second.StartMs));
    }
}

static void InvalidData()
{
    MustReject(() => Simulator.Run([J(1, 3), J(1, 1)], 2, Policy.Spjf));
    MustReject(() => Simulator.Run([J(1, 0)], 2, Policy.Interval));
    MustReject(() => Simulator.Run([J(1, 3, forecast: double.NaN)], 1, Policy.Interval));
    MustReject(() => Simulator.Run([], 0, Policy.Fifo));
    MustReject(() => Scheduler.Choose([], 0, Policy.Fifo));
    MustReject(() => new ExperimentConfig(10, 1, 1, [1], [1], [0.85], [0.0, 0.0], 0.9, 30, 0, false).Validate());
}

static void SimultaneousCrossings()
{
    Job[] jobs = [J(2, 5), J(1, 4), J(3, 10, forecast: 1)];
    var log = Simulator.Run(jobs, 2, Policy.Spjf);
    Check(log[0].Assigned == new Crossings(2, 2, 0));
    Check(log[0].EarlierStart == new Crossings(1, 1, 0));
    var together = Simulator.Run(jobs, 3, Policy.Spjf);
    Check(together.All(x => x.EarlierStart.Count == 0));
    Check(OvertakeStats.From(together, byStart: true) == new OvertakeStats(1, 0, 0, 0));
}

static void SecondChoice()
{
    Pending[] q = [new(1, 0, 1000, 800, 1200), new(2, 0, 150, 120, 180), new(3, 0, 130, 100, 200)];
    var curve = MarginCurve.Constant(Math.Log(1.5));
    Check(Scheduler.Choose(q, 0, Policy.Interval).Index == 0);
    Check(Scheduler.Choose(q, 0, Policy.IntervalK, margins: curve).Index == 0);
    foreach (var p in new[] { Policy.Prefix, Policy.Adaptive })
    {
        var log = Simulator.Run(q.Select(x => new Job(x, (long)x.PredictionMs, false)).ToArray(), 1, p, margins: curve);
        Check(log[0].Reason == Reason.Alternative && log[0].K == 2 && log[0].CandidateId == 3);
        Check(log[0].Job.Request.Id == 2 && log[0].Assigned.Count == 1 && log[0].Overtaken);
    }
}

static void ExactCalibration()
{
    double[] errors = [-2, 0, 1, 1];
    foreach (var coverage in new[] { 0.1, 0.5, 0.75, 0.9, 1.0 })
    {
        var curve = MarginCurve.Calibrate(errors, coverage, 4);
        foreach (var k in new[] { 1, 2, 4 })
        {
            double[] maxima = [double.NegativeInfinity];
            for (int i = 0; i < k; i++)
                maxima = (from a in maxima from b in errors select Math.Max(a, b)).ToArray();
            var diffs = (from a in maxima from b in errors select a - b).Order().ToArray();
            Check(curve.LogGap(k) == Math.Max(0, diffs[(int)Math.Ceiling(coverage * diffs.Length) - 1]));
        }
    }
}

static void CalibrationSteps()
{
    var curve = Workload.Calibrate(178, 0.6, 0.9, 1500, 1000, true).Curve!;
    Check(curve.LogGap(1) > 0 && curve.LogGap(1) < curve.LogGap(2));
    Check(curve.LogGap(3) == curve.LogGap(4) && curve.LogGap(5) == curve.LogGap(8));
    Check(Enumerable.Range(1, 999).All(k => curve.LogGap(k) <= curve.LogGap(k + 1)));
    Check(Workload.Calibrate(178, 0, 0.9, 1000, 500, true).Curve!.Ratio(400) == 1);
}

static void CompareWithBruteForce()
{
    var random = new Random(733);
    var curve = MarginCurve.Calibrate([-0.8, -0.5, 0, 0.3, 0.4], 0.8, 64);
    for (int trial = 0; trial < 500; trial++)
    {
        var q = Enumerable.Range(1, random.Next(1, 65)).Select(i =>
        {
            int p = random.Next(1, 1000);
            return new Pending(i, 0, p, p * random.NextDouble(), p * (1 + random.NextDouble()));
        }).ToArray();
        foreach (var policy in new[] { Policy.Prefix, Policy.Adaptive })
        {
            int best = 0;
            for (int i = 1; i < q.Length; i++)
            {
                if (q[i].PredictionMs >= q[best].PredictionMs) continue;
                bool allowed = q.Take(i).All(r => policy == Policy.Prefix
                    ? q[i].UpperMs < r.LowerMs
                    : q[i].PredictionMs * curve.Ratio(i) < r.PredictionMs);
                if (allowed) best = i;
            }
            Check(Scheduler.Choose(q, 0, policy, margins: curve).Index == best);
        }
    }
}

static void ProtectedMethods()
{
    var input = Workload.Generate(347, 100, 2, 10, 0.85, 0.45, 0.90, 200, compareMethods: true);
    var fifo = Simulator.Run(input.Jobs, 2, Policy.Fifo);
    foreach (var m in StudyPlan.Methods(0, input.Curve).Where(m => m.Threshold == 0))
        Check(m.Run(input.Jobs, 2).Zip(fifo).All(p => p.First.Job == p.Second.Job && p.First.StartMs == p.Second.StartMs));
}

static void ClosedGroup()
{
    // В 100 мс только №2 и №3 защищены. В 130 мс №4 уже достиг T,
    // но №2 остаётся в закрытой группе и получает исполнителя раньше.
    Job[] jobs = [J(1, 100), J(2, 400, 1), J(3, 30, 50), J(4, 1, 65), J(5, 5, 80)];
    var g = Simulator.Run(jobs, 1, Policy.Spjf, 50, order: ProtectionOrder.Cohort);
    Check(g.Select(x => x.Job.Request.Id).SequenceEqual([1, 3, 2, 4, 5]));
    Check(g.Select(x => x.ProtectedRemaining).SequenceEqual([0, 2, 1, 2, 1]));
    Check(g[1].K == 1 && g[1].CandidateId == 3 && g[1].Assigned.Count == 1);
    Check(g[2].StartMs == 130 && g[2].CandidateId == 2);
    Check(Statistics.From(g).AgingDispatches == 4);
    var tie = Simulator.Run(jobs, 1, Policy.Spjf, 50, order: ProtectionOrder.SameTime);
    Check(tie[1].Job.Request.Id == 2 && tie[1].ProtectedRemaining == 1);
}

static void GroupAlternative()
{
    Job[] jobs = [J(1, 500), new Job(new Pending(2, 0, 90, 60, 110), 90, false),
        new Job(new Pending(3, 0, 50, 40, 60), 50, false)];
    var g = Simulator.Run(jobs, 1, Policy.Spjf, 0, order: ProtectionOrder.CohortPrefix);
    Check(g[0].ProtectedRemaining == 3 && g[0].CandidateId == 3 && g[0].K == 2);
    Check(g[0].Job.Request.Id == 2 && g[0].Alternative && g[0].Reason == Reason.Aging);
    Check(g[1].Job.Request.Id == 3 && g[1].ProtectedRemaining == 2);
    Check(Statistics.From(g).Passes == new OvertakeStats(2, 2, 0, 0));
    var touch = Simulator.Run(jobs[1..], 1, Policy.Spjf, 0, order: ProtectionOrder.CohortPrefix);
    Check(touch[0].Job.Request.Id == 2 && !touch[0].Overtaken && touch[0].K == 1);
}

static void ConcurrentGroup()
{
    Job[] jobs = [J(1, 50), J(2, 50), J(3, 110, 1), J(4, 80, 2), J(5, 20, 2), J(6, 5, 2)];
    var g = Simulator.Run(jobs, 2, Policy.Spjf, 0, order: ProtectionOrder.SameTime);
    Check(g.Select(x => x.Job.Request.Id).SequenceEqual([1, 2, 3, 6, 5, 4]));
    Check(g[2].StartMs == g[3].StartMs && g[2].ProtectedRemaining == 1 && g[3].ProtectedRemaining == 3);
    var h = Simulator.Run(jobs[2..], 3, Policy.Spjf, 0, order: ProtectionOrder.SameTime);
    Check(h[1].Assigned.Count == 2 && h[1].EarlierStart.Count == 1);
}

static void ExactGroups()
{
    foreach (int seed in Enumerable.Range(910, 12))
    {
        var jobs = Workload.Generate(seed, 300, 3, 10, 0.97, 0, 0.90, 200, irregularArrivals: true).Jobs;
        var point = Simulator.Run(jobs, 3, Policy.Spjf, 300, measure: false, order: ProtectionOrder.Cohort);
        var strict = Simulator.Run(jobs, 3, Policy.Spjf, 300, measure: false, order: ProtectionOrder.CohortPrefix);
        Check(point.SequenceEqual(strict));
    }
}

static void DistinctArrivals()
{
    foreach (int seed in Enumerable.Range(930, 12))
    {
        var jobs = Workload.Generate(seed, 300, 3, 1, 0.97, 0.9, 0.90, 200).Jobs;
        var a = Simulator.Run(jobs, 3, Policy.Spjf, 200, measure: false);
        foreach (var order in new[] { ProtectionOrder.SameTime, ProtectionOrder.Cutoff,
            ProtectionOrder.LastLPT, ProtectionOrder.CutoffLPT })
            Check(a.SequenceEqual(Simulator.Run(jobs, 3, Policy.Spjf, 200, measure: false, order: order)));
    }
}

static void CutoffBoundary()
{
    Job[] jobs = [J(1, 150), J(2, 400, 10), J(3, 100, 10), J(4, 60, 10), J(5, 1, 11)];
    var r = Simulator.Run(jobs, 1, Policy.Spjf, 100, order: ProtectionOrder.Cutoff);
    Check(r.Select(x => x.Job.Request.Id).SequenceEqual([1, 4, 2, 3, 5]));
    Check(r[2].WaitMs == 200 && r[2].ProtectedRemaining == 2 && r[2].K == 0);
    Check(Simulator.Run(jobs, 1, Policy.Spjf, 101, order: ProtectionOrder.Cutoff)[2].Job.Request.Id == 3);
    Check(Simulator.Run(jobs, 1, Policy.Spjf, 0, order: ProtectionOrder.Cutoff)
        .Select(x => x.Job.Request.Id).SequenceEqual([1, 2, 3, 4, 5]));
}

static void LastWorkers()
{
    Job[] jobs = [J(1, 210), J(2, 240), J(3, 400, 10), J(4, 80, 10), J(5, 300, 10), J(6, 5, 20)];
    var r = Simulator.Run(jobs, 2, Policy.Spjf, 100, order: ProtectionOrder.CutoffLPT);
    Check(r[2].WaitMs == 200 && r[2].ProtectedRemaining == 3 && r[2].Job.Request.Id == 3);
    Check(r[3].StartMs == 240 && r[3].ProtectedRemaining == 2 && r[3].Job.Request.Id == 5);
    Check(r[3].K == 1 && r[3].CandidateId == 5 && r[3].Wrong && !r[3].Alternative);
    var l = Simulator.Run(jobs, 2, Policy.Spjf, 100, order: ProtectionOrder.LastLPT);
    Check(l.Select(x => x.Job.Request.Id).SequenceEqual([1, 2, 4, 3, 5, 6]));
}

static void LargestTies()
{
    Job[] jobs = [J(1, 999, forecast: 2), J(2, 100, forecast: 200), J(3, 800, forecast: 200)];
    var r = Simulator.Run(jobs, 3, Policy.Spjf, 0, order: ProtectionOrder.CutoffLPT);
    Check(r.Select(x => x.Job.Request.Id).SequenceEqual([2, 3, 1]));
    Check(r.All(x => x.StartMs == 0 && x.EarlierStart.Count == 0));
    Check(r[0].K == 1 && r[1].K == 1);
}

static void LongCutoff()
{
    Job[] jobs = [J(1, long.MaxValue - 1000), J(2, 30, 1), J(3, 10, 1)];
    var r = Simulator.Run(jobs, 1, Policy.Spjf, long.MaxValue / 2 + 1, order: ProtectionOrder.Cutoff);
    Check(r[1].Job.Request.Id == 3 && r[1].Reason == Reason.Aging);
}

static void InvalidGroup()
{
    MustReject(() => Simulator.Run([J(1, 10)], 1, Policy.Spjf, order: ProtectionOrder.Cohort));
    MustReject(() => Simulator.Run([J(1, 10)], 1, Policy.Prefix, 5, order: ProtectionOrder.SameTime));
    MustReject(() => Simulator.Run([J(1, 10)], 1, Policy.Spjf, 5, order: (ProtectionOrder)99));
    var c = new ExperimentConfig(10, 3, 1, [1], [1], [0.85], [0.45], 0.9, 50, 4000, false,
        IncludeCohorts: true);
    Check(StudyPlan.CountRuns(c) == 3 * 8 && StudyPlan.Methods(4000, includeCohorts: true).Count() == 8);
    var extra = c with { IncludeTieBreaks = true };
    Check(StudyPlan.CountRuns(extra) == 3 * 11 &&
        StudyPlan.Methods(4000, includeCohorts: true, includeTieBreaks: true).Count() == 11);
    MustReject(() => (extra with { IncludeCohorts = false }).Validate());
    MustReject(() => (extra with { IncludeArrivalWindows = true, IncludeTieBreaks = false }).Validate());
    MustReject(() => (extra with { BatchStepMs = -1 }).Validate());
}

static void GainTradeoff()
{
    Job[] jobs = [J(1, 1000), J(2, 40, forecast: 110), J(3, 100)];
    var curve = MarginCurve.Constant(Math.Log(2));
    var gain = Simulator.Run(jobs, 1, Policy.Gain, margins: curve);
    Check(gain[0].Job.Request.Id == 3 && gain[0].Reason == Reason.GroupGain && gain[0].Wrong);
    Check(Simulator.Run(jobs, 1, Policy.Adaptive, margins: curve)[0].Job.Request.Id == 2);
}

static void Checkpoint()
{
    Job[] jobs = [J(1, 500, large: true), J(2, 10, arrival: 80)];
    var log = CheckpointSimulator.Run(jobs, 1, 100, 5);
    var stats = CheckpointStats.From(log);
    Check(log.Count == 3 && log[1].StartMs == 100 && log[2].StartMs == 110);
    Check(log[2].FinishMs == 515 && stats.TotalResumeCostMs == 5 && stats.PausedJobs == 1);
    Check(stats.MeanLatencyMs == (515 + 30) / 2.0);
    Check(stats.P99LargeWaitMs == 0 && stats.P99LargeTotalWaitMs == 10);
}

static void NoResumeCost()
{
    foreach (var repeated in new[] { false, true })
    {
        var log = CheckpointSimulator.Run([J(9, 501), J(3, 4, 2000)], 2, 100, 40, repeated: repeated);
        Check(log.All(x => x.CostMs == 0));
        Check(CheckpointStats.Completions(log).Single(x => x.Job.Request.Id == 9).FinishMs == 501);
    }
}

static void StageInvariants()
{
    foreach (int workers in new[] { 1, 2, 4 })
    foreach (long? t in new long?[] { null, 3000 })
    foreach (bool repeated in new[] { false, true })
    {
        var input = Workload.Generate(731, 400, workers, 8, 0.95, 0.45, 0.9, 100);
        var log = CheckpointSimulator.Run(input.Jobs, workers, 110, 13, t, repeated: repeated);
        var jobs = CheckpointStats.Completions(log);
        var stats = CheckpointStats.From(log);
        Check(jobs.Count == 400 && stats.TotalResumeCostMs == stats.Interruptions * 13);
        Check(jobs.All(x => x.PauseMs >= 0 && x.WaitMs >= 0 &&
            x.LatencyMs == x.TotalWaitMs + x.Job.ServiceMs + x.ResumeCostMs));
        foreach (var job in log.GroupBy(x => x.Job))
        {
            Check(job.Count(x => x.Finished) == 1 && job.Sum(x => x.WorkMs) == job.Key.ServiceMs);
            Check(job.Zip(job.Skip(1)).All(p => p.First.FinishMs <= p.Second.StartMs &&
                p.Second.CostMs == (p.Second.StartMs == p.First.FinishMs ? 0 : 13)));
        }
        foreach (var worker in log.GroupBy(x => x.Worker))
            Check(worker.Zip(worker.Skip(1)).All(p => p.First.FinishMs <= p.Second.StartMs));
    }
}

static void PausedProtection()
{
    Job[] jobs = [J(1, 500), J(2, 60, 90), J(3, 60, 120), J(4, 60, 190)];
    var log = CheckpointSimulator.Run(jobs, 1, 100, 7, 100, repeated: true);
    Check(log[3].Job.Request.Id == 1 && log[3].Protected && log[3].WorkMs == 400);
}

static void SeedSeparation()
{
    var cfg = new ExperimentConfig(100, 8, 201, [2], [1], [0.85], [0.45], 0.9, 100,
        3000, false, CompareMethods: true, MatchStreams: 4, MatchFirstSeed: 209);
    cfg.Validate();
    MustReject(() => (cfg with { MatchFirstSeed = 208 }).Validate());
    MustReject(() => (cfg with { MatchFirstSeed = 198 }).Validate());
    MustReject(() => (cfg with { LargeShare = 1.1 }).Validate());
    MustReject(() => (cfg with { QuantaMs = [100] }).Validate());
}

static void StrictAdaptive()
{
    Pending[] q = [J(1, 10).Request, J(2, 5).Request];
    foreach (var p in new[] { Policy.IntervalK, Policy.Adaptive, Policy.Gain })
    {
        Check(Scheduler.Choose(q, 0, p, margins: MarginCurve.Constant(Math.Log(2))).Index == 0);
        MustReject(() => Scheduler.Choose(q, 0, p));
    }
}

static void ShareLimits()
{
    var small = Workload.Generate(33, 100, 1, 1, 1, 0, 0.9, 100, 0);
    var large = Workload.Generate(33, 100, 1, 1, 1, 0, 0.9, 100, 1);
    Check(small.Jobs.All(x => !x.IsLarge) && small.Jobs[1].Request.ArrivalMs == 150);
    Check(large.Jobs.All(x => x.IsLarge) && large.Jobs[1].Request.ArrivalMs == 1300);
}

static void OneJob()
{
    Job[] jobs = [J(5, 30, 50)];
    foreach (var m in StudyPlan.Methods(100, MarginCurve.Constant(0.5)))
        Check(Statistics.From(m.Run(jobs, 1)).MeanLatencyMs == 30);
    var parts = CheckpointSimulator.Run(jobs, 1, 10, 5, repeated: true);
    Check(parts.Count == 3 && CheckpointStats.From(parts).MeanLatencyMs == 30);
}

static void MinGain()
{
    var curve = MarginCurve.Constant(Math.Log(2));
    Pending[] q = [J(1, 200).Request, J(2, 160).Request, J(3, 100).Request];
    Check(Scheduler.RequiredRatio(Policy.MinGain, curve, 1) == 2);
    Check(Scheduler.RequiredRatio(Policy.MinGain, curve, 2) == 1.5);
    Check(Scheduler.Choose(q, 0, Policy.Adaptive, margins: curve).Index == 0);
    Check(Scheduler.Choose(q, 0, Policy.MinGain, margins: curve).Index == 2);
}

static void Residual()
{
    var profile = new ServiceProfile([200, 400, 400, 800]);
    Check(profile.Mean == 450 && profile.Remaining(0, 100) == 100);
    Check(profile.Remaining(400, 100) == 400 && profile.Remaining(800, 900) == 100);
    Check(profile.Remaining(900, 200) == 1);
    Check(ServiceProfile.SwitchPenalty(0, 1.2) == 0);
    Check(ServiceProfile.SwitchPenalty(5, 0.75) == 20);
    Check(double.IsPositiveInfinity(ServiceProfile.SwitchPenalty(5, 1)));
}

static void ResidualCost()
{
    var profile = new ServiceProfile([200, 400, 400, 800]);
    Job[] jobs = [J(1, 700), J(2, 65, 50), J(3, 90, 1300)];
    var free = CheckpointSimulator.Run(jobs, 1, 100, 0, repeated: true, profile: profile);
    var costly = CheckpointSimulator.Run(jobs, 1, 100, 10, repeated: true, profile: profile);
    var partial = CheckpointSimulator.Run(jobs[..2], 1, 100, 10, repeated: true, profile: profile);
    Check(free[1].Job.Request.Id == 2 && costly[1].Job.Request.Id == 1);
    Check(partial.Select(x => x.Job).SequenceEqual(costly.Take(partial.Count).Select(x => x.Job)));
    Check(CheckpointStats.From(costly).Interruptions == 0);
}

static void DirectIndex()
{
    long[] samples = [80, 90, 90, 215, 220, 221, 1000, 1599, 1700];
    const double rms = 0.6;
    const int quantum = 220;
    var table = new ConditionalTable(new(samples), quantum, rms);
    for (int step = 0; step < 8; step++)
    for (int knot = 130; knot < 250; knot += 3)
    {
        int done = step * quantum;
        double p = Math.Exp((double)knot / ConditionalTable.Resolution);
        var cohort = samples.Where(s => s > done).Select(s => (
            left: s - done, w: Math.Exp(-Math.Pow(Math.Log(p / s) / rms, 2) / 2))).ToList();
        double expected = cohort.Sum(x => x.left * x.w) / cohort.Sum(x => x.w);
        double best = double.PositiveInfinity;
        for (int h = quantum; h <= quantum * 8; h += quantum)
        {
            double chance = cohort.Where(x => x.left <= h).Sum(x => x.w);
            if (chance > 0) best = Math.Min(best, cohort.Sum(x => Math.Min(x.left, h) * x.w) / chance);
        }
        var scores = table.Evaluate(done, p);
        Check(Math.Abs(expected - scores.Expected) < 1e-8 && Math.Abs(best - scores.Index) < 1e-8);
    }
}

static void EarlyExit()
{
    var p = new ServiceProfile([100, 100, 100, 100, 1500]);
    var table = new ConditionalTable(p, 220, 0.8);
    var result = table.Evaluate(0, Math.Sqrt(100 * 1500));
    Check(result.Index < result.Expected && Math.Abs(result.Index - 155) < 1);
    var single = new ConditionalTable(p, 1600, 0.8);
    Check(single.Evaluate(0, 300).Index == single.Evaluate(0, 300).Expected);
}

static void ExactIndex()
{
    var work = Workload.Generate(267, 300, 3, 10, 0.85, 0, 0.9, 500);
    var fit = new ConditionalTable(Workload.CreateProfile(267, 500, 0.2), 110, work.ErrorRms);
    var a = CheckpointSimulator.Run(work.Jobs, 3, 110, 5, 3000, false, true, fit.Index);
    var b = CheckpointSimulator.Run(work.Jobs, 3, 110, 5, 3000, false, true, fit.Posterior);
    Check(fit.Rows == 0 && fit.Columns == 0 && a.SequenceEqual(b));
    Check(fit.Evaluate(330, 540).Expected == 210);
}

static void ConditionalTails()
{
    var profile = new ServiceProfile([80, 100, 100, 300, 500, 700]);
    var fit = new ConditionalTable(profile, 100, 0.4);
    Check(fit.Evaluate(100, 110).Expected < fit.Evaluate(100, 700).Expected);
    Check(fit.Evaluate(600, 500) == new StageScores(100, 100));
    Check(fit.Evaluate(700, 500) == new StageScores(1, 1));
    Check(fit.Evaluate(800, 900) == new StageScores(100, 100));
    Check(fit.Evaluate(0, double.MaxValue).Index > 0);
    Check(fit.Evaluate(0, double.Epsilon).Expected > 0);
    Check(profile.Histogram().Sum(x => x.Count) == 6);
    MustReject(() => fit.Evaluate(101, 100));
    MustReject(() => fit.Evaluate(0, 0));
    MustReject(() => new ConditionalTable(profile, 0, 1));
    MustReject(() => new ConditionalTable(profile, 100, double.NaN));
}

static void ConditionalHistory()
{
    var table = new ConditionalTable(new ServiceProfile([100, 120, 600, 900]), 110, 0.7);
    Job[] jobs = [J(1, 800, 0, 200), J(2, 60, 110, 250), J(3, 150, 5000)];
    foreach (var model in new[] { table.Index, table.Posterior })
    {
        var a = CheckpointSimulator.Run(jobs, 1, 110, 0, 500, false, true, model);
        var b = CheckpointSimulator.Run(jobs[..2], 1, 110, 0, 500, false, true, model);
        Check(b.SequenceEqual(a.Take(b.Count)));
        Check(a.Sum(x => x.WorkMs) == 1010 && a.Count(x => x.Finished) == 3);
    }
}

static void ConditionalPlan()
{
    var c = new ExperimentConfig(10, 3, 1, [1], [1], [0.85], [0.45], 0.9, 50, 4000, false,
        QuantaMs: [110,220], ResumeCostsMs: [0,5], IncludeStages: true,
        IncludeResidual: true, IncludeConditional: true);
    c.Validate();
    Check(StudyPlan.CountRuns(c) == 3 * (5 + 2 * 2 * 2 * 5));
    MustReject(() => (c with { IncludeResidual = false }).Validate());
}

static void WindowBoundary()
{
    var priority = new ConditionalTable(new([150, 500]), 100, 0).Posterior;
    Job[] jobs = [J(1, 200), J(2, 500)];
    var tight = CheckpointSimulator.Run(jobs, 1, 100, 0, 100, false, true, priority, window: true);
    var wider = CheckpointSimulator.Run(jobs, 1, 100, 0, 101, false, true, priority, window: true);
    Check(tight[0].Committed && !tight[0].Protected && tight[0].WorkMs == 200);
    Check(!wider[0].Committed && wider[0].WorkMs == 100);
    Check(tight[1].Protected && !tight[1].Committed);
    MustReject(() => CheckpointSimulator.Run(jobs, 1, 100, 0, null, false, true, priority, window: true));
}

static void WindowPriority()
{
    var priority = new ConditionalTable(new([150, 500]), 100, 0).Posterior;
    Job[] jobs = [J(1, 500), J(2, 100, 150), J(3, 5, 250)];
    var a = CheckpointSimulator.Run(jobs, 1, 100, 0, 50, false, true, priority, window: true);
    Check(!a[0].Committed && !a[1].Committed);
    Check(a[2].Protected && a[2].Job.Request.Id == 2);
    Check(a[3].Protected && a[3].Job.Request.Id == 1);
    var b = CheckpointSimulator.Run(jobs, 1, 100, 0, 0, false, true, priority, window: true);
    Check(b.All(x => x.Protected && !x.Committed && x.Finished));
}

static void WindowHistory()
{
    var p = new ConditionalTable(new([150, 500]), 100, 0.3).Posterior;
    var a = CheckpointSimulator.Run([J(1, 20, 0, 180), J(2, 490)], 1, 100, 5, 100, false, true, p, true);
    var b = CheckpointSimulator.Run([J(1, 300, 0, 180), J(2, 490), J(3, 20, 1)], 1, 100, 5, 100, false, true, p, true);
    Check(a[0].Committed && b[0].Committed && a[0].Job.Request.Id == b[0].Job.Request.Id);
    Check(a.Sum(x => x.WorkMs) == 510 && b.Sum(x => x.WorkMs) == 810);
}

static void ForecastBounds()
{
    MustReject(() => Simulator.Run([new Job(new Pending(1, 0, 4, 5, 8), 3, false)], 1, Policy.Prefix));
    MustReject(() => Simulator.Run([new Job(new Pending(1, 0, 9, 5, 8), 3, false)], 1, Policy.Prefix));
    MustReject(() => Simulator.Run([new Job(new Pending(1, 0, 0, 0, 8), 3, false)], 1, Policy.Prefix));
}
