"""Publication must reject ownership collisions and restore partial writes."""

import os
import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from publication import PublicationPlan, workbook_impact, workbook_impact_inputs


class PublicationPlanTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.plan = PublicationPlan((self.root,))

    def test_target_must_have_one_owner_and_stay_inside_root(self):
        path = self.root / "data.json"
        self.plan.add(path, b"{}", "first")
        with self.assertRaisesRegex(ValueError, "duplicate publication target"):
            self.plan.add(path, b"{}", "second")
        with self.assertRaisesRegex(ValueError, "outside owned roots"):
            self.plan.add(self.root.parent / "outside.json", b"{}", "other")

    def test_check_compares_json_semantically(self):
        path = self.root / "data.json"
        path.write_text('{"value": 1}', encoding="utf-8")
        self.plan.add(path, b'{\n  "value": 1\n}', "table")
        self.plan.check()
        self.assertEqual(0, self.plan.apply())
        report = self.plan.report(self.root, (path,))
        self.assertEqual("data.json", report["outputs"][0]["path"])
        self.assertEqual([], report["changes"])

    def test_preview_shows_cooldown_owners_and_gates_without_writing_outputs(self):
        tools = self.root / "tools"
        tools.mkdir()
        (tools / "moba-hero-manifest.json").write_text(json.dumps({"heroes": [
            {"characterId": 10, "acceptanceHeroId": 2}]}), encoding="utf-8")
        (tools / "moba-hero-acceptance-coverage.json").write_text(json.dumps({"heroes": [
            {"heroId": 2, "gate": "registered-gate"}]}), encoding="utf-8")
        target = self.root / "skills.json"
        before = b'[{"Id":4,"CooldownMs":800}]'
        target.write_bytes(before)
        self.plan.add(target, b'[{"Id":4,"CooldownMs":1200}]', "luban-table")
        added = self.root / "skills.bytes"
        self.plan.add(added, b"data", "luban-binary")
        report = self.root / "index.html"
        tables = {"characters": [{"Id": 10, "Name": "<hero>"}], "skills": [{"Id": 4}]}
        edges = [{"source": "characters/10", "target": "skills", "targetId": 4}]
        self.plan.preview(report, self.root, tables, edges, ["bad <flow>"])
        html = report.read_text(encoding="utf-8")
        self.assertIn("CooldownMs</td><td>800</td><td>1200", html)
        self.assertIn("registered-gate", html)
        self.assertIn("&lt;hero&gt;", html)
        self.assertIn("bad &lt;flow&gt;", html)
        self.assertIn("skills.bytes", html)
        self.assertEqual(before, target.read_bytes())
        self.assertFalse(added.exists())

    def test_failed_second_write_restores_first_and_retired_file(self):
        old = self.root / "old.json"
        old.write_bytes(b'{"old": true}')
        retired = self.root / "retired.json"
        retired.write_bytes(b'{"retired": true}')
        added = self.root / "added.json"
        self.plan.add(old, b'{"new": true}', "table")
        self.plan.remove(retired, "retired")
        self.plan.add(added, b'{"added": true}', "table")
        replace = os.replace
        calls = 0

        def fail_once(source, destination):
            nonlocal calls
            calls += 1
            if calls == 2:
                raise OSError("injected failure")
            return replace(source, destination)

        with patch("publication.os.replace", side_effect=fail_once):
            with self.assertRaisesRegex(OSError, "was restored"):
                self.plan.apply()
        self.assertEqual(b'{"old": true}', old.read_bytes())
        self.assertEqual(b'{"retired": true}', retired.read_bytes())
        self.assertFalse(added.exists())
        self.assertFalse(list(self.root.glob(".moba-publish-*")))

    def test_workbook_impact_preserves_evidence_boundaries_and_row_versions(self):
        path = self.root / "search_query_templates.json"
        path.write_text('[{"Id":5,"MaxCount":1},{"Id":6,"MaxCount":1}]', encoding="utf-8")
        tables = {"search_query_templates": [{"Id": 5, "MaxCount": 2}, {"Id": 6, "MaxCount": 1}, {"Id": 7}],
                  "skills": [{"Id": 9, "Name": "source skill"}], "motion_groups": [{"Id": 2}]}
        edges = [{"source": "skills/9", "field": "RequiredTargetQueryId", "target": "search_query_templates", "targetId": 5},
                 {"source": "motion_groups/3", "field": "SuppressedGroupIds", "target": "motion_groups", "targetId": 2}]
        triggers = [{"TriggerId": 15, "Actions": [
            {"ActionId": "dash", "Args": {"motion_group_id": {"Kind": "Const", "ConstValue": 2.0}}},
            {"ActionId": "pull", "Args": {"group_id": {"Kind": "PayloadField", "ConstValue": 2}}},
            {"ActionId": "jump"}, {"ActionId": "unrelated", "Args": {"group_id": 2}}
        ]}]
        result = workbook_impact(tables, edges, triggers, self.root, lambda name: name)
        self.assertEqual([("skills", 5), ("motion_groups", 2), ("triggers", 2)],
                         [(row["owner"], row["id"]) for row in result["uses"]])
        self.assertEqual(["参数无法静态确认", "未指定显式组"], [row["reason"] for row in result["unresolvedMotion"]])
        self.assertEqual({"publishedIds": [5, 6], "changedIds": [5, 7]}, result["versions"]["search_query_templates"])
        self.assertIsNone(result["versions"]["motion_groups"]["publishedIds"])
        self.assertEqual(1, json.loads(path.read_text(encoding="utf-8"))[0]["MaxCount"])

    def test_impact_fingerprints_ignore_excel_locks_and_detect_source_edits(self):
        production = self.root / "Production"
        production.mkdir()
        book = production / "source.xlsx"
        book.write_bytes(b"one")
        before = workbook_impact_inputs(self.root, production, self.root, self.root)
        (production / "~$source.xlsx").write_bytes(b"lock")
        self.assertEqual(before, workbook_impact_inputs(self.root, production, self.root, self.root))
        book.write_bytes(b"two")
        self.assertNotEqual(before, workbook_impact_inputs(self.root, production, self.root, self.root))
