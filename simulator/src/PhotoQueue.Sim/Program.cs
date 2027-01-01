using System.Globalization;
using System.Text;
using System.Text.Json;
using PhotoQueue.Core;
using PhotoQueue.Sim;

Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");

try
{
    if (args is [] or ["demo"])
    {
        Demo();
        return 0;
    }
    if (args is ["bench", ..] && args.Length <= 2)
    {
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
        ChoiceBenchmark.Run(args.Length == 2 ? args[1] :
            Path.Combine("results", $"bench-{DateTime.Now:yyyyMMdd-HHmmss-fff}"), cancel.Token);
        return 0;
    }
    if (args is ["run", ..] && args.Length <= 3)
    {
        string configPath = args.Length > 1 ? args[1] : Path.Combine("configs", "quick.json");
        var config = ExperimentConfig.Read(configPath);
        string label = Path.GetFileNameWithoutExtension(configPath);
        string output = args.Length > 2 ? args[2]
            : Path.Combine("results", $"{label}-{DateTime.Now:yyyyMMdd-HHmmss-fff}");
        Console.WriteLine($"Синтетическая нагрузка, {config.Jobs} заданий на поток, повторений {config.Repetitions}.");
        Console.WriteLine($"Запланировано прогонов {StudyPlan.CountRuns(config):N0}. Остановить серию можно клавишами Ctrl+C.");
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
        int last = -10;
        long runs = Experiment.Run(config, output, p =>
        {
            int percent = (int)(100.0 * p.Completed / p.Total);
            if (percent / 10 == last / 10) return;
            last = percent;
            Console.WriteLine($"{percent,3}%   {p.Completed,6} / {p.Total}    " +
                $"Исполнителей {p.Scenario.Workers}, группа {p.Scenario.BatchSize}, ρ = {p.Scenario.Load}, σ = {p.Scenario.Sigma}");
        }, cancel.Token);
        Console.WriteLine($"Готово. Прогонов {runs}. Результаты сохранены в {Path.GetFullPath(output)}");
        return 0;
    }
    Console.WriteLine("""
        PhotoQueue · моделирование очереди фотографий
        Из корня проекта после dotnet run --project src/PhotoQueue.Sim -c Release -- укажите
          demo                        Контрольный пример с семью заданиями (по умолчанию)
          bench [папка]               Время решения на заранее созданных очередях
          run                         Короткая серия с журналом решений
          run <файл.json> [папка]     Серия с выбранными параметрами, папка должна быть пустой
        """);
    return args is ["-h" or "--help" or "help"] ? 0 : 2;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Расчёт остановлен. Неполные результаты исключены из анализа.");
    return 130;
}
catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException
    or ArgumentException or OverflowException)
{
    Console.Error.WriteLine($"Не удалось выполнить расчёт. {error.Message}");
    return 1;
}

static void Demo()
{
    var jobs = Workload.Counterexample();
    Console.WriteLine("PhotoQueue   /   Проверка на семи заданиях   /   2 исполнителя");
    Console.WriteLine("В 0 с поступают A (10 с), B (2 с), C (1 с). В 10 с поступают D, E, F, G (по 1 с).");
    Console.WriteLine("Прогноз точный. Интервалы имеют нулевую ширину. Защита от ожидания выключена.");
    Console.WriteLine();
    Console.WriteLine("Метод       Момент завершения, с               Средняя задержка");
    Console.WriteLine("              A    B    C    D    E    F    G");
    foreach (var (label, policy) in new[] { ("FIFO", Policy.Fifo), ("SPJF", Policy.Spjf), ("Interval", Policy.Interval) })
    {
        var log = Simulator.Run(jobs, 2, policy);
        Console.Write($"{label,-10}");
        foreach (var item in log.OrderBy(x => x.Job.Request.Id))
            Console.Write($"{item.FinishMs / 1000,5}");
        Console.WriteLine($"       {Statistics.From(log).MeanLatencyMs / 1000:F3} с");
    }
    Console.WriteLine();
    Console.WriteLine("Поздний старт A задерживает вторую группу. Все обгоны верны, но средняя задержка растёт.");
}
