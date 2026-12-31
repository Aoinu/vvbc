import importlib.util
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

TOOLS = Path(__file__).resolve().parents[1]
ROOT = TOOLS.parents[1]
SPEC = importlib.util.spec_from_file_location('generated_diff', TOOLS / 'generated_diff.py')
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)

ASSET = 'Packages/org.vvbc.core/Runtime/TsukimiProgramAssets/Sample.asset'
SCENE = 'Assets/VirtualVenueBaseballComponents/Scene/Ballpark.unity'


def asset(fingerprint='aaaa', guid='1111', size=10):
    return (f'MonoBehaviour:\n  serializedUdonProgramAsset: {{fileID: 11400000, guid: {guid},\n    type: 2}}\n'
            f'  udonAssembly: "x"\n  sourceFingerprint: {fingerprint}\n  optBytesAfter: {size}\n')


def override(path, value='', reference='{fileID: 0}'):
    return (f'    - target: {{fileID: 5, guid: 77,\n        type: 3}}\n      propertyPath: {path}\n'
            f'      value: {value}\n      objectReference: {reference}\n')


def scene(*overrides, stripped=''):
    return ('--- !u!1001 &1\nPrefabInstance:\n  m_Modification:\n    m_Modifications:\n' + ''.join(overrides) +
            '    m_RemovedComponents: []\n' + stripped + '--- !u!1 &9\nGameObject:\n  m_Name: Last\n')


class GeneratedDiffTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.git('init', '-q')
        for name, value in (('user.name', 't'), ('user.email', 't@example.invalid'), ('core.autocrlf', 'false'),
                            (f'filter.{MODULE.NAME}.process',
                             f'"{Path(sys.executable).as_posix()}" "{(TOOLS / "generated_diff.py").as_posix()}" process')):
            self.git('config', name, value)
        # The repository's own rules, so that the test covers their paths too.
        rules = [line for line in (ROOT / '.gitattributes').read_text(encoding='utf-8').splitlines() if MODULE.NAME in line]
        self.write('.gitattributes', '\n'.join(rules) + '\n')
        self.write(ASSET, asset())
        self.write(SCENE, scene(override('m_LocalPosition.x', '1'), override("serializedProgramAsset", '', '{fileID: 1}')))
        self.commit('base')

    def git(self, *args):
        return subprocess.run(['git', '-C', str(self.root), *args], check=True, stdout=subprocess.PIPE,
                              stderr=subprocess.PIPE, encoding='utf-8').stdout

    def write(self, path, text):
        file = self.root / path
        file.parent.mkdir(parents=True, exist_ok=True)
        file.write_bytes(text.encode())

    def commit(self, message):
        self.git('add', '-A')
        self.git('commit', '-qm', message)

    def changed(self):
        return [line[3:] for line in self.git('status', '--porcelain').splitlines()]

    def test_generated_values_of_a_program_asset_are_hidden_and_stay_on_disk(self):
        self.write(ASSET, asset(fingerprint='bbbb', guid='2222'))
        self.assertEqual(self.changed(), [])
        self.assertEqual((self.root / ASSET).read_text(encoding='utf-8'), asset(fingerprint='bbbb', guid='2222'))

    def test_a_changed_program_is_shown_and_committed_whole(self):
        self.write(ASSET, asset(fingerprint='bbbb', size=11))
        self.assertEqual(self.changed(), [ASSET])
        self.commit('program')
        self.assertEqual(self.git('show', f'HEAD:{ASSET}'), asset(fingerprint='bbbb', size=11))

    def test_what_a_build_writes_into_the_scene_is_hidden(self):
        self.write(SCENE, scene(
            override('PlayerPersistence.Array.size', '3'), override('PlayerPersistence.Array.data[2]', '', '{fileID: 40}'),
            override('DynamicMaterials.Array.data[0]', '', '{fileID: 2100000, guid: 88,\n        type: 2}'),
            override('m_LocalPosition.x', '1'), override('serializedProgramAsset', '', '{fileID: 2}'),
            stripped='--- !u!114 &40 stripped\nMonoBehaviour:\n  m_Name: \n'))
        # Git does not ask a filter when the length differs; an add stages nothing and records the length.
        self.git('add', SCENE)
        self.assertEqual(self.changed(), [])
        file = self.root / SCENE
        self.write(SCENE, file.read_text(encoding='utf-8').replace('fileID: 2}', 'fileID: 3}'))
        self.assertEqual(self.changed(), [])

    def test_scene_edits_and_network_ids_are_shown(self):
        base = override("serializedProgramAsset", '', '{fileID: 1}')
        for edit in (scene(override('m_LocalPosition.x', '2'), base),
                     scene(override('m_LocalPosition.x', '1'), base, override('NetworkIDs.Array.data[0].ID', '12')),
                     scene(override('m_LocalPosition.x', '1'), base, override('serializedProgramAssetOther', '1')),
                     scene(override('m_LocalPosition.x', '1'), base).replace('Last', 'Renamed')):
            self.write(SCENE, edit)
            self.assertEqual(self.changed(), [SCENE])

    def test_an_update_goes_through_over_hidden_values(self):
        self.git('checkout', '-qb', 'other')
        self.write(ASSET, asset(fingerprint='cccc', size=12))
        self.commit('other')
        self.git('checkout', '-q', '-')
        self.write(ASSET, asset(fingerprint='bbbb'))
        self.git('merge', '-q', 'other')
        self.assertEqual((self.root / ASSET).read_text(encoding='utf-8'), asset(fingerprint='cccc', size=12))
        self.assertEqual(self.changed(), [])

    def test_large_new_files_pass_unchanged(self):
        path = ASSET.replace('Sample', 'Large')
        self.write(path, asset() + '  text: é\n' * 30000)
        self.commit('large')
        self.assertEqual(self.git('show', f'HEAD:{path}'), asset() + '  text: é\n' * 30000)


if __name__ == '__main__':
    unittest.main()
