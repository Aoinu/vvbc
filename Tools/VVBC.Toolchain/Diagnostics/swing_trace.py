"""Read VVBC swing traces and ruling events from local VRChat logs.

One JSON record per pitch or related event. Each file and session stays separate.
Use --frames only when the local hand and bat data is needed.
"""
import argparse
import json
import re
import sys
from pathlib import Path

MARKER = re.compile(r"\[VVBC-(EVT|TLM)\]\s*")
DECODER = json.JSONDecoder()
EVENTS = {"pitch.report", "pitch.drop", "umpire.ruling", "umpire.default",
          "umpire.dropped", "match.correction", "match.request", "match.result",
          "events.accept", "events.reject"}
FIELDS = ("frame", "us", "valid", "grip", "revision", "phase", "pass", "swingSeq",
          "reason", "side", "milestones", "length", "sounds", "dtUs", "yaw",
          "sweetZ", "retreat", "bat", "left", "right")
REASON = ("Normal", "Check", "Broken", "Outside", "Inconclusive", "Through")


def records(path):
    with path.open(encoding="utf-8-sig", errors="replace") as stream:
        for line_no, line in enumerate(stream, 1):
            match = MARKER.search(line)
            if not match:
                continue
            try:
                event, _ = DECODER.raw_decode(line, match.end())
            except ValueError:
                print(f"{path.name}:{line_no} invalid JSON", file=sys.stderr)
                continue
            if not isinstance(event, dict):
                continue
            if match[1] == "TLM" and (event.get("metric") != "swingTrace" or
                                      event.get("fmt") != 2 or event.get("sv") != 1):
                continue
            yield line_no, event


def finish(trace, include_frames):
    summary = trace.pop("swing", {})
    end = trace.pop("end", {})
    rows = trace.pop("rows")
    expected = summary.get("frames", end.get("expected"))
    ordered = sorted(rows)
    full = (bool(summary) and end.get("reason") == "Complete" and
            not trace.get("invalid") and not summary.get("dropped") and
            not end.get("dropped") and len(rows) == expected == end.get("written")
            and all(i == j for i, j in enumerate(ordered)))
    trace.update(summary=summary, end=end, received=len(rows), complete=bool(full))
    if include_frames:
        trace["frames"] = [dict(index=i, **dict(zip(FIELDS, rows[i]))) for i in ordered]
    return trace


def extract(path, include_frames=False):
    session = 0
    pending = {}
    for line, event in records(path):
        kind = event.get("ev")
        if kind == "session.start":
            for trace in pending.values():
                yield finish(trace, include_frames)
            pending.clear()
            session += 1
            continue
        tag = {"file": path.name, "session": session, "line": line}
        if kind in EVENTS:
            if kind in ("match.request", "match.result") and event.get("cmd") not in ("Edit", "Correction", "Ruling"):
                continue
            yield dict(tag, event=event)
            continue
        if kind not in ("pitch.swing", "pitch.traceEnd") and event.get("metric") != "swingTrace":
            continue
        key = tuple(event.get(k) for k in ("obs", "id", "pitcher", "pitch"))
        if any(type(i) is not int for i in key):
            print(f"{path.name}:{line} missing trace key", file=sys.stderr)
            continue
        trace = pending.setdefault(key, dict(tag, key=key, rows={}))
        if kind == "pitch.swing":
            if "swing" in trace:
                trace["invalid"] = True
            trace["swing"] = event
            if event.get("reason") in range(len(REASON)):
                trace["reason"] = REASON[event["reason"]]
        elif kind == "pitch.traceEnd":
            trace["end"] = event
            yield finish(pending.pop(key), include_frames)
        else:
            first, frames = event.get("firstFrame"), event.get("frames")
            if (type(first) is not int or not isinstance(frames, list) or
                    not 0 <= first < 640 or not 1 <= len(frames) <= 4 or
                    event.get("n") != len(frames) or event.get("part") != first // 4):
                trace["invalid"] = True
                continue
            for i, row in enumerate(frames, first):
                if (i >= 640 or i in trace["rows"] or not isinstance(row, list)
                        or len(row) != len(FIELDS)):
                    trace["invalid"] = True
                    continue
                trace["rows"][i] = row
    for trace in pending.values():
        yield finish(trace, include_frames)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("logs", nargs="+", type=Path)
    parser.add_argument("--frames", action="store_true", help="include local poses in the output")
    args = parser.parse_args()
    for path in args.logs:
        for record in extract(path, args.frames):
            print(json.dumps(record, separators=(",", ":")))


if __name__ == "__main__":
    main()
