import json
import unittest
from unittest.mock import Mock
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import moba_framesync_peer_report as report


FIELD = "Actor/1/Canonical/1001/PositionX/Unsigned"


def fixture(role, frames=(1, 2, 3), attached=0):
    header = dict(kind="scope", schemaVersion=1, scope=("a" if role == "Owner" else "b") * 32,
                  role=role, RoomId=18446744073709551614, WorldId=18446744073709551614,
                  BattleId="battle", RuntimeGeneration="generation", tickRate=30, build="build",
                  coverage=report.COVERAGE, reference="None; confirmed client observation, not independent authority",
                  attachedConfirmed=attached, attachedPredicted=attached, attachedConsumed=attached)
    rows = [dict(Frame=frame, Predicted=frame + 1, Consumed=frame,
                 Status="ConfirmedPredictionHistory", Fields={FIELD: str(frame)}) for frame in frames]
    return header, rows


def parse(header, rows):
    return report.read_scope("\n".join(json.dumps(value) for value in [header, *rows]), header["role"])


class PeerReportTests(unittest.TestCase):
    def setUp(self):
        self.owner = fixture("Owner")
        self.member = fixture("Member")

    def compare(self, through=None):
        return report.compare(parse(*self.owner), parse(*self.member), through)

    def test_matching_covered_overlap(self):
        result = self.compare()
        self.assertEqual(("MatchedCoveredOverlap", 3, 3), (result["status"], result["compared"], result["lastEqualPrefix"]))
        self.assertFalse(result["independentAuthority"])

    def test_first_difference_and_raw_values(self):
        self.member[1][1]["Fields"][FIELD] = "9007199254740993"
        result = self.compare()
        self.assertEqual(("Difference", 1, 2), (result["status"], result["lastEqualPrefix"], result["firstDifference"]["frame"]))
        self.assertEqual("9007199254740993", result["firstDifference"]["fields"][0]["member"])

    def test_missing_then_difference(self):
        self.member[1].pop(0)
        self.member[1][0]["Fields"][FIELD] = "7"
        result = self.compare()
        self.assertEqual((1, 1, 0), (result["missing"], result["different"], result["lastEqualPrefix"]))
        self.assertEqual(1, result["firstGap"]["frame"])

    def test_field_coverage_mismatch(self):
        self.member[1][0]["Fields"]["Actor/2/Identity/Version"] = "1"
        self.assertEqual("FieldCoverageMismatch", self.compare()["firstGap"]["reason"])

    def test_explicit_missing_tail(self):
        self.assertEqual(("EvidenceIncomplete", 4), (self.compare(4)["status"], self.compare(4)["firstGap"]["frame"]))

    def test_overlap_late_attachment_and_unpaired_tail(self):
        self.member = fixture("Member", (2,), attached=1)
        result = self.compare()
        self.assertEqual((2, 2, 3, 1), (result["firstRequestedFrame"], result["requestedThrough"], result["ownerObservedThrough"], result["compared"]))

    def test_reject_scope_mismatch(self):
        for key, replacement in (("RoomId", 2), ("RuntimeGeneration", "other"), ("build", "other")):
            with self.subTest(key=key):
                self.member = fixture("Member")
                self.member[0][key] = replacement
                with self.assertRaisesRegex(ValueError, "ScopeOrCoverageMismatch"):
                    self.compare()

    def test_reject_bad_gate_or_duplicate_frame(self):
        self.member[1][0]["Consumed"] = 0
        with self.assertRaisesRegex(ValueError, "InvalidFrameOrderOrGate"):
            self.compare()
        self.member = fixture("Member")
        self.member[1].append(self.member[1][-1])
        with self.assertRaisesRegex(ValueError, "InvalidFrameOrderOrGate"):
            self.compare()

    def test_reject_duplicate_json_property(self):
        header, rows = self.owner
        text = json.dumps(header) + "\n" + json.dumps(rows[0]).replace('"Frame": 1', '"Frame": 1, "Frame": 1')
        with self.assertRaisesRegex(ValueError, "DuplicateJsonProperty"):
            report.read_scope(text, "Owner")

    def test_missing_observation_is_gap(self):
        self.owner[1][0].update(Status="MissingFrameObservation", Fields=None)
        self.assertEqual("EvidenceIncomplete", self.compare()["status"])

    def test_empty_range_rejected(self):
        self.owner = fixture("Owner", ())
        with self.assertRaisesRegex(ValueError, "NoComparableRange"):
            self.compare()

    def test_reject_unknown_field_and_numeric_raw(self):
        self.owner[1][0]["Fields"][FIELD] = 1
        with self.assertRaisesRegex(ValueError, "InvalidFieldObservation"):
            self.compare()

    def test_multiple_scopes_not_silently_merged(self):
        directory = Mock()
        directory.glob.return_value = [Path("a.jsonl"), Path("b.jsonl")]
        self.assertEqual("ScopeSelectionRequired", report.report_directory(directory)["reason"])

    def test_missing_scope_rejected(self):
        directory = Mock()
        directory.glob.return_value = []
        self.assertEqual("MissingScope", report.report_directory(directory)["reason"])

    def test_role_and_reference_checked(self):
        text = json.dumps(self.owner[0])
        with self.assertRaisesRegex(ValueError, "InvalidScopeHeader"):
            report.read_scope(text, "Member")
        self.owner[0]["reference"] = "Authority"
        with self.assertRaisesRegex(ValueError, "InvalidScopeHeader"):
            self.compare()

    def test_confirmation_fault_not_comparable(self):
        self.owner[1][0].update(Status="ConfirmationGateMismatch", Fields=None)
        with self.assertRaisesRegex(ValueError, "ConfirmationGateMismatch"):
            self.compare()


if __name__ == "__main__":
    unittest.main()
