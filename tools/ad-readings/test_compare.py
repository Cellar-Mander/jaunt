"""Tests for compare.py's freezing and diffing: python3 -m unittest discover -s tools/ad-readings"""

import gzip
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

import compare


def snapshot(path: Path, entries: list[tuple[str, str, str, str]]) -> None:
    """An xivpf snapshot: (category, text, world, created_at) per listing."""
    data = [{"created_at": c, "listing": {"category": cat, "description": {"en": t}, "created_world": {"name": w}}} for cat, t, w, c in entries]
    with gzip.open(path, "wt", encoding="utf-8") as f:
        json.dump(data, f)


def reading(key: str, **fields: str) -> dict:
    return {"key": key, "title": "", "addresses": "", "times": "", "tags": "", **fields}


class CaptureFiles(unittest.TestCase):
    def test_skips_snapshots_still_being_written_and_empty_files(self):
        with tempfile.TemporaryDirectory() as d:
            root = Path(d)
            snapshot(root / "20261201T000000Z.json.gz", [])
            (root / "20261201T001000Z.json.gz.part").write_bytes(b"partial")
            (root / "listings-1.jsonl").write_text("")
            (root / "listings-2.jsonl").write_text("{}\n")
            names = [p.name for p in compare.capture_files([root, root / "missing"])]
        self.assertEqual(["20261201T000000Z.json.gz", "listings-2.jsonl"], names)


class NoCaptures(unittest.TestCase):
    def test_names_the_folders_it_searched_and_fails(self):
        with tempfile.TemporaryDirectory() as empty:
            run = subprocess.run([sys.executable, str(Path(compare.__file__)), "--captures", empty, "--captures", f"{empty}/missing"],
                                 cwd=Path(compare.__file__).parent, capture_output=True, text=True, check=False)
        self.assertEqual(1, run.returncode)
        self.assertIn("No captured ads found", run.stderr)
        self.assertIn(empty, run.stderr)
        self.assertIn(f"{empty}/missing", run.stderr)


class ReadCapture(unittest.TestCase):
    def test_keeps_only_the_none_category_from_both_formats(self):
        with tempfile.TemporaryDirectory() as d:
            root = Path(d)
            snapshot(root / "a.json.gz", [("None", "Club Noir", "Siren", "t1"), ("HighEndDuty", "FRU prog", "Siren", "t1")])
            (root / "b.jsonl").write_text(
                json.dumps({"category": "None", "description": "Cafe", "worldName": "Lich", "capturedAt": "t2"}) + "\n"
                + json.dumps({"category": "DutyRoulette", "description": "x", "worldName": "Lich", "capturedAt": "t2"}) + "\n\n")
            self.assertEqual([("Club Noir", "Siren", "t1")], compare.read_capture(root / "a.json.gz"))
            self.assertEqual([("Cafe", "Lich", "t2")], compare.read_capture(root / "b.jsonl"))

    def test_skips_the_line_the_plugin_is_still_writing(self):
        with tempfile.TemporaryDirectory() as d:
            path = Path(d) / "listings.jsonl"
            path.write_text(json.dumps({"category": "None", "description": "Cafe", "worldName": "Lich", "capturedAt": "t2"}) + "\n"
                            + '{"category":"None","descrip')
            self.assertEqual([("Cafe", "Lich", "t2")], compare.read_capture(path))

    def test_skips_a_line_cut_off_inside_a_character(self):
        with tempfile.TemporaryDirectory() as d:
            path = Path(d) / "listings.jsonl"
            whole = json.dumps({"category": "None", "description": "Cafe", "worldName": "Lich", "capturedAt": "t2"}) + "\n"
            path.write_bytes(whole.encode() + '{"category":"None","description":"ミ'.encode()[:-1])
            self.assertEqual([("Cafe", "Lich", "t2")], compare.read_capture(path))


class Merge(unittest.TestCase):
    def test_one_ad_per_text_and_world_seen_where_first_captured(self):
        ads = compare.merge([[("A", "Siren", "t1"), ("A", "Lich", "t1")], [("A", "Siren", "t2"), ("B", "Siren", "t2")]])
        self.assertEqual([("A", "Siren", "t1"), ("A", "Lich", "t1"), ("B", "Siren", "t2")], [(a["text"], a["world"], a["seen"]) for a in ads])

    def test_the_same_text_on_another_world_is_another_ad(self):
        self.assertNotEqual(compare.key_of("A", "Siren"), compare.key_of("A", "Lich"))

class Differences(unittest.TestCase):
    def setUp(self):
        self.ads = [
            {"key": "1", "text": "A", "world": "Siren"},
            {"key": "2", "text": "A", "world": "Lich"},
            {"key": "3", "text": "B", "world": "Siren"},
        ]

    def test_names_each_changed_field_once_per_text_and_change_with_its_worlds(self):
        base = {"1": reading("1", title="A"), "2": reading("2", title="A"), "3": reading("3", times="Now")}
        branch = {"1": reading("1", title="Club"), "2": reading("2", title="Club"), "3": reading("3", times="Now")}
        diffs = compare.differences(self.ads, base, branch)
        self.assertEqual([{"text": "A", "worlds": ["Lich", "Siren"], "main": "A", "branch": "Club"}], diffs["title"])
        self.assertEqual([], diffs["times"])
        self.assertEqual([], diffs["addresses"])

    def test_keeps_apart_worlds_whose_change_differs(self):
        base = {k: reading(k) for k in "123"}
        branch = {"1": reading("1", addresses="Siren Mist 5 12"), "2": reading("2", addresses="Lich Mist 5 12"), "3": reading("3")}
        diffs = compare.differences(self.ads, base, branch)
        self.assertEqual([["Siren"], ["Lich"]], [d["worlds"] for d in diffs["addresses"]])

    def test_counts_texts_not_worlds_or_changes_in_the_report(self):
        base = {k: reading(k) for k in "123"}
        branch = {"1": reading("1", tags="Nsfw"), "2": reading("2", tags="Cafe"), "3": reading("3", tags="Bar")}
        text = compare.report(compare.differences(self.ads, base, branch), texts=2, limit=1)
        self.assertIn("tags 2 of 2", text)
        self.assertIn("## tags (2 texts)", text)
        self.assertIn("title 0 of 2", text)

    def test_prints_only_the_limit_and_counts_the_rest(self):
        base = {k: reading(k) for k in "123"}
        branch = {"1": reading("1", tags="Nsfw"), "2": reading("2", tags="Cafe"), "3": reading("3", tags="Bar")}
        text = compare.report(compare.differences(self.ads, base, branch), texts=2, limit=1)
        self.assertIn("branch: Nsfw", text)
        self.assertNotIn("branch: Cafe", text)
        self.assertNotIn("branch: Bar", text)
        self.assertIn("… and 2 more", text)


if __name__ == "__main__":
    unittest.main()
