"""Compares the editor's reader of conversation files with the port's own (u9mods check): the originals, and copies with
one random mistake each. Both must take or refuse the same files. talk_compare.py GAME U9MODS WORK [copies of each] [seed]"""
import os
import random
import re
import shutil
import subprocess
import sys
from pathlib import Path

CLI = Path(__file__).resolve().parents[3] / "src/U9Editor.Cli/bin/Debug/net10.0/u9.dll"


def spoil(text, r):
    """One mistake somewhere: a sign, a word or a line gone, doubled or changed."""
    lines = text.split("\n")
    n = r.choice([i for i, l in enumerate(lines) if l.strip() and not l.strip().startswith("#")])
    l = lines[n]
    words = list(re.finditer(r"\S+", l))
    w = r.choice(words)
    kind = r.randrange(9)
    if kind == 0:
        i = r.randrange(len(l)); lines[n] = l[:i] + l[i + 1:]
    elif kind == 1:
        lines[n] = l[:w.start()] + l[w.end():]
    elif kind == 2:
        del lines[n]
    elif kind == 3:
        lines.insert(n, l)
    elif kind == 4:
        lines[n] = " " * r.choice([1, 2, 4, 8]) + l
    elif kind == 5:
        lines[n] = l[min(r.choice([1, 2, 4, 8]), len(l) - len(l.lstrip())):]
    elif kind == 6:
        lines[n] = re.sub(r"\d+", lambda m: str(r.choice([0, 1, 255, 1023, 1024, 65536, int(m[0]) + 1])), l, count=1)
    elif kind == 7:
        i = r.randrange(len(l) + 1); lines[n] = l[:i] + r.choice(list('"[]()->=:,#\\+x7')) + l[i:]
    else:
        o = r.choice(lines).strip(); lines[n] = l[:len(l) - len(l.lstrip())] + o
    return "\n".join(lines)


def main():
    game, tool, work = Path(sys.argv[1]), Path(sys.argv[2]).resolve(), Path(sys.argv[3])
    copies, seed = int(sys.argv[4]) if len(sys.argv) > 4 else 10, int(sys.argv[5]) if len(sys.argv) > 5 else 1
    shutil.rmtree(work / "talks", ignore_errors=True)
    work = work / "talks"
    (work / "static").mkdir(parents=True)
    shutil.copy(next(f for f in game.iterdir() if f.name.lower() == "u9.exe"), work / "u9.exe")
    for f in (game / "static").iterdir():
        if f.name.lower() == "typename.flx":
            shutil.copy(f, work / "static/TYPENAME.FLX")
    subprocess.run([tool, "extract"], cwd=work, check=True, capture_output=True)
    d = work / "mods/m/dialogue"
    d.mkdir(parents=True)
    r = random.Random(seed)
    total = 0
    for f in sorted((work / "mods/extracted/dialogue").glob("*.txt")):
        if f.name == "names.txt":
            continue
        text = f.read_text()
        for i in range(copies + 1):
            (d / f"{f.stem}-{i}.txt").write_text(spoil(text, r) if i else text)
            total += 1
    said = subprocess.run([tool, "check"], cwd=work, capture_output=True, text=True, errors="replace")
    port = {}
    for l in (said.stderr + said.stdout).splitlines():
        m = re.match(r"mods/m/dialogue/(.+?\.txt):(?:(\d+):)? ?(.*)", l)
        if m and "is replaced by ?" not in l:
            port.setdefault(m[1], (int(m[2] or 0), m[3]))
    out = subprocess.run(["dotnet", str(CLI), "conversation", *map(str, sorted(d.glob("*.txt")))], capture_output=True, text=True).stdout
    ours = {}
    for l in out.splitlines():
        m = re.match(r"(.+?\.txt):(\d+): (.*)", l)
        if m and not m[3].startswith("warning"):
            ours.setdefault(m[1], []).append((int(m[2]), m[3]))
    known = {n for n, (_, what) in port.items() if "is not the address of a conversation" in what}     # only the port can know
    wrong = 0
    for n in sorted(set(port) | set(ours)):
        if n in known:
            continue
        if n in port and n in ours and "program ADDRESS" in port[n][1]:
            continue                                        # which line is to blame is a matter of taste
        if (n in port) != (n in ours) or port[n][0] not in [x[0] for x in ours[n]]:
            wrong += 1
            if wrong <= 25:
                print(f"{n}\n   port: {port.get(n)}\n   ours: {ours.get(n)}")
    bad = [n for n in port if n.endswith("-0.txt")]
    print(f"{total} files, {len(port)} refused by the port, {len(ours)} by the editor, {len(bad)} originals refused; {wrong} differ")
    return wrong > 0 or bad != []


if __name__ == "__main__":
    sys.exit(main())
