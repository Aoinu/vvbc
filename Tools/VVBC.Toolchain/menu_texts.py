"""Writes each menu view's text numbers and English texts from the one text table.

    python Tools/VVBC.Toolchain/menu_texts.py            write the <View>Behaviour.Texts.cs files
    python Tools/VVBC.Toolchain/menu_texts.py --check    fail when a file or the table is not right

The table (Packages/org.vvbc.core/Editor/MenuTexts.tsv) has one text per line: key, Japanese,
English, Korean, separated by tabs; \\n is a line break and {0} a value filled in by the view.
A key "<View>.<Name>" belongs to <View>Behaviour, which reads it as texts[Text<Name>]. A view key whose
Japanese column is "=<prefix>." takes every text whose key starts with the prefix, in the table's
order, from texts[Text<Name>] on. Every other key is a label's (the menu builders write "@key").
"""
import argparse
from pathlib import Path
import re
import sys

ROOT = Path(__file__).resolve().parents[2]
CORE = 'Packages/org.vvbc.core'
TABLE = CORE + '/Editor/MenuTexts.tsv'
LANGUAGES = ('ja', 'en', 'ko')
VIEW_KEY = re.compile(r'^([A-Z]\w*)\.([A-Z]\w*)$')
SLOT = re.compile(r'\{(\d+)')


def read_table(path):
    rows, problems = {}, []
    for number, line in enumerate(path.read_text(encoding='utf-8').splitlines(), 1):
        if not line.strip() or line.startswith('#'):
            continue
        cells = line.split('\t')
        key = cells[0]
        if key in rows:
            problems.append(f'{number}: {key} is there twice')
        if len(cells) == 2 and cells[1].startswith('='):
            rows[key] = cells[1][1:]
            continue
        if len(cells) != 4 or not all(cells):
            problems.append(f'{number}: {key} needs a text in every language')
            continue
        if len({tuple(sorted(set(SLOT.findall(text)))) for text in cells[1:]}) != 1:
            problems.append(f'{number}: {key} does not fill in the same values in every language')
        rows[key] = dict(zip(LANGUAGES, cells[1:]))
    return rows, problems


def views(rows):
    """{view: [(name, [keys])]} in the table's order; the numbers count through the keys."""
    found, problems = {}, []
    for key, value in rows.items():
        match = VIEW_KEY.match(key)
        if not match:
            continue
        keys = [key]
        if isinstance(value, str):
            keys = [k for k, v in rows.items() if k.startswith(value) and isinstance(v, dict)]
            if not keys:
                problems.append(f'{key}: no text starts with {value}')
        found.setdefault(match[1], []).append((match[2], keys))
    return found, problems


def literal(text):
    return '"' + text.replace('"', '\\"') + '"'


def source_of(root, view):
    paths = [p for p in (root / CORE / 'Runtime').rglob(view + 'Behaviour.cs')]
    if len(paths) != 1:
        raise ValueError(f'{view}: {len(paths)} sources named {view}Behaviour.cs')
    return paths[0]


def generate(root, rows, view, entries):
    source = source_of(root, view)
    namespace = re.search(r'^namespace\s+([\w.]+)', source.read_text(encoding='utf-8-sig'), re.M)
    lines = [f'public partial class {view}Behaviour', '{']
    number = 0
    for name, keys in entries:
        lines.append(f'    public const int Text{name} = {number};')
        number += len(keys)
    lines += ['', '    [UnityEngine.HideInInspector]', '    public string[] texts =', '    {']
    for name, keys in entries:
        for key in keys:
            lines.append(f'        {literal(rows[key]["en"])}, // {key}' if len(keys) > 1 else f'        {literal(rows[key]["en"])},')
    lines += ['    };', '}']
    if namespace:
        lines = [f'namespace {namespace[1]}', '{'] + [('    ' + l) if l else l for l in lines] + ['}']
    head = ['// Written by Tools/VVBC.Toolchain/menu_texts.py from Editor/MenuTexts.tsv: change the table, not this file.', '']
    return source.with_name(f'{view}Behaviour.Texts.cs'), '\n'.join(head + lines) + '\n'


def run(root=ROOT, check=False):
    root = Path(root)
    rows, problems = read_table(root / TABLE)
    found, more = views(rows)
    problems += more
    written = set()
    if not problems:
        for view, entries in found.items():
            path, text = generate(root, rows, view, entries)
            written.add(path)
            if path.exists() and path.read_text(encoding='utf-8') == text:
                continue
            if check:
                problems.append(f'{path.relative_to(root).as_posix()} is not up to date: run menu_texts.py')
            else:
                path.write_text(text, encoding='utf-8', newline='\n')
                print('wrote', path.relative_to(root).as_posix())
        for path in (root / CORE / 'Runtime').rglob('*Behaviour.Texts.cs'):
            if path not in written:
                problems.append(f'{path.relative_to(root).as_posix()} has no view in the table: delete it')
    return problems


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--check', action='store_true')
    problems = run(check=parser.parse_args().check)
    for problem in problems:
        print(problem, file=sys.stderr)
    return 1 if problems else 0


if __name__ == '__main__':
    raise SystemExit(main())
