"""Read the play records an umpire's client collected ([VVBC-REC]) from local VRChat logs.

One JSON record per collection and per answering player. The binary form is
PlayRecordRules.cs, PlayRecordBehaviour.Answer.cs and UmpirePitchReporterBehaviour.Record.cs.
Use --frames for the hand and bat poses of the swing trace.
"""
import argparse
import base64
import json
import math
import re
import struct
import sys
from pathlib import Path

MARKER = re.compile(r"\[VVBC-(REC|EVT)\]\s*")
DECODER = json.JSONDecoder()
HEADER, FRAME, EVENT = 6, 13, 6
NO_VALUE = -2 ** 31
FLAGS = {1: "swing", 2: "judgeStopped", 4: "clogged", 8: "overwritten"}
SWING = {0: "No", 1: "Yes", 2: "Unknown"}
REASON = ("Normal", "Check", "Broken", "Outside", "Inconclusive", "Through", "Upright")


def triple(name, scale):
    return [(f"{name}.{axis}", scale) for axis in "xyz"]


# UmpirePitchReporterBehaviour.WriteHead, in order: name and divisor (None: a plain int).
HEAD = [("complete", None), ("id", None), ("pitcher", None), ("pitch", None), ("match", None), ("practice", None),
        ("playAtRelease", None), ("releaseMs", None), ("viewMs", None), ("fixedUs", None), ("main", None), ("side", None),
        *triple("plateOrigin", 1e4), *triple("forward", 1e5), *triple("zoneOrigin", 1e4),
        ("zoneWidth", 1e4), ("zoneBottom", 1e4), ("zoneTop", 1e4), ("plateWidth", 1e4), ("plateDepth", 1e4),
        ("bounceWait", 1e3), ("initialPhase", None), ("seqAtRelease", None)]
BASIC = len(HEAD)
HEAD += [(name, None) for name in ("groundUs", "plateUs", "caughtUs", "closeUs", "motionUs", "startUs", "finishUs",
                                   "contactUs", "decisionUs", "readyUs", "passUs", "deepUs", "passFrame")]
HEAD += [*triple("samplePoint", 1e4), ("batLength", 1e4), ("barrelX", 1e4), ("barrelY", 1e4), ("sweet", 1e4),
         ("batScale", 1e4), ("peakSpeed", 1e3), ("peakAngular", 1e3)]
HEAD += [(name, None) for name in ("swing", "offer", "reason", "pass", "swingSeq", "sounds", "flags", "miss", "frames",
                                   "valid", "invalid", "maxGapUs", "dropped", "skippedPoses")]
HIT_AT = len(HEAD)
HEAD += [("hit", None), ("hitUs", None), ("hitSpeed", 1e3), ("hitAngular", 1e1), ("rawPower", 1e3), ("powerCap", 1e3),
         ("capReason", None), ("bunt", None), ("buntCap", 1e3), ("pulled", None), ("finalPower", 1e3), ("quality", 1e3),
         ("nx", 1e3), ("ny", 1e3), ("band", 1e3), ("timingUs", None), ("hands", None), ("extrapolated", None),
         *triple("exit", 1e2), *triple("spin", 1e2)]

EVENTS = {1: "stage", 2: "machinePitch", 3: "hit", 4: "throw", 5: "possession", 6: "handPitch", 7: "ground",
          8: "lateHit", 9: "catchWithdrawn", 10: "pitchShown", 11: "localHit", 12: "localCatch",
          20: "knockState", 21: "knockSwing", 22: "knockLaunch", 23: "knockDisplay", 24: "knockSend", 25: "knockOwner",
          40: "clogged", 41: "judgeStopped"}
RESULTS = {1: "played", 2: "late", 3: "inactive", 4: "refused"}
BITS = {"knockState": ("shown", "running", "cancelled", "taken", "first"), "knockDisplay": ("shown", "active"),
        "knockSend": ("success", "reservation"), "knockOwner": ("mine",)}


def high(word):
    return word >> 16


def low(word):
    return signed(word, 16)


def signed(value, bits):
    value &= (1 << bits) - 1
    return value - (1 << bits) if value >> (bits - 1) else value


def pose(words):
    """Position in metres and rotation (x, y, z, w)."""
    position = [round(high(words[0]) / 5000, 4), round(low(words[0]) / 5000, 4), round(high(words[1]) / 5000, 4)]
    parts = [signed(words[1] >> 1, 15) / 23169, (words[2] >> 17) / 23169, signed(words[2] >> 2, 15) / 23169]
    index = (words[1] & 1) | (words[2] & 1) << 1
    parts.insert(index, math.sqrt(max(0.0, 1 - sum(p * p for p in parts))))
    return position + [round(p, 5) for p in parts]


def head(words):
    values = {}
    for i, ((name, divisor), word) in enumerate(zip(HEAD, words)):
        if i == BASIC and not words[0]:
            break  # the pitch was still being recorded: only what is known at the release
        if i == HIT_AT and not word:
            values["hit"] = 0
            break
        values[name] = None if word == NO_VALUE else word if divisor is None else word / divisor
    if "swing" in values:
        values["swing"] = SWING.get(values["swing"], values["swing"])
        if values["reason"] in range(len(REASON)):
            values["reason"] = REASON[values["reason"]]
    return values


def frame(index, w):
    bits = w[1]
    row = dict(index=index, us=(w[0] & 0x3FFFFF) * 10, frame=w[0] >> 22 & 1023, valid=bits & 7, phase=bits >> 3 & 15,
               reason=bits >> 11 & 15, side=(bits >> 15 & 3) - 1, milestones=bits >> 17 & 63, grip=(bits >> 23 & 15) - 1,
               sounds=bits >> 27 & 31, revision=w[2] >> 24 & 255, swingSeq=w[2] >> 16 & 255, forward=low(w[2]) / 1e4,
               angle=high(w[3]) / 100, retreat=low(w[3]) / 100)
    row["pass"] = bits >> 7 & 15
    # Relative to the plate's origin (head plateOrigin).
    for j, name in enumerate(("bat", "left", "right")):
        row[name] = pose(w[4 + 3 * j:7 + 3 * j]) if bits >> j & 1 else None
    return row


def event(w):
    kind = EVENTS.get(w[1] & 255, w[1] & 255)
    value = w[1] >> 8
    row = dict(ms=w[0], kind=kind, actor=w[2], number=w[3])
    if kind in BITS:
        row.update((name, value >> bit & 1) for bit, name in enumerate(BITS[kind]))
    elif kind in ("knockSwing", "knockLaunch"):
        row["result"] = RESULTS.get(value, value)
    elif kind == "possession":
        row.update(hold=value & 15, catch=value >> 4)
    elif kind == "catchWithdrawn":
        row["count"] = value
    elif value > 0:
        row["speed"] = value / 10
    if isinstance(kind, int) or w[1] & 255 < 20:
        row["at"] = [high(w[4]) / 100, low(w[4]) / 100, high(w[5]) / 100]
        if low(w[5]) != 32767:
            row["ageMs"] = low(w[5]) * 10
    return row


def decode(data, include_frames=False):
    """The record in the bytes of one whole answer."""
    if len(data) % 4 or len(data) < HEADER * 4:
        raise ValueError("not a record")
    w = struct.unpack(f"<{len(data) // 4}i", data)
    if w[0] & 255 != 1:
        raise ValueError(f"format {w[0] & 255}")
    heads, rows, events = w[1], w[2] & 0xFFFF, w[3]
    first = w[2] >> 16
    if len(w) != HEADER + heads + rows * FRAME + events * EVENT:
        raise ValueError("wrong length")
    record = dict(flags=[name for bit, name in FLAGS.items() if w[0] >> 8 & bit], sentMs=w[4])
    at = HEADER
    if heads:
        record["swing"] = head(w[at:at + heads])
        record["rows"] = dict(trace=w[5], first=first, sent=rows)
    at += heads
    if include_frames and rows:
        record["frames"] = [frame(first + i, w[at + i * FRAME:at + (i + 1) * FRAME]) for i in range(rows)]
    at += rows * FRAME
    # By time: the rings of the ball, the knock and the record itself follow each other.
    record["events"] = sorted((event(w[at + i * EVENT:at + (i + 1) * EVENT]) for i in range(events)), key=lambda e: e["ms"])
    return record


def lines(path):
    with path.open(encoding="utf-8-sig", errors="replace") as stream:
        for line_no, line in enumerate(stream, 1):
            match = MARKER.search(line)
            if not match:
                continue
            try:
                value, _ = DECODER.raw_decode(line, match.end())
            except ValueError:
                if match[1] == "REC":
                    print(f"{path.name}:{line_no} invalid JSON", file=sys.stderr)
                continue
            if isinstance(value, dict) and (match[1] == "REC" or value.get("ev") == "session.start"):
                yield line_no, value


def finish(answers, include_frames):
    for (request, player), answer in answers.items():
        record = dict(answer["tag"], req=request, **{"from": player})
        got, parts = answer["got"], answer["parts"]
        missing = [i for i in range(parts) if i not in got]
        if missing:
            record["missingParts"] = missing
        else:
            try:
                record.update(decode(b"".join(got[i] for i in range(parts)), include_frames))
            except ValueError as error:
                record["error"] = str(error)
        yield record
    answers.clear()


def extract(path, include_frames=False):
    session, answers = 0, {}
    for line, value in lines(path):
        kind = value.get("ev")
        if kind == "session.start":
            yield from finish(answers, include_frames)
            session += 1
            continue
        tag = dict(file=path.name, session=session, line=line)
        if kind != "part":
            # The answers of a request come before its end line.
            if kind == "end":
                yield from finish(answers, include_frames)
            yield dict(tag, **value)
            continue
        try:
            key = (value["req"], value["from"])
            part, parts = value["part"], value["parts"]
            data = base64.b64decode(value["data"], validate=True)
        except (KeyError, ValueError):
            print(f"{path.name}:{line} incomplete part", file=sys.stderr)
            continue
        answer = answers.setdefault(key, dict(tag=dict(tag, ev="record", pitcher=value.get("pitcher"), pitch=value.get("pitch")),
                                              parts=parts, got={}))
        answer["got"].setdefault(part, data)
    yield from finish(answers, include_frames)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("logs", nargs="+", type=Path)
    parser.add_argument("--frames", action="store_true", help="include the poses of the swing trace")
    args = parser.parse_args()
    for path in args.logs:
        for record in extract(path, args.frames):
            print(json.dumps(record, separators=(",", ":")))


if __name__ == "__main__":
    main()
