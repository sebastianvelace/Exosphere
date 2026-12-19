#!/usr/bin/env python3
"""Summarize a Flight15CampaignRunner output directory.

Usage: python3 tools/flight15_campaign_report.py <out-dir> [--events]

Prints per-cell counts (n, physical catches, catches inside every band), the
classification histogram, and with --events the median [p10, p90] centre-of-mass
state in the arm frame at key events per outcome class. The bands themselves are
applied by the C# runner (Flight15CampaignRunner.Classify); this script only reads.
"""
import collections
import csv
import math
import sys


def quantiles(values):
    v = sorted(values)
    n = len(v)
    return "%7.1f[%7.1f,%7.1f]" % (v[n // 2], v[n // 10], v[9 * n // 10])


def main():
    out = sys.argv[1]
    flights = list(csv.DictReader(open(out + "/flights.csv")))
    cells = collections.defaultdict(lambda: [0, 0, 0])
    for f in flights:
        c = cells[(int(f["day"]), int(f["hz"]), f["seed"])]
        c[0] += 1
        c[1] += f["caught"] == "True"
        c[2] += f["classification"] == "catch-all"
    print("day  Hz  seed        n  caught  all   pass(>=95 and all==caught)")
    for (day, hz, seed), (n, caught, ok) in sorted(cells.items()):
        print("%3d %4d %9s %4d %6d %5d   %s" % (day, hz, seed, n, caught, ok,
                                              "PASS" if n == 100 and caught >= 95 and ok == caught else "fail"))
    print("\nclassification:")
    for cls, count in collections.Counter(f["classification"] for f in flights).most_common():
        print("  %5d  %s" % (count, cls))
    if "--events" not in sys.argv:
        return
    events = collections.defaultdict(dict)
    for e in csv.DictReader(open(out + "/events.csv")):
        events[(e["day"], e["seed"], e["hz"], e["index"])][e["event"]] = e
    groups = collections.defaultdict(list)
    for f in flights:
        cls = f["classification"]
        cls = "catch-out" if cls.startswith("catch-out") else cls
        groups[cls].append((f["day"], f["seed"], f["hz"], f["index"]))
    for name in ("alt5400", "alt3000", "ignition", "upright", "t12", "t16", "t17"):
        print("\n== %s  along | across | vAlong | vAcross | clearance  (median [p10,p90])" % name)
        for cls, keys in sorted(groups.items(), key=lambda kv: -len(kv[1])):
            rows = [events[k][name] for k in keys if name in events[k]]
            if len(rows) < 5:
                continue
            print("  %-36s %4d %s %s %s %s %s" % (cls[:36], len(rows), *(quantiles(
                [float(r[key]) for r in rows if math.isfinite(float(r[key]))])
                for key in ("along", "across", "vAlong", "vAcross", "clearance"))))


if __name__ == "__main__":
    main()
