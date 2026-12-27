#!/usr/bin/env python3
"""List the captured Party Finder ads that Jaunt.Core's parsers read differently on this checkout than on main.

Every capture is first read into one frozen ads file, which both sides read, so snapshots that land
while it runs are in neither. The harness (AdReadings.csproj) is built twice from this checkout's
source: against the base's Jaunt.Core, in a temporary worktree, and against this checkout's, with its
uncommitted edits. Builds go through run-guard when it is installed.

Usage: python3 tools/ad-readings/compare.py [--base REF] [--captures DIR ...] [--limit N] [--keep]
"""

from __future__ import annotations

import argparse
import gzip
import hashlib
import json
import shutil
import subprocess
import sys
import tempfile
import time
from collections import defaultdict
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

FIELDS = ("title", "addresses", "times", "tags")
HARNESS = Path("tools/ad-readings")


def git(*args: str, cwd: Path | None = None) -> str:
    return subprocess.run(["git", *args], cwd=cwd, check=True, capture_output=True, text=True).stdout.strip()


def default_capture_dirs(main_checkout: Path) -> list[Path]:
    """The xivpf snapshots the spike poller writes in the main checkout, and the plugin's dev-build capture."""
    return [
        main_checkout / "spikes" / "pf-vs-venues" / "captures" / "pf",
        Path.home() / ".xlcore" / "pluginConfigs" / "Jaunt" / "pf-capture",
    ]


def capture_files(dirs: list[Path]) -> list[Path]:
    """The capture files there are now, oldest name first; a snapshot still being written (.part) is skipped."""
    files: list[Path] = []
    for d in dirs:
        if d.is_dir():
            files += sorted(p for p in d.iterdir() if p.name.endswith((".json.gz", ".jsonl")) and p.stat().st_size > 0)
    return files


def read_capture(path: Path) -> list[tuple[str, str | None, str]]:
    """(text, world, seen) for each ad in the None category: an xivpf snapshot or a plugin capture's lines."""
    ads = []
    if path.name.endswith(".json.gz"):
        with gzip.open(path, "rt", encoding="utf-8") as f:
            for entry in json.load(f):
                listing = entry.get("listing") or {}
                if listing.get("category") != "None":
                    continue
                world = (listing.get("created_world") or {}).get("name")
                ads.append((listing["description"]["en"], world, entry["created_at"]))
    else:
        # errors="replace": a line cut mid-character then fails to parse, and is skipped below
        with open(path, encoding="utf-8", errors="replace") as f:
            for line in f:
                if not line.strip():
                    continue
                try:
                    o = json.loads(line)
                except json.JSONDecodeError:
                    # The line the plugin is still writing, when it captures while this runs
                    continue
                if o.get("category") == "None":
                    ads.append((o["description"], o.get("worldName"), o["capturedAt"]))
    return ads


def key_of(text: str, world: str | None) -> str:
    return hashlib.sha1(f"{world}\n{text}".encode()).hexdigest()[:16]


def merge(captures: list[list[tuple[str, str | None, str]]]) -> list[dict]:
    """One ad per text and world, seen first where it was first captured (captures in file order)."""
    ads: dict[str, dict] = {}
    for capture in captures:
        for text, world, seen in capture:
            k = key_of(text, world)
            if k not in ads:
                ads[k] = {"key": k, "text": text, "world": world, "seen": seen}
    return list(ads.values())


def freeze(files: list[Path], out: Path) -> list[dict]:
    with ProcessPoolExecutor() as pool:
        ads = merge(list(pool.map(read_capture, files, chunksize=32)))
    with open(out, "w", encoding="utf-8") as f:
        for ad in ads:
            f.write(json.dumps(ad, ensure_ascii=False) + "\n")
    return ads


def guarded(cmd: list[str], cwd: Path) -> list[str]:
    """The command through run-guard's queue when it is installed, as every build here must."""
    return ["run-guard", "--cwd", str(cwd), "--", *cmd] if shutil.which("run-guard") else cmd


def build_and_read(checkout: Path, out_dir: Path, ads: Path, readings: Path) -> None:
    project = checkout / HARNESS / "AdReadings.csproj"
    subprocess.run(guarded(["dotnet", "build", str(project), "-c", "Release", "-v", "q", "-o", str(out_dir)], checkout), cwd=checkout, check=True)
    subprocess.run(["dotnet", str(out_dir / "AdReadings.dll"), str(ads), str(readings)], cwd=checkout, check=True)


def load(path: Path) -> dict[str, dict]:
    with open(path, encoding="utf-8") as f:
        return {r["key"]: r for r in map(json.loads, f)}


def differences(ads: list[dict], base: dict[str, dict], branch: dict[str, dict]) -> dict[str, list[dict]]:
    """For each field, the ads whose reading changed, one entry per text and change with the worlds it holds for."""
    grouped: dict[str, dict[tuple[str, str, str], list[str]]] = {f: defaultdict(list) for f in FIELDS}
    for ad in ads:
        old, new = base[ad["key"]], branch[ad["key"]]
        for field in FIELDS:
            if old[field] != new[field]:
                grouped[field][(ad["text"], old[field], new[field])].append(ad["world"] or "?")
    return {
        field: [{"text": t, "worlds": sorted(set(w)), "main": o, "branch": n} for (t, o, n), w in changes.items()]
        for field, changes in grouped.items()
    }


def indent(text: str, prefix: str) -> str:
    return ("\n" + prefix).join(text.split("\n")) if text else "(none)"


def report(diffs: dict[str, list[dict]], texts: int, limit: int) -> str:
    lines = []
    changed = {f: len({d["text"] for d in diffs[f]}) for f in FIELDS}
    lines.append("Texts read differently: " + ", ".join(f"{f} {changed[f]} of {texts}" for f in FIELDS))
    for field in FIELDS:
        if not diffs[field]:
            continue
        lines.append(f"\n## {field} ({changed[field]} texts)")
        for d in diffs[field][:limit]:
            lines.append(f"\n{', '.join(d['worlds'])}: {indent(d['text'], '  ')}")
            lines.append(f"  main:   {indent(d['main'], '          ')}")
            lines.append(f"  branch: {indent(d['branch'], '          ')}")
        if len(diffs[field]) > limit:
            lines.append(f"\n… and {len(diffs[field]) - limit} more (see the JSON file)")
    return "\n".join(lines)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--base", help="the commit to read as main (default: the merge-base with origin/main)")
    parser.add_argument("--captures", action="append", type=Path, help="a folder of captures (repeatable; default: the spike poller's and the plugin's)")
    parser.add_argument("--limit", type=int, default=20, help="changed ads to print per field (default 20; all are in the JSON file)")
    parser.add_argument("--keep", action="store_true", help="keep the temporary folder")
    args = parser.parse_args()

    checkout = Path(git("rev-parse", "--show-toplevel"))
    main_checkout = Path(git("rev-parse", "--path-format=absolute", "--git-common-dir", cwd=checkout)).parent
    dirs = args.captures or default_capture_dirs(main_checkout)
    files = capture_files(dirs)
    if not files:
        print("No captured ads found. Looked in:\n" + "\n".join(f"  {d}" for d in dirs)
              + "\nRun the spike poller (spikes/pf-vs-venues/poll.sh) or the plugin's capture, or pass --captures DIR.", file=sys.stderr)
        return 1

    base_ref = args.base or git("merge-base", "HEAD", "origin/main", cwd=checkout)
    base_sha = git("rev-parse", "--short", base_ref, cwd=checkout)
    tmp = Path(tempfile.mkdtemp(prefix="jaunt-ad-readings-"))
    base_tree = tmp / "base"
    try:
        ads_file = tmp / "ads.jsonl"
        ads = freeze(files, ads_file)
        texts = len({a["text"] for a in ads})
        print(f"Froze {len(ads)} ads ({texts} texts) from {len(files)} capture files", flush=True)

        git("worktree", "add", "--detach", str(base_tree), base_ref, cwd=checkout)
        # The base reads ads with this checkout's harness, so it needs only the public API it uses
        shutil.rmtree(base_tree / HARNESS, ignore_errors=True)
        shutil.copytree(checkout / HARNESS, base_tree / HARNESS, ignore=shutil.ignore_patterns("bin", "obj"))
        shutil.copy2(checkout / "Jaunt.Core.Tests" / "TestGazetteer.cs", base_tree / "Jaunt.Core.Tests" / "TestGazetteer.cs")

        build_and_read(base_tree, tmp / "out-base", ads_file, tmp / "base.jsonl")
        build_and_read(checkout, tmp / "out-branch", ads_file, tmp / "branch.jsonl")

        diffs = differences(ads, load(tmp / "base.jsonl"), load(tmp / "branch.jsonl"))
        result = Path(tempfile.gettempdir()) / f"jaunt-ad-readings-{time.strftime('%Y%m%d-%H%M%S')}.json"
        result.write_text(json.dumps({"base": base_sha, "ads": len(ads), "texts": texts, "differences": diffs}, ensure_ascii=False, indent=1), encoding="utf-8")
        print(f"\nBase {base_sha} ({'merge-base with origin/main' if not args.base else args.base}) against this checkout's working tree\n")
        print(report(diffs, texts, args.limit))
        print(f"\nFull list: {result}")
        return 0
    finally:
        if base_tree.exists():
            subprocess.run(["git", "worktree", "remove", "--force", str(base_tree)], cwd=checkout, check=False)
        if args.keep:
            print(f"Kept {tmp}")
        else:
            shutil.rmtree(tmp, ignore_errors=True)


if __name__ == "__main__":
    sys.exit(main())
