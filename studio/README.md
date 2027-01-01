# PhotoQueue Studio 1.2.0

[Русский обзор](../README.md) · [English overview](../README.en.md) · [Results and recording protocol](../experiments/studio/README.md)

Local image-processing service for Windows x64. The coordinator accepts images asynchronously and sends jobs to two worker processes in the measured configuration. Each worker uses a single codec thread. One job ends when all requested files are ready.

Локальный сервис для Windows x64. Координатор принимает снимки асинхронно. В измеренной конфигурации два процесса независимо кодируют изображения, у каждого один поток кодека. Готовность задания наступает после выпуска всех версий.

## Build and run · Сборка и запуск

Use Windows x64, PowerShell 7, .NET SDK 10 and Node.js 20 with npm. The original build used SDK 10.0.405, Node 20.18.1 and npm 10.8.2. See [SDK selection](global.json), [NuGet packages](src/Studio/packages.lock.json) and [npm packages](src/Web/package-lock.json). The first build needs access to npm and NuGet or populated local caches. Start at the repository root.

Нужны Windows x64, PowerShell 7, .NET SDK 10 и Node.js 20 с npm. Для первой сборки нужен доступ к NuGet и npm либо локальные копии пакетов. Выполните в PowerShell из корня репозитория.

~~~powershell
Set-Location studio
$web = Join-Path ([IO.Path]::GetTempPath()) ('pq-web-' + [guid]::NewGuid().ToString('N'))
.\Build.ps1 -WebBuild $web -Output .\app
.\Demo.cmd
~~~

[Build.ps1](Build.ps1) installs web packages from the lock file with install scripts disabled, builds the client, tests the service and publishes the local application. [Demo.cmd](Demo.cmd) opens a fresh isolated session on a loopback port. Stop it with Ctrl+C in its own console. The service UI is in Russian.

В студии выберите **Короткий показ → 10–50 файлов → 20 фото → FIFO → Все сразу**. Запустите сравнение на наборе 361001. Верхняя таблица показывает новое кодирование, нижняя — воспроизведение на общих длительностях. В репозитории есть [первые 50 синтетических снимков](src/Samples/361001) и копии первых 20 для короткого показа. Отдельная загрузка 550 оригиналов нужна только для полного измерения.

Use **Короткий показ** (short demo), **10–50 файлов**, **20 фото**, **FIFO**, then **Все сразу** (all at once). Start a comparison on set 361001. The first table shows new encoding runs. The second replays fixed service durations to isolate the effect of the order. The first 50 synthetic files are included.

## Implementation · Реализация

- [Ready queue](src/Scheduling/ReadyQueue.cs) and [dispatch loop](src/Scheduling/Experiment.cs). The lowest score wins before the age cutoff. Admission order breaks ties.
- [Image processing](src/Studio/Imaging/Imaging.cs), [worker communication](src/Studio/Imaging/WorkerSlot.cs) and [measurement boundary](src/Studio/Measurement.cs).
- [Input features](src/Studio/Imaging/Header.cs) and [adaptive prediction](src/Studio/AdaptiveForecast.cs). The comparison uses a fixed prediction to keep the methods comparable.
- [Web client](src/Web/src/main.tsx), [short demonstration](src/Web/public/mini/mini.js) and [result explorer](src/Web/public/defense/control.js).
- [Tests](tests/Tests.csproj), [fixed profile](docs/demo/settings.json) and [component notices](licenses/NOTICE.txt).

The [study](study/README.md) folder contains historical measurements for regression checks and the archived report in the UI. Use the [1.2.0 measurements](../experiments/studio/README.md) for the current conclusions. The original measured executable had SHA-256 `ba08145265a29aca5846ae356b0359d6f7e684623acd2e41c9759e1b5c057415`. Recompilation may change the digest.

В разделе [study](study/README.md) сохранён исторический контроль для регрессионных тестов и страницы архива. Результаты основного текста относятся к [измерениям версии 1.2.0](../experiments/studio/README.md). Исходная версия демонстрационных страниц содержала учебную группу в подвале. В публичной копии оставлено имя автора. Готовые исполняемые файлы в Git не включены.
