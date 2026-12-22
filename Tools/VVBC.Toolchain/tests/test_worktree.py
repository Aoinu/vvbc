import importlib.util
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest import mock

SPEC = importlib.util.spec_from_file_location('vvbc_worktree', Path(__file__).parents[1] / 'worktree.py')
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)


class WorktreeTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(ignore_cleanup_errors=True)
        self.addCleanup(temp.cleanup)
        self.base = Path(temp.name).resolve()
        settings = {'protocol.file.allow': 'always', 'user.name': 'test', 'user.email': 'test@example.invalid'}
        env = {'GIT_CONFIG_COUNT': str(len(settings))}
        for index, (key, value) in enumerate(settings.items()):
            env[f'GIT_CONFIG_KEY_{index}'] = key
            env[f'GIT_CONFIG_VALUE_{index}'] = value
        patch = mock.patch.dict(os.environ, env)
        patch.start()
        self.addCleanup(patch.stop)
        self.private = self.base / 'private'
        self.repo(self.private, {'model.fbx': 'model'})
        self.main = self.base / 'main'
        self.repo(self.main, {'Assets/.gitignore': '/*\n!/.gitignore\n!/VVBCPrivate/\n'})
        self.git(self.main, 'submodule', 'add', '-f', self.private.as_posix(), MODULE.PRIVATE)
        self.git(self.main, 'config', '-f', '.gitmodules', f'submodule.{MODULE.PRIVATE}.update', 'none')
        self.git(self.main, 'add', '.gitmodules')
        self.git(self.main, 'commit', '-qm', 'submodule')
        self.tree = self.base / 'tree'
        self.git(self.main, 'worktree', 'add', '-b', 'work', str(self.tree))

    def git(self, folder, *args):
        return MODULE.git(folder, *args)

    def repo(self, folder, files):
        folder.mkdir()
        self.git(folder, 'init', '-q', '-b', 'main')
        for name, text in files.items():
            (folder / name).parent.mkdir(parents=True, exist_ok=True)
            (folder / name).write_text(text)
        self.git(folder, 'add', '-A')
        self.git(folder, 'commit', '-qm', 'start')

    def test_public_clone_skips_private_assets(self):
        clone = self.base / 'clone'
        subprocess.run(['git', 'clone', '-q', '--recurse-submodules', str(self.main), str(clone)], check=True,
                       stderr=subprocess.DEVNULL)
        self.assertFalse(MODULE.initialized(clone, MODULE.PRIVATE))

    def test_setup_fills_private_assets_only_when_asked(self):
        MODULE.setup(self.tree, private=False, packages=False)
        self.assertFalse(MODULE.initialized(self.tree, MODULE.PRIVATE))
        MODULE.setup(self.tree, packages=False)
        self.assertTrue((self.tree / MODULE.PRIVATE / 'model.fbx').is_file())

    def test_setup_copies_generated_assets_with_their_guids(self):
        programs = self.main / 'Assets/SerializedUdonPrograms'
        programs.mkdir()
        (programs / 'a.asset').write_text('program')
        Path(f'{programs}.meta').write_text('guid: 1')
        MODULE.setup(self.tree, private=False, packages=False)
        self.assertEqual((self.tree / 'Assets/SerializedUdonPrograms/a.asset').read_text(), 'program')
        self.assertTrue((self.tree / 'Assets/SerializedUdonPrograms.meta').is_file())
        self.assertEqual(MODULE.removal_problems(self.tree), [])

    def library(self):
        library = self.main / 'Library'
        for name in ('ArtifactDB', 'ilpp.pid', 'Artifacts/00/a', 'Artifacts/Bee/kept', 'Bee/a.dag', 'VVBC/run.json'):
            (library / name).parent.mkdir(parents=True, exist_ok=True)
            (library / name).write_text(name)
        return library

    def test_setup_copies_the_library(self):
        self.library()
        MODULE.setup(self.tree, private=False, packages=False, library=MODULE.MAIN)
        copied = {p.relative_to(self.tree / 'Library').as_posix() for p in (self.tree / 'Library').rglob('*') if p.is_file()}
        self.assertEqual(copied, {'ArtifactDB', 'Artifacts/00/a', 'Artifacts/Bee/kept'})
        self.assertFalse((self.tree / 'Library.partial').exists())
        with self.assertRaisesRegex(ValueError, 'already exists'):
            MODULE.copy_library(self.main, self.tree)

    def test_does_not_copy_the_library_of_an_open_project(self):
        self.library()
        (self.main / 'Temp').mkdir()
        (self.main / 'Temp/UnityLockfile').write_text('')
        with self.assertRaisesRegex(ValueError, 'Close Unity first'):
            MODULE.copy_library(self.main, self.tree)
        self.assertFalse((self.tree / 'Library').exists())

    def test_removes_a_clean_worktree(self):
        MODULE.setup(self.tree, packages=False)
        MODULE.remove(self.tree, False)
        self.assertFalse(self.tree.exists())
        self.assertTrue((self.main / MODULE.PRIVATE / 'model.fbx').is_file())

    def test_refuses_to_lose_work(self):
        MODULE.setup(self.tree, packages=False)
        private = self.tree / MODULE.PRIVATE
        (private / 'model.fbx').write_text('edited')
        with self.assertRaisesRegex(ValueError, 'uncommitted changes in'):
            MODULE.remove(self.tree, False)
        self.git(private, 'commit', '-qam', 'edit')
        with self.assertRaisesRegex(ValueError, 'not pushed'):
            MODULE.remove(self.tree, False)
        self.assertTrue(self.tree.exists())

    def test_refuses_to_lose_local_assets(self):
        MODULE.setup(self.tree, packages=False)
        for name in ('SerializedUdonPrograms', 'Sketch'):
            (self.tree / 'Assets' / name).mkdir()
            (self.tree / 'Assets' / name / 'a.asset').write_text('x')
        with self.assertRaisesRegex(ValueError, 'under Assets: Sketch$'):
            MODULE.remove(self.tree, False)

    def test_refuses_the_main_worktree(self):
        with self.assertRaisesRegex(ValueError, 'main worktree'):
            MODULE.remove(self.main, True)


if __name__ == '__main__':
    unittest.main()
