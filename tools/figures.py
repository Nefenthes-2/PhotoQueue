"""Generate all README figures directly from the published results. No dependencies."""
import argparse
import csv
import json
from html import escape
from pathlib import Path
from statistics import fmean

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "docs" / "figures"
INK = "#162c40"
GRAY = "#475f71"
TEAL = "#006e65"
GOLD = "#ffcc70"
GRID = "#d7e1e6"
BG = "#f9fbfc"


def read(path):
    with (ROOT / "experiments" / path).open(encoding="utf-8-sig", newline="") as stream:
        return list(csv.DictReader(stream))


class Plot:
    def __init__(self, h, title, caption):
        self.items = [
            f'<svg xmlns="http://www.w3.org/2000/svg" width="960" height="{h}" '
            f'viewBox="0 0 960 {h}" role="img" aria-labelledby="title caption">',
            f'<title id="title">{escape(title)}</title><desc id="caption">{escape(caption)}</desc>',
            f'<rect width="960" height="{h}" fill="{BG}" rx="16"/>',
            '<g font-family="Segoe UI, Arial, DejaVu Sans, sans-serif">',
        ]
        self.text(32, 43, title, 26, INK, 700)
        self.text(32, 73, caption, 18, GRAY)

    def text(self, x, y, label, size=17, color=INK, weight=400, anchor="start"):
        self.items.append(f'<text x="{x:.2f}" y="{y:.2f}" font-size="{size}" fill="{color}" '
                          f'font-weight="{weight}" text-anchor="{anchor}">{escape(str(label))}</text>')

    def line(self, x1, y1, x2, y2, color=GRID, width=1, dash=""):
        style = f' stroke-dasharray="{dash}"' if dash else ""
        self.items.append(f'<path d="M{x1:.2f} {y1:.2f} L{x2:.2f} {y2:.2f}" '
                          f'stroke="{color}" stroke-width="{width}"{style}/>')

    def rect(self, x, y, w, h, color, radius=5):
        self.items.append(f'<rect x="{x:.2f}" y="{y:.2f}" width="{w:.2f}" height="{h:.2f}" '
                          f'rx="{radius}" fill="{color}"/>')

    def dot(self, x, y, color):
        self.items.append(f'<circle cx="{x}" cy="{y:.2f}" r="6.5" stroke="white" '
                          f'stroke-width="2" fill="{color}"/>')

    def svg(self):
        return "\n".join([*self.items, "</g>", "</svg>"]) + "\n"


def example(ru):
    data = json.loads((ROOT / "experiments/replay/example14.json").read_text(encoding="utf-8-sig"))
    modes = {m["method"]: m["steps"] for m in data["modes"]}
    early = modes["Range"][-1]["end"]
    late = modes["Boost-5000@6000"][-1]["end"]
    diff = late - early
    p = Plot(390, f"Последний снимок готов на {diff} мс раньше" if ru else
             f"The last image finishes {diff} ms earlier",
             "Фрагмент примера на 14 заданиях. Две дорожки показывают работу двух процессов." if ru else
             "Last part of the 14-job example. Each lane represents one worker.")
    x = lambda t: 198 + (t - 5100) * 2.45
    ms = "мс" if ru else "ms"
    for t in range(5100, 5381, 40):
        p.line(x(t), 112, x(t), 351)
        p.text(x(t), 104, str(t), 16, GRAY, 500, "middle")
    p.text(930, 104, ms, 16, GRAY, 500, "end")
    palette = {10: ("#d5dee4", INK), 11: ("#255472", "white"), 12: (TEAL, "white"),
               13: ("#dbe9f5", INK), 14: (GOLD, INK)}
    for y, policy in [(124, "Boost-5000@6000"), (262, "Range")]:
        p.text(30, y + 34, policy.split("@")[0].replace("-", " "), 20, INK, 700)
        p.text(30, y + 63, str(modes[policy][-1]["end"]) + " " + ms, 20, TEAL, 700)
        for w in range(2):
            p.rect(x(5100), y + 45*w, x(5380)-x(5100), 39, "#ecf1f4")
        for a in modes[policy]:
            if a["end"] <= 5100:
                continue
            left, right = x(max(5100, a["start"])), x(a["end"])
            top = y + 45*(a["worker"]-1)
            fill, text = palette[a["id"]]
            p.rect(left + 1, top, right - left - 2, 39, fill)
            label = ("… " if a["start"] < 5100 else "") + ("№ " if ru else "#") + str(a["id"])
            p.text((left+right)/2, top+26, label, 19, text, 700, "middle")
    for t in (early, late):
        p.line(x(t), 214, x(t), 253, TEAL, 2)
    p.line(x(early), 244, x(late), 244, TEAL, 2)
    p.text((x(early)+x(late))/2, 236, f"−{diff} {ms}", 18, TEAL, 700, "middle")
    p.text(32, 374, "№ 14 поступает в 5260 мс. В Range второй процесс уже свободен." if ru else
           "Job #14 arrives at 5260 ms. With Range, worker 2 is already free.", 17, GRAY)
    return p.svg()


def horizon(ru):
    rows = [r for r in read("replay/prefixes.csv") if r["method"] == "Boost-5000@6000"]
    p = Plot(412, "Когда Range опережает Boost 5000" if ru else "When does Range pull ahead of Boost 5000?",
             "Boost 5000 минус Range, мс на снимок. Отрезки показывают парные 95%-е интервалы." if ru else
             "Boost 5000 minus Range, ms per image. Vertical bars show paired 95% intervals.")
    y = lambda n: 331 - 7.5*n
    for g in range(0, 31, 5):
        p.line(57, y(g), 926, y(g), GRAY if g == 0 else GRID, 1.5 if g == 0 else 1)
        p.text(44, y(g)+6, g, 16, GRAY, 400, "end")
    previous = None
    for i, a in enumerate(rows):
        x = 89 + i * 89
        gain, low, high = map(float, [a["gain"], a["low"], a["high"]])
        color = TEAL if low > 0 else GRAY
        if previous:
            p.line(*previous, x, y(gain), "#6d9d9a", 3)
        p.line(x, y(low), x, y(high), color, 2.5)
        for limit in (low, high):
            p.line(x-6, y(limit), x+6, y(limit), color, 2)
        p.dot(x, y(gain), color)
        value = f"{gain:.1f}".replace(".", "," if ru else ".") if abs(gain) >= .05 else "≈0"
        p.text(x, y(high) - 13, value, 18, color, 700, "middle")
        p.text(x, 369, a["n"], 17, INK, 500, "middle")
        previous = x, y(gain)
    p.text(480, 397, "Число заданий с начала каждого из 1 000 потоков" if ru else
           "Jobs taken from the start of each of the same 1,000 streams", 16, GRAY, 400, "middle")
    return p.svg()


def batches(ru):
    rows = read("studio/tables/small_by_set.csv")
    times = {(r["seed"], r["method"]): float(r["mean"]) for r in rows
             if r["size"] == "20" and r["mode"] == "together"}
    seeds = sorted(set(k[0] for k in times))
    gains = [times[s, "FIFO"] - times[s, "Range"] for s in seeds]
    p = Plot(346, "На всех 11 наборах Range опередил FIFO" if ru else "Range beat FIFO on all 11 image sets",
             "Реальное кодирование. Экономия в мс на снимок при одновременном допуске 20 файлов." if ru else
             "Measured encoding. Milliseconds saved per image when 20 files were admitted together.")
    y = lambda n: 278 - .31*n
    p.line(29, y(0), 931, y(0), GRAY)
    for i, (seed, g) in enumerate(zip(seeds, gains)):
        x = 72+i*81.6
        p.rect(x-23, y(g), 46, y(0)-y(g), TEAL, 4)
        p.text(x, y(g)-8, round(g), 18, INK, 700, "middle")
        p.text(x, 303, seed, 15, GRAY, 500, "middle")
    mid = f"{fmean(gains):.2f}".replace(".", "," if ru else ".")
    p.text(480, 332, f"Номер набора  ·  два прохода на набор  ·  средняя экономия {mid} мс" if ru else
           f"Set ID  ·  two passes per set  ·  mean saving {mid} ms", 17, GRAY, 500, "middle")
    return p.svg()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="Fail if any figure differs")
    args = parser.parse_args()
    if not args.check:
        OUT.mkdir(exist_ok=True, parents=True)
    for label, chart in [("example", example), ("horizon", horizon), ("sets", batches)]:
        for language in ("ru", "en"):
            path = OUT / f"{label}.{language}.svg"
            text = chart(language == "ru")
            if args.check:
                if text != path.read_text(encoding="utf-8"):
                    raise ValueError(f"Stale figure: {path.name}")
            else:
                path.write_text(text, encoding="utf-8", newline="\n")
    print("Six README figures " + ("verified." if args.check else "written."))
