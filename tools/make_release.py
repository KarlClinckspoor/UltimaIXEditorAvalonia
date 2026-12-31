#!/usr/bin/env python3
"""Makes the packages of a release: the editor, the mod manager and both command line tools, for Windows x64 and Linux x64,
with .NET inside, so nothing has to be installed.

  python3 tools/make_release.py OUT [--only linux-x64|win-x64]

OUT is a folder outside the repository (the editor would find the repository's gamedata/ from inside). It gets, for the
version in Directory.Build.props,

  u9-editor-VERSION-linux-x64.tar.gz, u9-editor-VERSION-win-x64.zip, SHA256SUMS

and beside them the folders they were packed from. Each package is looked through before it is packed: a game file, a
part of the clang build or a path of this computer in it stops everything. Nothing is uploaded.
Needs the .NET 10 SDK; the first run downloads .NET's runtime for both systems.
"""
import argparse
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import tarfile
import zipfile
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent
PROJECTS = ["U9Editor.App", "U9ModManager", "U9Editor.Cli", "U9ModManager.Cli"]
PROGRAMS = ["U9Editor", "U9ModManager", "u9", "u9mod"]
PAPERS = ["LICENSE", "THIRD-PARTY-NOTICES.md", "docs/MANUAL.md", "docs/licences/inter-font.txt"]
# what belongs to the game, to the clang build, or to a mod of somebody's
FORBIDDEN = re.compile(r"(?i)(^|/)(u9(_clang|-mod)?\.exe|u9_clang.*|u9linux|u9mods.*|glide2x\.dll|u9patch.*|ultima9-clang.*|goggame.*|.*\.(flx|sav|dat|kmp|orig|patch|u9mod|pdb)|(terrain|fixed|nonfixed|texture8|texture16)\.\d+)$")
ALLOWED = {"u9.exe"}        # the command line tool of the editor has the name of the game's program: told apart below
README = """U9 Editor {version}
{line}

A map editor for Ultima IX: Ascension. You need your own copy of the game (the GOG release works).

Start {editor}. The first time, it looks for your game and offers to make a copy of it to work on.
The manual is in the program (F1) and in MANUAL.md here.

  {editor:<20} the editor
  {manager:<20} the mod manager: installs mods and puts the original game back
  {cli:<20} the editor on the command line
  {modcli:<20} the mod manager on the command line

Nothing has to be installed; .NET is inside. The programs need OpenGL 3.3 (or OpenGL ES 3.0).
{note}
Source and news: https://github.com/KarlClinckspoor/UltimaIXEditorAvalonia
Fan project, not affiliated with or endorsed by Electronic Arts or Origin Systems. No game files are included.
"""


def fail(message):
    sys.exit("make_release: " + message)


def nuget():
    return Path(os.environ.get("NUGET_PACKAGES") or Path.home() / ".nuget/packages")


def publish(rid, to):
    for p in PROJECTS:
        # the paths of this computer are taken out of the programs; of the symbols only what a report of an error needs stays inside
        r = subprocess.run(["dotnet", "publish", REPO / "src" / p, "-c", "Release", "-r", rid, "--self-contained", "true", "-o", to, "-v", "q", "--nologo",
                            f"-p:PathMap={REPO}=/u9editor", "-p:DebugType=embedded", "-p:ContinuousIntegrationBuild=true", "-p:SatelliteResourceLanguages=en"],
                           capture_output=True, text=True)
        if r.returncode:
            fail(f"{p} for {rid}:\n{r.stdout[-3000:]}{r.stderr[-2000:]}")
    for f in to.glob("*.pdb"):
        f.unlink()


def papers(rid, version, to):
    windows = rid.startswith("win")
    for p in PAPERS:
        shutil.copyfile(REPO / p, to / Path(p).name)
    # .NET's own licences: from the runtime that was packed
    for pack in sorted(nuget().glob(f"microsoft.netcore.app.runtime.{rid}/*"), key=lambda d: [int(n) for n in re.findall(r"\d+", d.name)])[-1:]:
        for name in ("LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"):
            for f in pack.iterdir():
                if f.name.upper() == name:
                    shutil.copyfile(f, to / ("DOTNET-" + name))
    if not (to / "DOTNET-LICENSE.TXT").exists():
        fail(f"the licence of .NET for {rid} was not found in {nuget()}")
    # and those the libraries bring
    (to / "licences").mkdir()
    (to / "inter-font.txt").rename(to / "licences/inter-font.txt")
    libraries = {name for f in to.glob("*.deps.json") for name, l in json.loads(f.read_text(encoding="utf-8-sig"))["libraries"].items() if l["type"] == "package"}
    for name in sorted(libraries):
        for f in sorted((nuget() / name.lower()).glob("*")):
            if re.match(r"(?i)(license|third-party-notices)", f.name):
                shutil.copyfile(f, to / "licences" / f"{name.split('/')[0]}-{f.stem}.txt")
    e = ".exe" if windows else ""
    note = ("The programs are not signed, so Windows may warn about them. This package was tried in Wine, not yet on real Windows."
            if windows else "Unpack it with its folder and start ./U9Editor there.")
    text = README.format(version=version, line="=" * (10 + len(version)), editor=PROGRAMS[0] + e, manager=PROGRAMS[1] + e, cli=PROGRAMS[2] + e, modcli=PROGRAMS[3] + e, note=note)
    (to / "README.txt").write_text(text, newline="\r\n" if windows else "\n", encoding="utf-8")


def look_through(rid, folder):
    """Nothing of the game, nothing of the clang build, nothing about this computer."""
    needles = [str(Path.home()).encode(), str(REPO).encode()]
    needles += [n.decode().encode("utf-16-le") for n in needles]
    for f in sorted(p for p in folder.rglob("*") if p.is_file()):
        name = f.relative_to(folder).as_posix()
        data = f.read_bytes()
        if FORBIDDEN.search(name):
            ours = name in ALLOWED and rid.startswith("win") and "u9.dll".encode() in data and len(data) < 1_000_000      # .NET's starter for u9.dll
            if not ours:
                fail(f"{name} must not be in a package")
        for n in needles:
            if n in data:
                fail(f"{name} names a folder of this computer ({n[:60]})")
    for p in PROGRAMS:
        if not (folder / (p + (".exe" if rid.startswith("win") else ""))).is_file():
            fail(f"{p} is missing")


def pack(rid, folder, out):
    files = sorted(p for p in folder.rglob("*") if p.is_file())
    if rid.startswith("win"):
        to = out / (folder.name + ".zip")
        with zipfile.ZipFile(to, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
            for f in files:
                z.write(f, f"{folder.name}/{f.relative_to(folder).as_posix()}")
    else:
        to = out / (folder.name + ".tar.gz")

        def plain(i):       # no user's name or number
            i.uid = i.gid = 0
            i.uname = i.gname = ""
            i.mode = 0o755 if Path(i.name).name in PROGRAMS + ["createdump"] else 0o644
            return i
        with tarfile.open(to, "w:gz", compresslevel=9) as t:
            for f in files:
                t.add(f, f"{folder.name}/{f.relative_to(folder).as_posix()}", filter=plain)
    return to


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument("out", type=Path)
    a.add_argument("--only", choices=["linux-x64", "win-x64"])
    a = a.parse_args()
    out = a.out.resolve()
    if out == REPO or REPO in out.parents:
        fail("OUT must lie outside the repository")
    out.mkdir(parents=True, exist_ok=True)
    version = re.search(r"<Version>([^<]+)</Version>", (REPO / "Directory.Build.props").read_text(encoding="utf-8")).group(1)
    for rid in [a.only] if a.only else ["linux-x64", "win-x64"]:
        folder = out / f"u9-editor-{version}-{rid}"
        if folder.exists():
            if not (folder / "README.txt").exists():
                fail(f"{folder} is there and was not made by this script")
            shutil.rmtree(folder)
        folder.mkdir()
        publish(rid, folder)
        papers(rid, version, folder)
        look_through(rid, folder)
        to = pack(rid, folder, out)
        print(f"{to.name}  {to.stat().st_size / 1e6:.0f} MB")
    with open(out / "SHA256SUMS", "w", encoding="ascii", newline="\n") as f:
        for p in sorted(out.glob(f"u9-editor-{version}-*")):
            if p.is_file():
                f.write(f"{hashlib.sha256(p.read_bytes()).hexdigest()}  {p.name}\n")


if __name__ == "__main__":
    main()
