"""Tests of the play record decoder (docs/development/play-record.md)."""
import base64
import contextlib
import io
import json
from pathlib import Path
import re
import struct
import sys
import tempfile
import unittest

TOOLS = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(TOOLS / 'Diagnostics'))

import play_record  # noqa: E402

RUNTIME = TOOLS.parents[1] / 'Packages/org.vvbc.core/Runtime'


def pair(high, low):
    return signed((high & 0xFFFF) << 16 | low & 0xFFFF)


def signed(value):
    return value - 2 ** 32 if value >= 2 ** 31 else value


def swing_head(complete=1):
    words = [0] * len(play_record.HEAD)
    names = [name for name, _ in play_record.HEAD]
    for name, value in (('complete', complete), ('pitcher', 3), ('pitch', 41), ('plateOrigin.x', -12345), ('groundUs', -1),
                        ('passUs', 456789), ('swing', 1), ('reason', 5), ('peakSpeed', -2 ** 31)):
        words[names.index(name)] = value
    return words


def one_frame():
    # valid 5 (bat, right hand), phase 3, pass 1, reason 4, side -1, milestones 33, grip 2, sounds 2.
    bits = 5 | 3 << 3 | 1 << 7 | 4 << 11 | 0 << 15 | 33 << 17 | 3 << 23 | 2 << 27
    identity = [pair(2500, 5000), pair(-5000, 0) | 1, 1]  # index 3: w is the largest
    return [signed(123456 | 3 << 22), bits, pair(2 << 8 | 5, 4321), pair(-4525, 9000), *identity, 0, 0, 0, *identity]


def record(head, frames, events, flags=1):
    words = [1 | flags << 8, len(head), len(frames), len(events), 1070000, len(frames)]
    words += head
    for row in frames + events:
        words += row
    return struct.pack(f'<{len(words)}i', *words)


def log_line(ev, **fields):
    return '2026.12.27 21:00:00 Log        -  [VVBC-REC] ' + json.dumps(dict(fmt=1, ev=ev, obs=9, req=12, **fields)) + '\n'


def part(data, index, parts, **fields):
    return log_line('part', **{'from': 7, 'pitcher': 3, 'pitch': 41, 'part': index, 'parts': parts,
                               'data': base64.b64encode(data).decode(), **fields})


class PlayRecordTests(unittest.TestCase):
    def read(self, text, frames=False):
        with tempfile.TemporaryDirectory() as folder, contextlib.redirect_stderr(io.StringIO()):
            path = Path(folder) / 'output_log.txt'
            path.write_text(text, encoding='utf-8')
            return list(play_record.extract(path, frames))

    def test_layout_matches_the_runtime(self):
        rules = (RUNTIME / 'PlayRecordRules.cs').read_text(encoding='utf-8')
        trace = (RUNTIME / 'UmpirePitchReporterBehaviour.Record.cs').read_text(encoding='utf-8')
        events = (RUNTIME / 'Gameplay/Ball/PlayRecordEvents.cs').read_text(encoding='utf-8')

        def constant(source, name):
            return int(re.search(rf'const int {name} = (\d+);', source)[1])

        self.assertEqual(constant(rules, 'HeaderWords'), play_record.HEADER)
        self.assertEqual(constant(rules, 'FrameWords'), play_record.FRAME)
        self.assertEqual(constant(rules, 'EventWords'), play_record.EVENT)
        self.assertEqual(constant(trace, 'HeadWords'), len(play_record.HEAD))
        body = trace[trace.index('private void WriteHead'):trace.index('private void WriteHit')]
        basic, full = body.split('if (!complete) return;')

        def words(source):
            return source.count('h[i++]') + 3 * source.count('WriteTriple(i,')

        self.assertEqual(words(basic), play_record.BASIC)
        self.assertEqual(words(basic) + words(full), play_record.HIT_AT)
        numbers = {int(value) for name, value in re.findall(r'const int (\w+) = (\d+);', events)
                   if name not in ('Capacity', 'Stride', 'KnockPlayed', 'KnockLate', 'KnockInactive', 'KnockRefused')}
        self.assertEqual(numbers, {kind for kind in play_record.EVENTS if kind >= 7})

    def test_a_record_in_parts_comes_back(self):
        event = [1065000, signed(10 | 412 << 8), 3, 41, pair(6500, -150), pair(25, 50)]
        early = [1060000, 22 | 2 << 8, 0, 8, 0, pair(0, 32767)]
        data = record(swing_head(), [one_frame()], [event, early])
        text = log_line('request', manual=0, pitcher=3, pitch=41, targets=[7, 3])
        text += part(data[900:], 1, 2) if len(data) > 900 else part(data[400:], 1, 2)
        text += part(data[:900], 0, 2) if len(data) > 900 else part(data[:400], 0, 2)
        text += log_line('end', targets=2, complete=1, missing=[[3, -1, 0]])
        request, answer, end = self.read(text, frames=True)
        self.assertEqual(request['targets'], [7, 3])
        self.assertEqual(end['missing'], [[3, -1, 0]])
        self.assertEqual((answer['from'], answer['req'], answer['flags']), (7, 12, ['swing']))
        self.assertEqual(answer['swing']['plateOrigin.x'], -1.2345)
        self.assertEqual(answer['swing']['swing'], 'Yes')
        self.assertEqual(answer['swing']['reason'], 'Through')
        self.assertIsNone(answer['swing']['peakSpeed'])
        self.assertEqual(answer['swing']['hit'], 0)
        frame = answer['frames'][0]
        self.assertEqual((frame['us'], frame['frame'], frame['valid'], frame['phase'], frame['pass'], frame['reason'], frame['side'],
                          frame['milestones'], frame['grip'], frame['sounds'], frame['revision'], frame['swingSeq']),
                         (1234560, 3, 5, 3, 1, 4, -1, 33, 2, 2, 2, 5))
        self.assertEqual((frame['forward'], frame['angle'], frame['retreat']), (0.4321, -45.25, 90.0))
        self.assertEqual(frame['bat'], [0.5, 1.0, -1.0, 0.0, 0.0, 0.0, 1.0])
        self.assertIsNone(frame['left'])
        self.assertEqual([e['kind'] for e in answer['events']], ['knockLaunch', 'pitchShown'], 'by time')
        self.assertEqual(answer['events'][0]['result'], 'late')
        self.assertEqual(answer['events'][1], dict(ms=1065000, kind='pitchShown', actor=3, number=41, speed=41.2,
                                                   at=[65.0, -1.5, 0.25], ageMs=500))

    def test_a_pitch_cut_off_keeps_only_what_the_release_told(self):
        answer = play_record.decode(record(swing_head(complete=0), [], []))
        self.assertEqual(answer['swing']['pitch'], 41)
        self.assertNotIn('swing', answer['swing'])

    def test_missing_and_broken_answers_are_reported(self):
        data = record([], [], [], flags=2)
        text = part(data, 0, 3) + part(data[:-4], 0, 1, **{'from': 8}) + part(data, 0, 1, **{'from': 5})
        answers = {answer['from']: answer for answer in self.read(text)}
        self.assertEqual(answers[7]['missingParts'], [1, 2])
        self.assertIn('error', answers[8])
        self.assertEqual(answers[5]['flags'], ['judgeStopped'])
        self.assertNotIn('swing', answers[5])

    def test_a_new_session_does_not_join_the_old_one(self):
        data = record([], [], [])
        start = '[VVBC-EVT] {"fmt":1,"ev":"session.start"}\n'
        first, second = self.read(part(data, 0, 1) + start + part(data, 0, 1))
        self.assertEqual((first['session'], second['session']), (0, 1))


if __name__ == '__main__':
    unittest.main()
