#!/usr/bin/env python3
"""Build /home/exedev/ravendb/speedrun-tests.md: prose from template.md, tables and line links computed here."""
import json, re, sys, os

WS = "/home/exedev/ravendb"
W = "antithesis/test/workload"
MAIN = "antithesis/test/v1/main"
amap = json.load(open(f"{WS}/antithesis/scratchbook/assertion-map.json"))
TYPES = {"always": "Always", "sometimes": "Sometimes", "unreachable": "Unreachable", "reachable": "Reachable",
         "alwaysorunreachable": "AlwaysOrUnreachable"}
used = {}


def lines(f):
    return open(f"{WS}/{W}/{f}", encoding="utf-8").read().split("\n")


def assert_line(f, msg):
    ls = lines(f)
    hits = [i for i, l in enumerate(ls) if f'"{msg}"' in l]
    if len(hits) != 1:
        sys.exit(f"{f}: {msg!r}: {len(hits)} hits")
    i = hits[0]
    for j in range(i, max(i - 4, -1), -1):
        if "Assert." in ls[j]:
            return j + 1
    sys.exit(f"no Assert. near {f}:{i+1}")


def class_line(f, cls):
    ls = lines(f)
    i = next(i for i, l in enumerate(ls) if re.match(rf"public (static|sealed) class {cls}\b", l))
    while i > 0 and ls[i - 1].startswith("///"):
        i -= 1
    return i + 1


def glink(n):
    return f"[Guarantee {n}](speedrun-report.md#guarantee-{n})"


def row(msg, f, madeby=None, extra=None):
    if extra:  # not in the assertion map (setup)
        typ, g = extra
    else:
        v = amap[msg]
        if msg in used:
            sys.exit(f"used twice: {msg}")
        used[msg] = True
        if not v["file"].endswith("/" + f):
            sys.exit(f"file mismatch {msg}: {v['file']} vs {f}")
        typ = TYPES[v["type"].lower()]
        g = glink(int(v["guarantee"].split("-")[1]))
    ln = assert_line(f, msg)
    cells = [f"`{typ}`", msg, g]
    if madeby is not None:
        cells.append(madeby)
    cells.append(f"[{f} line {ln}]({W}/{f}#L{ln})")
    return "| " + " | ".join(cells) + " |"


def table(f, items, pair=None):
    """items: list of (msg, madeby or None); pair: True to add a 'Made by' column."""
    head = ["Type", "Assertion", "Guarantee"] + (["Made by"] if pair else []) + ["Where"]
    out = ["| " + " | ".join(head) + " |", "|" + "---|" * len(head)]
    for it in items:
        msg, mb = it if isinstance(it, tuple) else (it, None)
        out.append(row(msg, f, mb if pair else None))
    return "\n".join(out)


def code(f, cls):
    return f"[`{cls}` in {f}]({W}/{f}#L{class_line(f, cls)})"


def sh(name):
    return f"[{name}.sh]({MAIN}/{name}.sh)"


def L(f, needle, nth=0):
    """Link to the first line in a workload file containing needle."""
    ls = lines(f)
    hits = [i for i, l in enumerate(ls) if needle in l]
    return f"{W}/{f}#L{hits[nth] + 1}"


ctx = {"glink": glink, "table": table, "code": code, "sh": sh, "L": L, "W": W, "MAIN": MAIN,
       "row": row}

tpl = open(os.path.join(os.path.dirname(__file__), "template.md"), encoding="utf-8").read()


def expand(m):
    return str(eval(m.group(1), ctx))


out = re.sub(r"\{\{(.+?)\}\}", expand, tpl, flags=re.S)
open(f"{WS}/speedrun-tests.md", "w", encoding="utf-8").write(out)
missing = [m for m in amap if m not in used]
print(f"assertions in map: {len(amap)}, used: {len(used)}, missing: {missing}")
