"""Create, set up and remove worktrees of the development project with their submodules.

See docs/development/worktrees.md.
"""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[2]
PRIVATE = 'Assets/VVBCPrivate'
MAIN = 'main'  # --library without a path: the main worktree
# Entries under Assets/ that Unity, the SDK or the compilers write again by themselves.
GENERATED = {'SerializedUdonPrograms', 'TextMesh Pro', 'UdonSharp', 'AVProVideo', 'XR'}


# Untracked, but tracked files refer to them by GUID: Unity would write them again with other GUIDs
# (Udon programs) or only after a manual import (TextMesh Pro).
COPIED = ('SerializedUdonPrograms', 'TextMesh Pro')

# Left out of a copied Library: build state with absolute paths, a process id, temporary files and
# the simulation results of the other worktree.
LIBRARY_SKIPPED_FOLDERS = ('Bee', 'TempArtifacts', 'VVBC')
LIBRARY_SKIPPED_FILES = ('ilpp.pid', 'EditorInstance.json')


def git(folder, *args, check=True):
    result = subprocess.run(['git', '-c', 'core.quotepath=off', '-C', str(folder), *args], check=False,
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE, encoding='utf-8', errors='replace')
    if check and result.returncode:
        raise ValueError(f'git {" ".join(args)}: {result.stderr.strip()}')
    return result.stdout.rstrip('\n')


def main_worktree(folder):
    return Path(git(folder, 'worktree', 'list', '--porcelain', '-z').split('\0')[0][len('worktree '):])


def submodules(folder):
    listing = git(folder, 'config', '-f', '.gitmodules', '--get-regexp', r'\.path$', check=False)
    return [line.split(' ', 1)[1] for line in listing.splitlines()]


def initialized(folder, path):
    return (Path(folder) / path / '.git').exists()


def unity_open(folder):
    return (Path(folder) / 'Temp/UnityLockfile').exists()


def copy_library(source, folder):
    """Give a worktree the import and compile cache of another one, whose Unity must be closed."""
    source, folder = Path(source).resolve(), Path(folder).resolve()
    origin, target = source / 'Library', folder / 'Library'
    if source == folder:
        raise ValueError('The Library must come from another worktree')
    if not (origin / 'ArtifactDB').is_file():
        raise ValueError(f'No Unity Library to copy in {source}')
    if target.exists():
        raise ValueError(f'{target} already exists; delete it first to replace it')
    for project in (source, folder):
        if unity_open(project):
            raise ValueError(f'Close Unity first: {project} (after a crash, delete Temp/UnityLockfile)')
    print(f'copy Library from {source}', flush=True)
    # Unity never sees a half copied Library: it gets its name when it is complete.
    partial = folder / 'Library.partial'
    if partial.exists():
        shutil.rmtree(partial)
    if os.name == 'nt':
        result = subprocess.run(
            ['robocopy', str(origin), str(partial), '/E', '/MT:16', '/COPY:DAT', '/DCOPY:DAT', '/R:1', '/W:1',
             '/NFL', '/NDL', '/NJH', '/NJS', '/NP',
             '/XD', *(str(origin / name) for name in LIBRARY_SKIPPED_FOLDERS),
             '/XF', *(str(origin / name) for name in LIBRARY_SKIPPED_FILES)], stdout=subprocess.DEVNULL)
        if result.returncode >= 8:  # robocopy: below 8 is success
            raise ValueError(f'robocopy failed ({result.returncode}); {partial} is incomplete')
    else:
        skipped = LIBRARY_SKIPPED_FOLDERS + LIBRARY_SKIPPED_FILES
        shutil.copytree(origin, partial,
                        ignore=lambda path, names: [n for n in names if Path(path) == origin and n in skipped])
    if unity_open(source):
        raise ValueError(f'Unity was opened in {source} during the copy; delete {partial} and try again')
    partial.rename(target)


def setup(folder, private=True, packages=True, library=None):
    """Fill the submodules and restore the VPM packages of a worktree or clone."""
    folder = Path(folder).resolve()
    source = main_worktree(folder)
    library_source = source if library == MAIN else library
    for path in submodules(folder):
        if path == PRIVATE and not private:
            continue
        args = ['submodule', 'update', '--init']
        if path == PRIVATE:
            args.append('--checkout')  # .gitmodules says update = none, so that a public clone skips it
        if source.resolve() != folder and initialized(source, path) and not initialized(folder, path):
            # Borrow the objects (Git LFS follows this too) instead of downloading them again.
            args += ['--reference', git(source / path, 'rev-parse', '--absolute-git-dir')]
        print(f'submodule {path}', flush=True)
        git(folder, *args, '--', path)
    for name in COPIED:
        origin, target = source / 'Assets' / name, folder / 'Assets' / name
        if source.resolve() != folder and origin.is_dir() and not target.exists():
            print(f'copy Assets/{name}', flush=True)
            shutil.copytree(origin, target)
            shutil.copyfile(f'{origin}.meta', f'{target}.meta')
    if packages:
        tool = shutil.which('vrc-get')
        if not tool:
            raise ValueError('vrc-get is not installed; restore the VPM packages with the Creator Companion')
        print('VPM packages', flush=True)
        subprocess.run([tool, 'resolve', '--project', str(folder)], check=True)
    if library_source:
        copy_library(library_source, folder)


def removal_problems(folder):
    """What would be lost if the worktree were deleted."""
    folder = Path(folder).resolve()
    problems = []
    if unity_open(folder):
        problems.append('Unity has the project open (Temp/UnityLockfile)')
    status = git(folder, 'status', '--porcelain', '--ignore-submodules=all')
    if status:
        problems.append('uncommitted changes:\n' + status)
    if git(folder, 'rev-list', '-n', '1', 'HEAD', '--not', '--branches', '--remotes', '--tags'):
        problems.append('HEAD has commits that no branch, remote branch or tag contains')
    for path in submodules(folder):
        if not initialized(folder, path):
            continue
        status = git(folder / path, 'status', '--porcelain')
        if status:
            problems.append(f'uncommitted changes in {path}:\n{status}')
        # The Git data of a submodule belongs to this worktree and is deleted with it.
        if git(folder / path, 'rev-list', '-n', '1', 'HEAD', '--all', '--not', '--remotes'):
            problems.append(f'commits or stashes in {path} that are not pushed')
    ignored = git(folder, 'ls-files', '--others', '--ignored', '--exclude-standard', '--directory', '--', 'Assets')
    local = sorted({name for name in (line.split('/')[1] for line in ignored.splitlines())
                    if (name[:-5] if name.endswith('.meta') else name) not in GENERATED})
    if local:
        problems.append('ignored local files under Assets: ' + ', '.join(local))
    return problems


def add(folder, branch, base, private, packages, library=None):
    folder = Path(folder).resolve()
    if library:
        source = main_worktree(ROOT) if library == MAIN else Path(library)
        if unity_open(source):
            raise ValueError(f'Close Unity first: {source} (after a crash, delete Temp/UnityLockfile)')
    git(ROOT, 'fetch', 'origin')
    if git(ROOT, 'rev-parse', '--verify', '--quiet', 'refs/heads/' + branch, check=False):
        git(ROOT, 'worktree', 'add', str(folder), branch)
    else:
        git(ROOT, 'worktree', 'add', '--no-track', '-b', branch, str(folder), base)
    setup(folder, private, packages, library)
    print(f'Ready: {folder} ({branch})')


def remove(folder, force):
    folder = Path(folder).resolve()
    source = main_worktree(folder)
    if source.resolve() == folder:
        raise ValueError('Refusing to remove the main worktree')
    if Path(git(folder, 'rev-parse', '--show-toplevel')).resolve() != folder:
        raise ValueError(f'Not the root of a worktree: {folder}')
    problems = removal_problems(folder)
    if problems and not force:
        raise ValueError('The worktree still holds work (--force deletes it):\n- ' + '\n- '.join(problems))
    # Git asks for --force whenever a worktree contains submodules; the checks above replace its own.
    git(source, 'worktree', 'remove', '--force', str(folder))
    print(f'Removed: {folder}')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest='command', required=True)
    for name in ('add', 'setup'):
        command = commands.add_parser(name)
        command.add_argument('path', type=Path)
        command.add_argument('--no-private', action='store_true', help='leave the private assets out')
        command.add_argument('--no-packages', action='store_true', help='do not restore the VPM packages')
        command.add_argument('--library', nargs='?', const=MAIN, metavar='WORKTREE',
                             help='copy the Library of this worktree (default: the main one); its Unity must be closed')
        if name == 'add':
            command.add_argument('-b', '--branch', required=True, help='existing or new branch')
            command.add_argument('--base', default='origin/main', help='start of a new branch')
    command = commands.add_parser('remove')
    command.add_argument('path', type=Path)
    command.add_argument('--force', action='store_true', help='delete work that is not saved elsewhere too')
    args = parser.parse_args()
    try:
        if args.command == 'add':
            add(args.path, args.branch, args.base, not args.no_private, not args.no_packages, args.library)
        elif args.command == 'setup':
            setup(args.path, not args.no_private, not args.no_packages, args.library)
        else:
            remove(args.path, args.force)
    except (ValueError, OSError, subprocess.CalledProcessError) as error:
        print(f'FAIL: {error}', file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    sys.exit(main())
