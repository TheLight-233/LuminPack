"""Renders README benchmark charts (light and dark SVG) from a BenchmarkDotNet JSON report.

Usage: python benchmarks/make-charts.py <artifacts directory> <output directory> [report-github.md files...] [--job TieredPGO]
Reads JSON or '*-report-github.md' reports and writes <suite>-light.svg, <suite>-dark.svg and summary.json.
Binary reports may include the LuminPack Protobuf and protobuf-net pair.
"""
import glob
import argparse
import json
import os
from xml.sax.saxutils import escape

BINARY = [("LuminPack", "LuminPack"), ("Nino", "Nino"), ("MemoryPack", "MemoryPack"),
          ("MessagePack", "MessagePack")]
PROTOBUF = [("LuminPack Protobuf", "LuminPackProtobuf"), ("protobuf-net", "ProtobufNet")]


def binary_panels(libraries):
    """Build both panels in the same order with the matching LuminPack writer or reader first."""
    return [(op, [(label, method + op) for label, method in libraries]) for op in ("Serialize", "Deserialize")]


SUITES = {
    "SimpleBenchmark": ("Simple class", binary_panels(BINARY)),
    "SerializeBenchmark": ("Game save (nested collections)", binary_panels(BINARY)),
    "PolymorphismBenchmark": ("Polymorphism (interfaces and abstract classes)", binary_panels(BINARY)),
    "JsonBenchmark": ("JSON (game save)", [
        ("Serialize", [("LuminPack", "LuminPackSerializeToJson"), ("System.Text.Json", "SystemTextJsonSerialize"),
                       ("Newtonsoft.Json", "NewtonsoftJsonSerialize"), ("RE:Dox", "ReDoXJsonSerialize")]),
        ("Deserialize", [("LuminPack", "LuminPackDeserializeFromJson"), ("System.Text.Json", "SystemTextJsonDeserialize"),
                         ("Newtonsoft.Json", "NewtonsoftJsonDeserialize"), ("RE:Dox", "ReDoXJsonDeserialize")]),
    ]),
}

COLORS = {"LuminPack Protobuf": "#0891B2", "protobuf-net": "#65A30D",
          "LuminPack": "#8B5CF6", "Nino": "#EC4899", "MemoryPack": "#3B82F6", "MessagePack": "#F59E0B",
          "System.Text.Json": "#10B981", "Newtonsoft.Json": "#EF4444", "RE:Dox": "#64748B"}

THEMES = {
    "light": {"bg": "#FFFFFF", "border": "#D0D7DE", "text": "#1F2328", "muted": "#59636E", "grid": "#EAEEF2"},
    "dark": {"bg": "#0D1117", "border": "#30363D", "text": "#E6EDF3", "muted": "#9198A1", "grid": "#21262D"},
}


def format_time(ns):
    """Formats nanoseconds with a readable unit."""
    if ns >= 1_000_000:
        return f"{ns / 1_000_000:.2f} ms"
    if ns >= 1_000:
        return f"{ns / 1_000:.2f} μs"
    return f"{ns:.1f} ns"


def format_bytes(value):
    """Formats an allocation size."""
    if value is None:
        return "-"
    if value >= 1024 * 1024:
        return f"{value / 1048576:.2f} MB"
    if value >= 1024:
        return f"{value / 1024:.2f} KB"
    return f"{int(value)} B"


def render(title, panels, results, theme, *, colors=COLORS, protobuf_panels=(),
           subtitle="mean time per operation · lower is better",
           footer="Ratios are relative to LuminPack in the same panel. BenchmarkDotNet, same machine and run."):
    """Draws one suite as side-by-side Serialize and Deserialize panels."""
    t = THEMES[theme]
    rows = max(len(entries) for _, entries in panels)
    # Cards for one runtime share a palette. Reserve space for its longest name on every card.
    label_width = max(128, 8 + 7 * max(map(len, colors)))
    bar_space, bar_height, gap = 216, 26, 12
    # The Protobuf comparison has its own scale so a large ratio cannot flatten the other bars.
    if protobuf_panels:
        label_width = max(label_width, 150)
        bar_space = 182
        footer = "Each panel has its own scale. Multipliers compare each time with the first row of that panel."
    panel_width = label_width + bar_space + (124 if protobuf_panels else 96)
    top, width = 78, 40 + panel_width * len(panels) + 30 * (len(panels) - 1)
    second_top = top + rows * (bar_height + gap) + 46
    height = second_top
    if protobuf_panels:
        height += max(len(entries) for _, entries in protobuf_panels) * (bar_height + gap) + 46
    out = [f'<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height}" viewBox="0 0 {width} {height}" '
           'font-family="-apple-system,BlinkMacSystemFont,Segoe UI,Helvetica,Arial,sans-serif">',
           f'<rect x="0.5" y="0.5" width="{width - 1}" height="{height - 1}" rx="10" fill="{t["bg"]}" stroke="{t["border"]}"/>',
           f'<text x="20" y="34" font-size="18" font-weight="600" fill="{t["text"]}">{escape(title)}</text>',
           f'<text x="{width - 20}" y="34" font-size="12" text-anchor="end" fill="{t["muted"]}">{escape(subtitle)}</text>']
    if protobuf_panels:
        out.append(f'<path d="M20 {second_top - 39}H{width - 20}" stroke="{t["border"]}"/>')
    for index, (name, entries) in enumerate([*panels, *protobuf_panels]):
        is_protobuf = index >= len(panels)
        panel_top = second_top if is_protobuf else top
        if protobuf_panels:
            name += " · Protobuf" if is_protobuf else " · Native formats"
        x0 = 20 + (index % len(panels)) * (panel_width + 30)
        values = [results[method]["mean"] for _, method in entries]
        baseline = values[0]
        peak = max(results[method].get("high", results[method]["mean"]) for _, method in entries)
        out.append(f'<text x="{x0}" y="{panel_top - 12}" font-size="14" font-weight="600" fill="{t["text"]}">{name}</text>')
        for row, ((library, method), value) in enumerate(zip(entries, values)):
            y = panel_top + row * (bar_height + gap)
            length = max(3.0, bar_space * value / peak)
            weight = "700" if row == 0 else "400"
            out.append(f'<text x="{x0}" y="{y + bar_height * 0.68:.1f}" font-size="13" font-weight="{weight}" fill="{t["text"]}">{escape(library)}</text>')
            out.append(f'<rect x="{x0 + label_width}" y="{y}" width="{bar_space}" height="{bar_height}" rx="5" fill="{t["grid"]}"/>')
            out.append(f'<rect x="{x0 + label_width}" y="{y}" width="{length:.1f}" height="{bar_height}" rx="5" fill="{colors[library]}"/>')
            spread = results[method]
            if "low" in spread and "high" in spread:
                start, end = (x0 + label_width + bar_space * spread[bound] / peak for bound in ("low", "high"))
                line_y = y + bar_height - 7
                out.append(f'<path d="M{start:.1f} {line_y - 3}v6 m0 -3H{end:.1f} m0 -3v6" '
                           f'fill="none" stroke="{t["text"]}" stroke-opacity="0.8" stroke-width="1.2"/>')
            ratio = results[method].get("ratio", None if row == 0 else value / baseline)
            label = format_time(value) + ("" if ratio is None else f"  ({ratio:.2f}x)")
            out.append(f'<text x="{x0 + label_width + bar_space + 8}" y="{y + bar_height * 0.68:.1f}" font-size="12" font-weight="{weight}" fill="{t["text"]}">{escape(label)}</text>')
    out.append(f'<text x="20" y="{height - 16}" font-size="11" fill="{t["muted"]}">{escape(footer)}</text>')
    out.append('</svg>')
    return "\n".join(out)


def parse_quantity(text, units):
    """Parses a BenchmarkDotNet cell such as '2.029 μs' or '40008 B' into the base unit."""
    text = text.strip().replace(",", "")
    if text in ("", "-", "NA", "?"):
        return None
    number, _, unit = text.partition(" ")
    return float(number) * units.get(unit, 1.0)


def read_markdown(path, results, selected_job=None):
    """Reads the measured (non-Dry) rows of a '*-report-github.md' file."""
    suite = os.path.basename(path).split("-report")[0].split(".")[-1]
    header = None
    report_job = None
    seen = set()
    with open(path, encoding="utf-8") as stream:
        for line in stream:
            if line.startswith("Job="):
                report_job = line.split()[0].removeprefix("Job=")
            if not line.startswith("|"):
                continue
            cells = [cell.strip() for cell in line.strip().strip("|").split("|")]
            if header is None:
                header = cells
                continue
            if set(cells[0]) <= {"-", ":", " "} or not cells[0]:
                continue
            row = dict(zip(header, cells))
            if row.get("Job") == "Dry":
                continue
            if selected_job and row.get("Job", report_job) != selected_job:
                continue
            key = suite + "." + row["Method"]
            if key in seen:
                raise ValueError("Multiple jobs for " + key + "; select one with --job")
            seen.add(key)
            results[key] = {
                "mean": parse_quantity(row["Mean"], {"ns": 1.0, "μs": 1e3, "us": 1e3, "ms": 1e6, "s": 1e9}),
                "allocated": parse_quantity(row.get("Allocated", "-"), {"B": 1.0, "KB": 1024.0, "MB": 1048576.0}),
            }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source")
    parser.add_argument("target")
    parser.add_argument("reports", nargs="*")
    parser.add_argument("--job", help="Select one JIT job, such as TieredPGO or FullOpts")
    args = parser.parse_args()
    source, target = args.source, args.target
    results, environment = {}, None
    # Markdown reports may be given as files or found in a directory; JSON reports are read from a directory.
    markdown = args.reports or glob.glob(os.path.join(source, "**", "*-report-github.md"), recursive=True)
    for path in markdown:
        read_markdown(path, results, args.job)
    reports = glob.glob(os.path.join(source, "**", "*-report*.json"), recursive=True) if not args.reports else []
    if not results and not reports:
        raise SystemExit("No BenchmarkDotNet report found under " + source)
    for path in reports:
        with open(path, encoding="utf-8") as stream:
            report = json.load(stream)
        environment = environment or report.get("HostEnvironmentInfo")
        seen = set()
        for benchmark in report.get("Benchmarks", []):
            statistics = benchmark.get("Statistics") or {}
            if "Mean" not in statistics:
                continue
            job = benchmark.get("DisplayInfo", "").partition(": ")[2].partition("(")[0]
            if args.job and job != args.job:
                continue
            key = benchmark["Type"].split(".")[-1] + "." + benchmark["Method"]
            if key in seen:
                raise ValueError("Multiple jobs for " + key + "; select one with --job")
            seen.add(key)
            results[key] = {"mean": statistics["Mean"], "error": statistics.get("StandardError"),
                            "allocated": (benchmark.get("Memory") or {}).get("BytesAllocatedPerOperation")}
    if not results:
        raise SystemExit("No completed benchmark results match the selected job")
    os.makedirs(target, exist_ok=True)
    summary = {"environment": environment, "job": args.job, "suites": {}}
    for suite, (title, panels) in SUITES.items():
        # Historical reports predate the pair. Never silently drop a partially measured comparison.
        protobuf_panels = []
        if suite != "JsonBenchmark" and any(
                key.startswith(suite + "." + prefix) for _, prefix in PROTOBUF for key in results):
            protobuf_panels = binary_panels(PROTOBUF)
        methods = [method for _, entries in panels + protobuf_panels for _, method in entries]
        scoped = {method: results[suite + "." + method] for method in methods if suite + "." + method in results}
        if len(scoped) != len(methods):
            print("skipping incomplete suite", suite)
            continue
        for theme in THEMES:
            with open(os.path.join(target, f"{suite}-{theme}.svg"), "w", encoding="utf-8") as stream:
                stream.write(render(title, panels, scoped, theme, protobuf_panels=protobuf_panels))
        operations = summary["suites"][suite] = {}
        for name, entries in panels + protobuf_panels:
            baseline, first_method = entries[0]
            for library, method in entries:
                row = scoped[method]
                operations.setdefault(name, []).append({
                    "library": library, "mean": format_time(row["mean"]), "baseline": baseline,
                    "ratio": round(row["mean"] / scoped[first_method]["mean"], 2),
                    "allocated": format_bytes(row["allocated"])})
    with open(os.path.join(target, "summary.json"), "w", encoding="utf-8") as stream:
        json.dump(summary, stream, indent=2, ensure_ascii=False)
    print("wrote charts for", ", ".join(summary["suites"]))


if __name__ == "__main__":
    main()
