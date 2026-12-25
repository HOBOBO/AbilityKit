"""Compare only local Unity settled-frame evidence, never protocol payloads."""

import argparse
import json
import re
from pathlib import Path


COVERAGE = "CanonicalTransformResourceAndActorVersionOnly"
REFERENCE = "None; confirmed client observation, not independent authority"
IDENTITY = ("RoomId", "WorldId", "BattleId", "RuntimeGeneration", "tickRate", "build", "coverage")
HEADER_KEYS = {"kind", "schemaVersion", "scope", "role", *IDENTITY, "attachedConfirmed",
               "attachedPredicted", "attachedConsumed", "reference"}
ROW_KEYS = {"Frame", "Predicted", "Consumed", "Status", "Fields"}
FIELD_PATH = re.compile(r"Actor/\d+/(?:Identity/Version|Canonical/\d+/[A-Za-z0-9_]+/(?:Unsigned|Signed|FixedRaw))\Z")
RAW = re.compile(r"-?\d+\Z")
MAX_FRAME = 100_000


def unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError("DuplicateJsonProperty")
        result[key] = value
    return result


def frame_number(value):
    return type(value) is int and 0 <= value <= MAX_FRAME


def read_scope(text, role):
    lines = text.splitlines()
    if not lines:
        raise ValueError("MissingScopeHeader")
    header = json.loads(lines[0], object_pairs_hook=unique_object)
    if not isinstance(header, dict) or set(header) != HEADER_KEYS or header["kind"] != "scope" or \
            type(header["schemaVersion"]) is not int or header["schemaVersion"] != 1 or header["role"] != role or \
            header["coverage"] != COVERAGE or header["reference"] != REFERENCE or not isinstance(header["scope"], str) or \
            not re.fullmatch(r"[0-9a-f]{32}", header["scope"]):
        raise ValueError("InvalidScopeHeader")
    if any(type(header[key]) is not int or header[key] <= 0 for key in ("RoomId", "WorldId", "tickRate")) or \
            any(not isinstance(header[key], str) or not header[key] for key in ("BattleId", "RuntimeGeneration", "build")):
        raise ValueError("InvalidScopeIdentity")
    attached = header["attachedConfirmed"]
    if not all(frame_number(header[key]) for key in ("attachedConfirmed", "attachedPredicted", "attachedConsumed")) or \
            attached != header["attachedConsumed"] or attached > header["attachedPredicted"]:
        raise ValueError("InvalidAttachGate")
    rows = {}
    last = attached
    for line in lines[1:]:
        row = json.loads(line, object_pairs_hook=unique_object)
        if not isinstance(row, dict) or set(row) != ROW_KEYS or not all(frame_number(row[key]) for key in ("Frame", "Predicted", "Consumed")):
            raise ValueError("InvalidRow")
        frame, predicted, consumed, status, fields = (row[key] for key in ("Frame", "Predicted", "Consumed", "Status", "Fields"))
        if status == "ConfirmationGateMismatch":
            raise ValueError("ConfirmationGateMismatch")
        if frame <= last or frame != consumed or frame > predicted:
            raise ValueError("InvalidFrameOrderOrGate")
        if status == "MissingFrameObservation":
            if fields is not None:
                raise ValueError("InvalidMissingObservation")
        elif status in ("ExecutedAtConfirmation", "CurrentWorldAtConfirmation", "ConfirmedPredictionHistory"):
            if (frame < predicted) != (status == "ConfirmedPredictionHistory") or not isinstance(fields, dict) or not fields or \
                    any(not FIELD_PATH.fullmatch(key) or not isinstance(value, str) or not RAW.fullmatch(value)
                        for key, value in fields.items()):
                raise ValueError("InvalidFieldObservation")
        else:
            raise ValueError("UnknownObservationStatus")
        rows[frame] = fields
        last = frame
    return header, rows


def compare(owner, member, through=None):
    left, left_rows = owner
    right, right_rows = member
    if left["scope"] == right["scope"] or any(left[key] != right[key] for key in IDENTITY):
        raise ValueError("ScopeOrCoverageMismatch")
    start = max(left["attachedConfirmed"], right["attachedConfirmed"]) + 1
    left_end = max(left_rows, default=left["attachedConfirmed"])
    right_end = max(right_rows, default=right["attachedConfirmed"])
    end = min(left_end, right_end) if through is None else through
    if not frame_number(end) or end < start:
        raise ValueError("NoComparableRange")
    compared = missing = different = 0
    prefix = start - 1
    first_gap = first_difference = None
    for frame in range(start, end + 1):
        actual, expected = left_rows.get(frame), right_rows.get(frame)
        if actual is None or expected is None or actual.keys() != expected.keys():
            missing += 1
            if first_gap is None:
                first_gap = {"frame": frame, "reason": "MissingObservation" if actual is None or expected is None else "FieldCoverageMismatch"}
                if actual is not None and expected is not None:
                    first_gap.update(ownerOnly=sorted(actual.keys() - expected.keys())[:64], memberOnly=sorted(expected.keys() - actual.keys())[:64])
            continue
        compared += 1
        changes = [{"path": key, "owner": actual[key], "member": expected[key]} for key in sorted(actual) if actual[key] != expected[key]]
        if changes:
            different += 1
            if first_difference is None:
                first_difference = {"frame": frame, "fields": changes[:64], "fieldCount": len(changes)}
        elif prefix == frame - 1:
            prefix = frame
    return {"status": "Difference" if different else "EvidenceIncomplete" if missing else "MatchedCoveredOverlap",
            "independentAuthority": False, "identity": {key: left[key] for key in IDENTITY},
            "ownerScope": left["scope"], "memberScope": right["scope"], "firstRequestedFrame": start,
            "requestedThrough": end, "rangePolicy": "ExplicitThrough" if through is not None else "ObservedOverlap",
            "ownerAttachedConfirmed": left["attachedConfirmed"], "memberAttachedConfirmed": right["attachedConfirmed"],
            "ownerObservedThrough": left_end, "memberObservedThrough": right_end,
            "compared": compared, "missing": missing, "different": different, "lastEqualPrefix": prefix,
            "firstGap": first_gap, "firstDifference": first_difference}


def report_directory(directory, through=None):
    try:
        scopes = []
        for role in ("Owner", "Member"):
            files = sorted(directory.glob(f"{role.lower()}-result.json.framesync-confirmed.*.jsonl"))
            if len(files) != 1:
                raise ValueError("ScopeSelectionRequired" if len(files) > 1 else "MissingScope")
            path = files[0]
            if path.resolve().parent != directory:
                raise ValueError("EvidenceOutsideRunDirectory")
            scope = read_scope(path.read_text(encoding="utf-8-sig"), role)
            if not path.name.endswith(f".{scope[0]['scope']}.jsonl"):
                raise ValueError("ScopeFilenameMismatch")
            scopes.append(scope)
        return compare(*scopes, through=through)
    except (OSError, UnicodeError, ValueError, TypeError) as error:
        return {"status": "Rejected", "independentAuthority": False, "reason": str(error)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("run_directory", type=Path)
    parser.add_argument("--through", type=int, help="Require evidence through this confirmed frame.")
    args = parser.parse_args()
    root = (Path(__file__).resolve().parents[1] / "local" / "Logs").resolve()
    directory = args.run_directory.resolve()
    if not directory.is_dir() or not directory.is_relative_to(root) or directory == root:
        parser.error("Run directory must be inside local/Logs.")
    report = report_directory(directory, args.through)
    output = directory / "framesync-peer-report.json"
    if output.is_symlink():
        parser.error("Report must not be a symlink.")
    output.write_text(json.dumps(report, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"FrameSync peer report: {report['status']} ({output})")
    return 0 if report["status"] == "MatchedCoveredOverlap" else 1


if __name__ == "__main__":
    raise SystemExit(main())
