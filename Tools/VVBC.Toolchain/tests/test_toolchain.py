import importlib.util
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

SPEC = importlib.util.spec_from_file_location('vvbc_toolchain', Path(__file__).parents[1] / 'toolchain.py')
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)


class DirectPackageTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name) / 'repo'
        self.root.mkdir()
        for relative in (MODULE.CORE, MODULE.FIXTURE):
            shutil.copytree(MODULE.ROOT / relative, self.root / relative)
        self.tool = MODULE.Toolchain(self.root)
        self.compiler = Path(self.temp.name) / 'compiler'
        MODULE.write_json(self.compiler / 'package.json', {'name': MODULE.TSUKIMI, 'version': '0.11.0'})
        self.project = Path(self.temp.name) / 'consumer'
        self.write(self.project / 'ProjectSettings/ProjectVersion.txt', 'm_EditorVersion: 2022.3.22f1')
        MODULE.write_json(self.project / 'Packages/manifest.json', {'dependencies': {}})
        editor = 'Assets/VirtualVenueBaseballComponents/Editor'
        shutil.copytree(MODULE.ROOT / editor, self.root / editor)

    def write(self, path, text):
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding='utf-8')

    def test_packages_must_not_reference_project_assets(self):
        guid = 'c5c74505a5ec5e6469d8ad0742f6dc5a'
        self.write(self.root / 'Assets/VVBCPrivate/Mitt.png.meta', f'fileFormatVersion: 2\nguid: {guid}\n')
        self.tool.check()
        self.write(self.root / MODULE.ASSETS / 'Runtime/Mitt.mat', f'm_Texture: {{fileID: 2800000, guid: {guid}, type: 3}}')
        with self.assertRaisesRegex(ValueError, 'Mitt.mat -> Assets/VVBCPrivate/Mitt.png'):
            self.tool.check()

    def make_assets_package(self):
        assets = self.root / MODULE.ASSETS
        MODULE.write_json(assets / 'package.json', {'name': 'org.vvbc.assets', 'version': '0.0.1'})
        self.write(assets / 'Runtime/model.fbx', 'tracked model')
        subprocess.run(['git', 'init', '-q', str(assets)], check=True)
        subprocess.run(['git', '-C', str(assets), 'add', 'package.json', 'Runtime/model.fbx'], check=True)
        self.write(assets / 'Runtime/local-only.fbx', 'untracked')

    def test_declared_dependencies(self):
        self.assertEqual(self.tool.check()['vpmDependencies'], {
            MODULE.TSUKIMI: '0.11.0', 'com.vrchat.worlds': '3.10.6', 'org.vvbc.assets': '0.0.1',
            MODULE.VRCUI: '0.14.2', MODULE.LAUNCHPAD_ICONS: '0.14.1'})

    def test_runtime_baseline_references_pass(self):
        path = self.root / MODULE.RUNTIME / 'VVBC.Runtime.asmdef'
        asmdef = MODULE.read_json(path)
        asmdef['references'] = [
            'TsukimiCode.UdonTools.Runtime', 'UdonSharp.Runtime', 'VRC.Udon', 'Unity.TextMeshPro']
        MODULE.write_json(path, asmdef)
        self.tool.check()

    def test_additional_runtime_reference_passes(self):
        path = self.root / MODULE.RUNTIME / 'VVBC.Runtime.asmdef'
        asmdef = MODULE.read_json(path)
        asmdef['references'].append('VRC.SDKBase')
        MODULE.write_json(path, asmdef)
        self.tool.check()

    def test_each_missing_runtime_reference_is_rejected(self):
        path = self.root / MODULE.RUNTIME / 'VVBC.Runtime.asmdef'
        asmdef = MODULE.read_json(path)
        baseline = list(asmdef['references'])
        for reference in sorted(MODULE.REQUIRED_RUNTIME_REFERENCES):
            with self.subTest(reference=reference):
                asmdef['references'] = [r for r in baseline if r != reference]
                MODULE.write_json(path, asmdef)
                with self.assertRaisesRegex(ValueError, 'missing required references'):
                    self.tool.check()

    def test_absent_runtime_references_are_rejected(self):
        path = self.root / MODULE.RUNTIME / 'VVBC.Runtime.asmdef'
        asmdef = MODULE.read_json(path)
        del asmdef['references']
        MODULE.write_json(path, asmdef)
        with self.assertRaisesRegex(ValueError, 'missing required references'):
            self.tool.check()

    def test_runtime_development_references_are_rejected(self):
        path = self.root / MODULE.RUNTIME / 'VVBC.Runtime.asmdef'
        asmdef = MODULE.read_json(path)
        baseline = list(asmdef['references'])
        for reference in ('VVBC.Toolchain.Editor', 'UnityMCP.Editor', 'Unity.MCP.Runtime',
                          'jp.shiranui-isuzu.unity-mcp'):
            with self.subTest(reference=reference):
                asmdef['references'] = baseline + [reference]
                MODULE.write_json(path, asmdef)
                with self.assertRaisesRegex(ValueError, 'Development-only reference'):
                    self.tool.check()

    def test_missing_or_wrong_compiler_dependency(self):
        path = self.root / MODULE.CORE / 'package.json'
        for version in (None, '0.10.0'):
            data = MODULE.read_json(path)
            data['vpmDependencies'][MODULE.TSUKIMI] = version
            MODULE.write_json(path, data)
            with self.assertRaises(ValueError): self.tool.check()

    def test_extra_development_dependency(self):
        path = self.root / MODULE.CORE / 'package.json'
        data = MODULE.read_json(path)
        data['vpmDependencies']['jp.shiranui-isuzu.unity-mcp'] = '4.4.2'
        MODULE.write_json(path, data)
        with self.assertRaises(ValueError): self.tool.check()

    def test_upm_development_dependency_is_also_rejected(self):
        path = self.root / MODULE.CORE / 'package.json'
        data = MODULE.read_json(path)
        data['dependencies'] = {'development-only': 'file:../../Assets'}
        MODULE.write_json(path, data)
        with self.assertRaises(ValueError): self.tool.check()

    def test_forbidden_source_and_assembly_references(self):
        for name, source in [('Hidden.cs', 'using UnityMCP;'), ('Hidden.asmdef', '{"references":["VVBC.Toolchain.Editor"]}')]:
            path = self.root / MODULE.RUNTIME / name
            self.write(path, source)
            with self.assertRaises(ValueError): self.tool.check()
            path.unlink()

    def test_local_entry_on_synced_behaviour_is_rejected(self):
        path = self.root / MODULE.RUNTIME / 'Gameplay/Ball/StrikeZoneBehaviour.cs'
        source = path.read_text(encoding='utf-8-sig')
        marker = '    private bool SetHeight(float height)'
        self.assertIn(marker, source)
        # A getter, an underscore entry and a [NetworkCallable] entry pass; a plain action does not.
        self.write(path, source.replace(marker, '    public bool Probe() { return true; }\n'
                                        '    public void _Probe() { }\n'
                                        '    [NetworkCallable(maxEventsPerSecond: 2)]\n    public void ProbeEvent() { }\n'
                                        + marker))
        self.tool.check()
        self.write(path, source.replace(marker, '    public void Probe() { }\n' + marker))
        with self.assertRaisesRegex(ValueError, 'StrikeZoneBehaviour.Probe'):
            self.tool.check()

    def test_local_entry_on_unsynced_behaviour_passes(self):
        path = self.root / MODULE.RUNTIME / 'Gameplay/Ball/BatterBoxBehaviour.cs'
        source = path.read_text(encoding='utf-8-sig')
        self.write(path, source.rstrip().rstrip('}') + '    public void Probe() { }\n}\n')
        self.tool.check()

    def test_stored_sync_mode_must_match_the_declared_one(self):
        runtime = self.root / MODULE.RUNTIME
        self.write(runtime / 'SyncProbeBehaviour.cs',
                   '[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]\npublic partial class SyncProbeBehaviour : Base {}\n')
        self.write(runtime / 'TsukimiProgramAssets/SyncProbeBehaviour.asset.meta', 'fileFormatVersion: 2\nguid: 0123abcd\n')
        prefab = self.root / MODULE.CORE / 'Runtime/Prefabs/SyncProbe.prefab'
        block = ('%YAML 1.1\n--- !u!114 &1\nMonoBehaviour:\n  programSource: {fileID: 11400000, guid: 0123abcd, type: 2}\n'
                 '  _syncMethod: ')
        self.write(prefab, block + '2\n')
        self.assertIn(('Packages/org.vvbc.core/Runtime/Prefabs/SyncProbe.prefab', 'SyncProbeBehaviour', 2, 'Manual'),
                      self.tool.sync_mode_mismatches())
        with self.assertRaisesRegex(ValueError, 'SyncProbeBehaviour is Continuous, declared Manual'):
            self.tool.check_sync_modes()
        self.write(prefab, block + '3\n')
        self.assertFalse([m for m in self.tool.sync_mode_mismatches() if m[1] == 'SyncProbeBehaviour'])

    def test_no_variable_sync_must_not_be_stored_as_none(self):
        runtime = self.root / MODULE.RUNTIME
        self.write(runtime / 'EventProbeBehaviour.cs',
                   '[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]\n'
                   'public partial class EventProbeBehaviour : Base {}\n')
        self.write(runtime / 'TsukimiProgramAssets/EventProbeBehaviour.asset.meta', 'fileFormatVersion: 2\nguid: 4567cdef\n')
        scene = self.root / 'Assets/VirtualVenueBaseballComponents/Scene/EventProbe.unity'
        block = ('%YAML 1.1\n--- !u!114 &1\nMonoBehaviour:\n  programSource: {fileID: 11400000, guid: 4567cdef, type: 2}\n'
                 '  _syncMethod: ')
        self.write(scene, block + '1\n')
        self.assertIn(('Assets/VirtualVenueBaseballComponents/Scene/EventProbe.unity', 'EventProbeBehaviour', 1,
                       'NoVariableSync'), self.tool.sync_mode_mismatches())
        with self.assertRaisesRegex(ValueError, 'EventProbeBehaviour is None, declared NoVariableSync'):
            self.tool.check_sync_modes()
        for stored in ('0', '2', '3'):
            self.write(scene, block + stored + '\n')
            self.assertFalse([m for m in self.tool.sync_mode_mismatches() if m[1] == 'EventProbeBehaviour'])

    def test_many_fixed_size_synced_fields_need_a_synced_array(self):
        path = self.root / MODULE.RUNTIME / 'DeliveryProbeBehaviour.cs'
        part = self.root / MODULE.RUNTIME / 'DeliveryProbeBehaviour.Part.cs'
        head = 'public partial class DeliveryProbeBehaviour : Base\n{\n'
        floats = '    [UdonSynced] private float ' + ', '.join(f'_f{i} = 1f' for i in range(26)) + ';\n'
        self.write(path, head + floats + '}\n')
        self.tool.check_sync_delivery()
        # Fields of every part of the class count, and so do those of its base class.
        self.write(part, head + '    // [UdonSynced] private string _old;\n    [UdonSynced, HideInInspector] public int extra;\n}\n')
        with self.assertRaisesRegex(ValueError, r'DeliveryProbeBehaviour \(27 units\)'):
            self.tool.check()
        for carrier in ('private bool[] _carrier = new bool[0];', 'private string _carrier = "";'):
            self.write(part, head + '    [UdonSynced] public int extra;\n    [UdonSynced] ' + carrier + '\n}\n')
            self.tool.check_sync_delivery()
        self.write(part, 'public partial class DerivedProbeBehaviour : DeliveryProbeBehaviour\n{\n'
                         '    [UdonSynced] private Vector3 _v = new Vector3(0f, 1f, 2f);\n}\n')
        with self.assertRaisesRegex(ValueError, r'DerivedProbeBehaviour \(29 units\)'):
            self.tool.check_sync_delivery()

    def test_duplicate_development_source(self):
        self.write(self.root / 'Assets/VirtualVenueBaseballComponents/Scripts/Example.cs', 'class Example {}')
        with self.assertRaises(ValueError): self.tool.check()

    def test_generated_udonsharp_rejected(self):
        self.write(self.root / MODULE.RUNTIME / 'Example.cs', 'class Example : global::UdonSharp.UdonSharpBehaviour {}')
        with self.assertRaises(ValueError): self.tool.check()

    def test_fixture_binding_rejected(self):
        asset = self.root / MODULE.FIXTURE / 'TsukimiProgramAssets/ToolchainFixtureBehaviour.asset'
        self.write(asset, 'sourceCsScript: {guid: wrong}')
        with self.assertRaises(ValueError): self.tool.check()

    def test_fixture_roundtrip_preserves_guids_and_production_files(self):
        self.tool.fixture(True)
        for source, relative in self.tool.fixture_files():
            self.assertEqual(source.read_bytes(), (self.root / relative).read_bytes())
        self.write(self.root / MODULE.RUNTIME / 'TsukimiProgramAssets/Production.asset', 'production')
        with self.assertRaises(ValueError): self.tool.check()  # fixture cannot ship
        self.tool.fixture(False)
        self.assertFalse((self.root / MODULE.RUNTIME / '__ToolchainFixture').exists())
        self.assertTrue((self.root / MODULE.RUNTIME / 'TsukimiProgramAssets/Production.asset').exists())

    def test_edited_fixture_blocks_cleanup_before_any_deletion(self):
        self.tool.fixture(True)
        files = list(self.tool.fixture_files())
        self.write(self.root / files[-1][1], 'edited')
        with self.assertRaises(ValueError): self.tool.fixture(False)
        for _, relative in files: self.assertTrue((self.root / relative).exists())

    def test_compiled_cache_allowed_but_source_rebinding_rejected(self):
        self.tool.fixture(True)
        asset = self.root / MODULE.RUNTIME / 'TsukimiProgramAssets/ToolchainFixtureBehaviour.asset'
        self.write(asset, asset.read_text() + '\ncache: changed\n')
        self.tool.fixture(False)
        self.tool.fixture(True)
        self.write(asset, 'sourceCsScript: {guid: wrong}')
        with self.assertRaises(ValueError): self.tool.fixture(False)

    def test_consumer_package_has_no_fixture_or_development_assets(self):
        self.make_assets_package()
        self.tool.consumer_prepare(self.project, 'package', self.compiler)
        self.assertFalse((self.project / MODULE.RUNTIME / '__ToolchainFixture').exists())
        self.assertFalse((self.project / 'Assets/VirtualVenueBaseballComponents').exists())
        manifest = MODULE.read_json(self.project / 'Packages/manifest.json')
        self.assertEqual(manifest['dependencies'][MODULE.TSUKIMI], 'file:' + self.compiler.as_posix())
        self.assertFalse((self.project / 'Packages' / MODULE.TSUKIMI).exists())
        self.assertTrue((self.project / MODULE.ASSETS / 'Runtime/model.fbx').exists())
        self.assertFalse((self.project / MODULE.ASSETS / 'Runtime/local-only.fbx').exists())
        with self.assertRaises(ValueError): self.tool.consumer_prepare(self.project, 'package', self.compiler)

    def test_fixture_consumer_compiles_package_sources(self):
        self.make_assets_package()
        self.tool.consumer_prepare(self.project, 'fixture', self.compiler)
        for source, relative in self.tool.fixture_files():
            self.assertEqual(source.read_bytes(), (self.project / relative).read_bytes())
        request = MODULE.read_json(self.project / 'Assets/__VVBCValidation/request.json')
        self.assertTrue(request['requireClean'])
        self.assertEqual(request['scope'], 'fixture')

    def test_fixture_is_added_to_a_validated_package_consumer_once(self):
        self.make_assets_package()
        with self.assertRaises(ValueError): self.tool.consumer_add_fixture(self.project)
        self.tool.consumer_prepare(self.project, 'package', self.compiler)
        self.tool.consumer_add_fixture(self.project)
        for source, relative in self.tool.fixture_files():
            self.assertEqual(source.read_bytes(), (self.project / relative).read_bytes())
        request = MODULE.read_json(self.project / 'Assets/__VVBCValidation/request.json')
        self.assertEqual(request, {'requireClean': True, 'scope': 'fixture'})
        with self.assertRaises(ValueError): self.tool.consumer_add_fixture(self.project)

    def test_wrong_installed_compiler_is_rejected_before_copy(self):
        MODULE.write_json(self.compiler / 'package.json', {'name': MODULE.TSUKIMI, 'version': '0.9.0'})
        with self.assertRaises(ValueError): self.tool.consumer_prepare(self.project, 'package', self.compiler)
        self.assertFalse((self.project / MODULE.CORE).exists())

    def test_consumer_cannot_be_inside_repository(self):
        with self.assertRaises(ValueError): self.tool.consumer_prepare(self.root / 'consumer', 'package', self.compiler)

    def test_consumer_cannot_capture_temporary_fixture(self):
        self.make_assets_package()
        self.tool.fixture(True)
        with self.assertRaises(ValueError): self.tool.consumer_prepare(self.project, 'fixture', self.compiler)


if __name__ == '__main__':
    unittest.main()
