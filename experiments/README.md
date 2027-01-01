# Reproducing PhotoQueue · Воспроизведение результатов

[Русский обзор](../README.md) · [English overview](../README.en.md) · [Release v1.0.0](https://github.com/Nefenthes-2/PhotoQueue/releases/tag/v1.0.0)

## 1. Quick check · Быстрая проверка

Run from the root of a fresh checkout. The Python scripts require Python 3.10+ and use the standard library unless explicitly stated. Keep assertions enabled.

Выполняйте команды из корня репозитория в Python 3.10 или новее. Для основных проверок достаточно стандартной библиотеки. Запускайте Python без флагов `-O` и `-OO`.

~~~console
python examples/fourteen.py
python tools/check.py
python tools/figures.py --check
~~~

The first command rebuilds eight schedules from one 14-job input. The second checks the recorded results and resamples whole paired streams for two primary intervals. The third compares every README figure with its source data. No network access is needed for these checks.

Первая команда заново строит восемь расписаний для примера на 14 заданиях. Вторая проверяет таблицы и два основных интервала по парным потокам. Третья сверяет шесть иллюстраций README с исходными числами. Эти команды не требуют сети.

## 2. Formal claims · Доказательства

Install [elan](https://github.com/leanprover/elan) to select the version in [lean-toolchain](../lean-toolchain). All modules use the standard Lean distribution. No Mathlib checkout is required.

Установите [elan](https://github.com/leanprover/elan). Версию Lean задаёт файл проекта. При первом запуске elan может загрузить Lean 4.36.0. Все модули обходятся без Mathlib.

~~~console
lake build
python tools/verify_proofs.py
~~~

[The index](../proofs/Index.md) covers 403 named theorems and lemmas in 11 modules, including helpers. The audit asks Lean for the transitive axiom dependencies of each declaration. The allowed set is `propext`, `Quot.sound` and `Classical.choice`. The 32 statements in `RankChange` and six in `RangeAudit` are the starting point for the Range example. Other modules cover distinct policies, protection rules and counterexamples.

[Указатель](../proofs/Index.md) включает вспомогательные утверждения. Для каждого имени проверяются зависимости от аксиом. Начните с 32 утверждений `RankChange` и шести следствий `RangeAudit`. В исходном исследовательском комплекте эти шесть следствий добавлялись в памяти из отдельного фрагмента. Здесь это самостоятельный модуль. Остальные результаты относятся к другим правилам и задачам. Их гарантии нельзя автоматически переносить на Range.

## 3. Model · Симулятор

~~~console
python tools/reproduce.py --tests-only
python tools/reproduce.py --out out/confirmation
~~~

Install .NET SDK 9. The original measurements used 9.0.101. Without `--out` the script uses a temporary directory. With it the path must be new. It builds the C# projects, executes the 92 tests and compares all rows of `runs.csv` against [the reference](model/runs.csv). There are 1,000 primary streams and six additional sets of 100 streams. Running eight methods on each produces 12,800 rows, or 128 million assignments. This counts the same jobs under different policies.

Понадобится .NET SDK 9. Без `--out` файлы повтора создаются во временной папке. Указанный каталог должен быть новым. При сохранении в нём остаются первичные ряды, выборочные расписания, параметры и контрольные суммы. Из 16 млн разных модельных заданий 10 млн относятся к основному режиму. Восемь методов проходят одни и те же потоки.

[Simulator source and design](../simulator/README.md) · [Model results](model/README.md) · [Prefix and replay checks](replay/README.md)

## 4. Data release · Журналы

~~~console
python tools/fetch_data.py
python tools/fetch_data.py --offline
python -B -X utf8 experiments/model/verify.py --full
python -B -X utf8 experiments/replay/check.py
python -B -X utf8 experiments/studio/check.py
~~~

The first command downloads three archives, about 34.5 MB in total. The downloader checks the [recorded byte counts and SHA-256 digests](assets.json) before saving. Existing files are verified and never overwritten. The remaining commands work without network access. The original verification programs print results in Russian. Their saved data files are also readable with a standard CSV reader.

Первая команда загружает три архива общим объёмом около 34,5 МБ. Загрузчик сверяет длину и SHA-256, проверяет существующие файлы и не заменяет их. После этого все проверки выполняются без сети. Вручную можно скачать файлы из [выпуска](https://github.com/Nefenthes-2/PhotoQueue/releases/tag/v1.0.0) и разместить их по таблице.

| Asset | Local destination | Scope |
|---|---|---|
| `model-data.zip` | `experiments/model/PhotoQueue.zip` | Model inputs, tuning, logs, 56 saved schedules and the original source snapshot |
| `replay-data.zip` | `experiments/replay/data.zip` | Prefixes, common-duration replays, dispatch costs, example and independent checks |
| `studio-data.zip` | `experiments/studio/data.zip` | Encoding measurements for 924 runs, 33,880 assignments and the bootstrap indices |
| `PhotoQueue-fixtures-550.zip` | `experiments/studio/PhotoQueue-fixtures-550.zip` | Optional synthetic originals for new encoding runs |
| `studio-history.zip` | `experiments/studio/studio-history.zip` | Optional early Studio 1.0 logs, available with `--history` |

The historical logs are separate from the current 1.2.0 data. To use the old report generator, extract `studio-history.zip` at the repository root, keeping the folder structure. No other checks depend on this archive.

## 5. Encode the images · Новое кодирование

To encode images, follow the [Windows build guide](../studio/README.md) and [measurement instructions](studio/README.md). The service includes the first 50-image set. For all 550 originals, use `python tools/fetch_data.py --fixtures`. The 87 MB input archive is optional. Only the matching input files and output hashes are expected to repeat across comparable builds. Timing varies by machine and load.

Для запуска студии достаточно встроенных 50 снимков. Для полного измерения на всех 550 изображениях используйте `python tools/fetch_data.py --fixtures`. Подробности в [инструкции сборки](../studio/README.md) и [методике](studio/README.md). Повтор рассчитан на свежую базу. Время и места методов на другом компьютере могут измениться.
