"""Git filter that keeps values which Unity, T# and the SDK write by themselves out of the diff.

While a file differs from the index only in such values, Git is given the content of the index, so
the file counts as unchanged. With any other change the file is passed on as it is. The file on disk
is never touched. See docs/development/worktrees.md#generated-differences.
"""
import argparse
import re
import subprocess
import sys

NAME = 'vvbc-generated'  # as in .gitattributes
# The path is relative: Git runs filters at the top of the worktree, and all worktrees share the setting.
COMMAND = 'python Tools/VVBC.Toolchain/generated_diff.py process'

# Program Assets: the state of the last local compile, and the program in the ignored
# Assets/SerializedUdonPrograms. The program itself (udonAssembly and the rest) is compared.
PROGRAM_ASSET = re.compile(rb'^  (?:sourceFingerprint: [^\n]*|serializedUdonProgramAsset: \{[^}]*\})\n', re.M)
# Scenes: what the SDK collects at every build, and the links to the same local programs.
SCENE_OVERRIDE = re.compile(
    rb'^    - target: \{[^}]*\}\n'
    rb'      propertyPath: (?:(?:DynamicMaterials|PlayerPersistence)\.Array\.[^\n]*|serializedProgramAsset)\n'
    rb'      value:[^\n]*\n'
    rb'      objectReference: \{[^}]*\}\n', re.M)
# Stand-ins for objects inside prefabs. Unity writes one for each reference; a new reference that
# matters is itself a difference.
SCENE_STRIPPED = re.compile(rb'^--- [^\n]* stripped\n(?:(?!--- )[^\n]*\n)*', re.M)


def authored(path, content):
    """The content without the generated values, for comparing only."""
    content = content.replace(b'\r\n', b'\n')
    if path.endswith('.unity'):
        return SCENE_STRIPPED.sub(b'', SCENE_OVERRIDE.sub(b'', content))
    return PROGRAM_ASSET.sub(b'', content)


def staged(path):
    result = subprocess.run(['git', 'cat-file', 'blob', f':0:{path}'], check=False, stdout=subprocess.PIPE,
                            stderr=subprocess.DEVNULL)
    return result.stdout if result.returncode == 0 else None


def clean(path, content):
    old = staged(path)
    return old if old is not None and authored(path, old) == authored(path, content) else content


def read_packet(stream):
    """One pkt-line, or None for a flush packet."""
    head = stream.read(4)
    if len(head) < 4:
        raise EOFError
    size = int(head, 16)
    return stream.read(size - 4) if size else None


def read_packets(stream):
    return list(iter(lambda: read_packet(stream), None))


def write_packets(stream, *packets):
    for packet in packets:
        stream.write(b'%04x' % (len(packet) + 4) + packet)
    stream.write(b'0000')
    stream.flush()


def process(source, target):
    """Git's long-running filter protocol (gitattributes, "Long Running Filter Process")."""
    read_packets(source)  # git-filter-client, version=2
    write_packets(target, b'git-filter-server\n', b'version=2\n')
    read_packets(source)  # Git's capabilities
    write_packets(target, b'capability=clean\n')
    while True:
        try:
            header = read_packets(source)
        except EOFError:
            return
        path = next(p for p in header if p.startswith(b'pathname='))[len(b'pathname='):].rstrip(b'\n').decode('utf-8')
        content = b''.join(read_packets(source))
        content = clean(path, content)
        write_packets(target, b'status=success\n')
        write_packets(target, *(content[i:i + 65516] for i in range(0, len(content), 65516)))
        write_packets(target)  # the status stays


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('command', choices=('install', 'uninstall', 'process'))
    command = parser.parse_args().command
    if command == 'process':
        process(sys.stdin.buffer, sys.stdout.buffer)
    elif command == 'install':
        subprocess.run(['git', 'config', '--local', f'filter.{NAME}.process', COMMAND], check=True)
        print('Installed for this clone and all its worktrees')
    else:
        subprocess.run(['git', 'config', '--local', '--remove-section', f'filter.{NAME}'], check=True)
        print('Removed')


if __name__ == '__main__':
    main()
