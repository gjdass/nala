"""Render a bounded GitHub summary without copying TRX display names or logs."""
import re
import sys
import xml.etree.ElementTree as ET
from collections import defaultdict
from pathlib import Path

PHASES = ("PostgreSQL startup", "PostgreSQL teardown", "Template setup", "Database creation",
          "Migration SQL", "API startup")


def report(trx, phases, wall_ms):
    lines = ["## API test timings", ""]
    try:
        root = ET.fromstring(trx)
    except ET.ParseError:
        return "## API test timings\n\nIncomplete report (missing or unreadable TRX)."

    methods = {}
    for test in root.findall("./{*}TestDefinitions/{*}UnitTest"):
        method = test.find("{*}TestMethod")
        if method is None:
            continue
        fixture = method.get("className", "").removeprefix("Nala.Tests.")
        name = method.get("name", "").split("(")[0]
        if re.fullmatch(r"(?:\w+\.)*\w+Tests", fixture) and re.fullmatch(r"\w+", name):
            methods[test.get("id")] = (fixture, name)

    cases = []
    groups = defaultdict(list)
    areas = defaultdict(list)
    results = root.findall("./{*}Results/{*}UnitTestResult")
    for result in results:
        duration = result.get("duration", "")
        if not re.fullmatch(r"\d+:\d\d:\d\d(?:\.\d+)?", duration):
            continue
        hours, minutes, seconds = duration.split(":")
        elapsed = int(hours) * 3600 + int(minutes) * 60 + float(seconds)
        fixture, name = methods.get(result.get("testId"), ("Unknown", "Unknown"))
        cases.append((elapsed, fixture, name))
        groups[fixture].append(elapsed)
        area = fixture.split(".")[0] if "." in fixture else "Other"
        areas[area].append(elapsed)

    timings = {}
    for line in phases.splitlines():
        fields = line.split("\t")
        if len(fields) == 3 and fields[0] in PHASES and all(f.isdecimal() for f in fields[1:]):
            timings[fields[0]] = (int(fields[1]), int(fields[2]) / 1000)

    summary = root.find("{*}ResultSummary")
    counters = root.find("./{*}ResultSummary/{*}Counters")
    if (not cases or len(results) != len(cases) or "Unknown" in groups or wall_ms is None
            or summary is None or summary.get("outcome") not in ("Completed", "Passed", "Failed")
            or counters is None or counters.get("total") != str(len(cases))
            or counters.get("executed") != str(len(cases)) or len(timings) != len(PHASES)):
        lines.extend(["**Incomplete** — some results, identifiers or timings are missing.", ""])

    total = sum(t for t, _, _ in cases)
    lines.extend(["Measure | Seconds", "--- | ---:", f"Case sum | {total:.3f}"])
    if wall_ms is not None:
        lines.append(f"Wall | {wall_ms / 1000:.3f}")
        lines.append(f"Outside cases | {wall_ms / 1000 - total:.3f}")
    lines.extend(["", "Outside cases is wall minus case sum. Overlap can make it negative.",
                  "", "Phase | Count | Seconds", "--- | ---: | ---:"])
    for phase in PHASES:
        if phase in timings:
            count, elapsed = timings[phase]
            lines.append(f"{phase} | {count} | {elapsed:.3f}")
    lines.extend(["", "Phases overlap cases and each other. API startup and template setup include their EF work. "
                  "Migration SQL excludes database creation and client-side work."])
    for title, data in (("Area", areas), ("Slowest fixtures", groups)):
        lines.extend(["", f"{title} | Cases | Seconds", "--- | ---: | ---:"])
        for key, values in sorted(data.items(), key=lambda item: -sum(item[1]))[:10]:
            lines.append(f"{key} | {len(values)} | {sum(values):.3f}")
    lines.extend(["", "Slowest cases (arguments omitted) | Seconds", "--- | ---:"])
    for elapsed, fixture, name in sorted(cases, reverse=True)[:10]:
        lines.append(f"{fixture}.{name} | {elapsed:.3f}")
    return "\n".join(lines)


if __name__ == "__main__":
    directory = Path(sys.argv[1])

    def read(name):
        path = directory / name
        return path.read_text(encoding="utf-8-sig", errors="replace") if path.exists() else ""

    wall = read("wall").strip()
    print(report(read("tests.trx"), read("phases.tsv"), int(wall) if wall.isdecimal() else None))
