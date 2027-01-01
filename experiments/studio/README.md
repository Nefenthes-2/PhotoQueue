# Измерения PhotoQueue Studio 1.2.0

[Reproduction guide · Инструкция](../README.md)

В корне репозитория выполните `python tools/fetch_data.py`. Программа разместит архив `data.zip` рядом с проверочным скриптом. Команды ниже выполняются из папки `experiments/studio`.

Выполнены 924 запуска на 11 наборах по 50 тестовых изображений. Из них 484 запуска относятся к сравнению очередей на 50 файлах, 352 — к первым 10 и 20 файлам тех же наборов, ещё 88 — к сравнению числа обработчиков и способа допуска. Все серии содержат повторное кодирование.

**Быстрая проверка.** В папке этого файла выполните команду в Python 3.10 или новее. Достаточно стандартной библиотеки. Доступ к сети, распаковка, оригиналы снимков и работающий сервис не требуются.

```powershell
python -B -X utf8 check.py
```

Программа проверяет архив, восстанавливает 29 480 назначений по правилам выбора и разбирает 4 400 назначений обычной студии. По журналам она заново вычисляет все 896 строк восьми сводных файлов, включая парные интервалы. Код завершения 0 означает, что проверка пройдена. Текстовые поля сопоставляются точно, числовые — с абсолютным допуском 0,000001 или относительным 10⁻¹⁰. Ключ `--export Сводки` создаёт новую папку с результатами. Ключ `--numpy` дополнительно проверяет генерацию всех 110 000 индексов бутстрэпа, для него нужен NumPy.

## С чего начать

| Вопрос | Материал |
| --- | --- |
| Что показывает опыт на 10, 20 и 50 файлах? | [Сопоставление четырёх правил](tables/small_comparison.csv), [по каждому набору](tables/small_by_set.csv), [набор для показа 361001](tables/small_example.csv) |
| Какие места заняли 11 правил на 50 файлах? | [Средние по правилам](tables/physical.csv), [шесть показателей](tables/contrasts.csv), [первое расхождение](tables/divergences.csv) |
| Что меняется при переходе от одного процесса к двум и при перекрытии приёма с обработкой? | [Показатели конфигураций](tables/pool_summary.csv), [парные разности](tables/pool_pairs.csv) |
| Где находятся первичные записи? | [Архив результатов](https://github.com/Nefenthes-2/PhotoQueue/releases/download/v1.0.0/studio-data.zip) с журналами, планами и индексами для бутстрэпа |
| Как читать таблицы и повторить вычисления? | [Методика](Методика.md) и [проверочная программа](check.py) |
| Как повторить кодирование на тех же файлах? | [Сценарий измерения](repeat/Repeat.ps1) и [исходный проект](../../studio/README.md). Порядок запуска приведён ниже. |

## Что можно заключить

При общем допуске 20 снимков среднее время до готовности у Range составило 840,33 мс, у FIFO — 1 061,54 мс. Среднее парных разностей до округления равно 221,20 мс в пользу Range. Выигрыш получен на всех 11 наборах. С обеими настройками Boost совпали все 22 порядка назначений. Поэтому разницу времени между Range и Boost в этих запусках нельзя приписать смене приоритета.

На 50 снимках Range занял 7-е место по среднему при общем допуске и 5-е при подаче группами. В обоих случаях лидировал SPJF. Среднее время у Range оказалось ниже, чем у FIFO, на 22,37 % и 26,02 % соответственно.

При неизменном Range и общем допуске второй процесс сократил среднее время от создания партии сервером до готовности снимка на 49,38 %. При двух процессах допуск после проверки каждого файла сократил это время ещё на 30,05 % относительно общего допуска. У этих двух процентов разные основания.

Все результаты относятся к указанным файлам, профилю и машине. Проверка по архиву воспроизводит арифметику и решения при записанных временах. При новом кодировании длительности могут отличаться.

## Repeat encoding · Повторное кодирование

To re-run the recorded protocol, [build Studio](../../studio/README.md) on Windows x64, close the demo, then run these commands from the **repository root**. Use a short local checkout path. The default check verifies the 550 synthetic input files without starting any processing. The optional `-Run` performs 924 encoding runs. Use a fresh output directory for each run. Keep other CPU-intensive applications closed.

Для повтора сначала [соберите студию](../../studio/README.md), закройте демо и перейдите в **корень репозитория**. Рекомендуется короткий путь к папке. Первая команда запуска измерительного сценария без `-Run` только сверяет хеши входов. Следующая, с `-Run`, выполняет 924 запуска с кодированием. Для нового повтора требуется новый каталог вывода.

~~~powershell
python tools/fetch_data.py --fixtures
Expand-Archive -LiteralPath 'experiments/studio/PhotoQueue-fixtures-550.zip' -DestinationPath 'out/inputs'
$exe = (Resolve-Path -LiteralPath 'studio/app/PhotoQueue.Studio.exe').Path
$sha = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
$p = @{
  Application = $exe
  BuildSha256 = $sha
  Inputs = 'out/inputs/PhotoQueue-inputs'
  Output = 'out/measured'
}
& ./experiments/studio/repeat/Repeat.ps1 @p
~~~

~~~powershell
& ./experiments/studio/repeat/Repeat.ps1 @p -Run
python -B -X utf8 experiments/studio/check.py --new out/measured --build-sha256 $sha --export out/summary
~~~

The archived results always require the original executable hash. A new measurement may explicitly supply a different build hash. This records the executable under test, without asserting binary equivalence to the original. The short and worker runs use the same local build. Compare the output images and timings separately.

В публичной копии [сценария](repeat/Repeat.ps1) добавлена явная передача SHA-256 локально собранной программы для нового опыта. Исходная проверка архивных измерений по-прежнему требует зафиксированный хеш. Если версии кодеков или среда дали другие выходные файлы, сопоставлять задержки как измеренные при одинаковом качестве нельзя.

[Шаги короткого опыта](repeat/lab/2026/short/Сравнение%20с%20Boost.md) · [Протокол измерения](repeat/lab/2026/workers/Протокол.md) · [Общий порядок проверки](../README.md)
