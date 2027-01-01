"""Static T# package validation and isolated consumer preparation (no compiler copying)."""
import argparse
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[2]
CORE = 'Packages/org.vvbc.core'
RUNTIME = CORE + '/Runtime'
FIXTURE = 'Tools/VVBC.Toolchain/Fixtures'
TSUKIMI = 'com.tsukimicode.udon-tools'
ASSETS = 'Packages/org.vvbc.assets'
VRCUI = 'black.kit.vrcui'
LAUNCHPAD_ICONS = 'black.kit.launchpadicons'
REQUIRED_RUNTIME_REFERENCES = {'TsukimiCode.UdonTools.Runtime', 'UdonSharp.Runtime', 'VRC.Udon', 'Unity.TextMeshPro'}
# Exported by the compiler under their event names (_start, _update, ...), not under these.
# Networking.SyncType as UdonBehaviour._syncMethod stores it, by the declared BehaviourSyncMode.
SYNC_METHODS = {'None': 1, 'Continuous': 2, 'Manual': 3}
# NoVariableSync leaves the stored mode to the component; only None breaks it (VRChat drops every
# network event sent to a None UdonBehaviour: "Unable to send network event ... SyncType 'None'").
NO_VARIABLE_SYNC = 'NoVariableSync'
# Tracked development scenes and prefabs (Ballpark, its prefabs, the simulation scene).
DEVELOPMENT_SCENES = 'Assets/VirtualVenueBaseballComponents'
# Written by the SDK and TextMesh Pro in every project that uses the packages.
GENERATED_ASSETS = ('SerializedUdonPrograms', 'TextMesh Pro')
SERIALIZED = {'.anim', '.asset', '.controller', '.mat', '.overrideController', '.prefab', '.unity', '.meta'}
# Largest layout of fixed-size synced fields seen to arrive without a synced array or string (26 float),
# in 4-byte units; a type not listed counts as one unit.
SYNC_UNITS_LIMIT = 26
SYNC_UNITS = {'double': 2, 'long': 2, 'ulong': 2, 'Vector2': 2, 'Vector3': 3, 'Vector4': 4, 'Quaternion': 4, 'Color': 4}
UNITY_EVENTS = {'Start', 'Update', 'LateUpdate', 'FixedUpdate', 'OnEnable', 'OnDisable', 'OnDestroy'}


def read_json(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def write_json(path, value):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, indent=2) + '\n', encoding='utf-8')


class Toolchain:
    def __init__(self, root=ROOT):
        self.root = Path(root).resolve()

    @staticmethod
    def source_reference(path):
        return next(line.strip() for line in path.read_text(encoding='utf-8-sig').splitlines()
                    if line.strip().startswith('sourceCsScript:'))

    def check(self):
        metadata = read_json(self.root / CORE / 'package.json')
        if metadata['name'] != 'org.vvbc.core' or metadata['vpmDependencies'] != {
                'com.vrchat.worlds': '3.10.7', TSUKIMI: '0.11.0', 'org.vvbc.assets': '0.0.1', VRCUI: '0.14.2',
                LAUNCHPAD_ICONS: '0.14.1'}:
            raise ValueError('Core must declare exactly the verified Worlds/Tsukimi/assets/VRCUI/icon dependencies')
        if metadata.get('dependencies'):
            raise ValueError('Core dependencies are resolved through its reviewed VPM declarations')
        asmdef = read_json(self.root / RUNTIME / 'VVBC.Runtime.asmdef')
        if asmdef['name'] != 'VVBC.Runtime':
            raise ValueError('Runtime assembly must be named VVBC.Runtime')
        missing = REQUIRED_RUNTIME_REFERENCES - set(asmdef.get('references', []))
        if missing:
            raise ValueError('Runtime assembly is missing required references: ' + ', '.join(sorted(missing)))
        if list((self.root / RUNTIME).rglob('*.UdonSharpAssembly.asset')):
            raise ValueError('T# runtime must not be registered as UdonSharp input')
        if (self.root / RUNTIME / '__ToolchainFixture').exists():
            raise ValueError('Temporary fixture deployment must not enter the production snapshot')
        scripts = self.root / 'Assets/VirtualVenueBaseballComponents/Scripts'
        if scripts.exists() and list(scripts.rglob('*.cs')):
            raise ValueError('Runtime sources belong in core, not development Assets/Scripts')
        for path in (self.root / CORE).rglob('*'):
            if not path.is_file() or path.suffix not in ('.cs', '.asmdef', '.asmref', '.json', '.asset'):
                continue
            value = path.read_text(encoding='utf-8-sig')
            if re.search(r'UnityMCP|Unity\.MCP|VirtualVenueBaseballComponents|VVBC\.Toolchain|Assets/|jp\.shiranui-isuzu', value, re.I):
                raise ValueError(f'Development-only reference in package: {path}')
            if path.suffix == '.cs' and re.search(r':\s*(?:global::)?(?:UdonSharp\.)?UdonSharpBehaviour', value):
                raise ValueError(f'UdonSharp implementation in T# package: {path}')
        source = self.root / FIXTURE / 'Source/Toolchain/ToolchainFixtureBehaviour.cs'
        asset = self.root / FIXTURE / 'TsukimiProgramAssets/ToolchainFixtureBehaviour.asset'
        guid = re.search(r'^guid: ([a-f0-9]{32})$', Path(str(source) + '.meta').read_text(), re.M).group(1)
        if f'guid: {guid}' not in self.source_reference(asset):
            raise ValueError('Fixture Program Asset/source GUID mismatch')
        self.check_local_entries()
        self.check_sync_modes()
        self.check_sync_delivery()
        self.check_project_references()
        return metadata

    def check_project_references(self):
        """The packages reference nothing under Assets/ (docs/development/worktrees.md).

        Assets/ holds the private submodule and local files, which a public clone does not have. Only
        files present in this checkout can be recognized, so CI cannot find these references.
        """
        project = {}
        assets = self.root / 'Assets'
        for meta in assets.rglob('*.meta'):
            relative = meta.relative_to(self.root).as_posix()[:-len('.meta')]
            if relative.split('/')[1] in GENERATED_ASSETS:
                continue
            guid = re.search(r'^guid: ([a-f0-9]{32})', meta.read_text(encoding='utf-8-sig'), re.M)
            if guid:
                project[guid.group(1)] = relative
        problems = set()
        for package in (CORE, ASSETS):
            for path in (self.root / package).rglob('*'):
                # Program Assets are compiler output and by far the largest files of the package.
                if path.suffix not in SERIALIZED or path.parent.name == 'TsukimiProgramAssets' or not path.is_file():
                    continue
                for guid in re.findall(rb'guid: ([a-f0-9]{32})', path.read_bytes()):
                    target = project.get(guid.decode())
                    if target:
                        problems.add(f'{path.relative_to(self.root).as_posix()} -> {target}')
        if problems:
            raise ValueError('Packages reference project assets: ' + ', '.join(sorted(problems)))

    def check_local_entries(self):
        """A synced Behaviour exports no local action under a network-callable name.

        VRChat runs any exported entry whose name does not start with an underscore when another
        client sends that name, [NetworkCallable] or not (docs/development/udon-pitfall-hardening.md,
        A3). A public parameterless void method on a Behaviour whose sync mode is not None is
        therefore either a network entry ([NetworkCallable], which checks its caller) or starts
        with an underscore. Methods that return a value are getters by convention and not checked.
        """
        classes = {}
        for path in sorted((self.root / RUNTIME).rglob('*.cs')):
            if path.name.endswith('.Tests.cs'):
                continue
            text = path.read_text(encoding='utf-8-sig')
            for match in re.finditer(r'^(?:\[[^\n]*\]\s*)*public\s+(abstract\s+)?partial\s+class\s+(\w+)(\s*:\s*\w+)?',
                                     text, re.M):
                entry = classes.setdefault(match.group(2), {'texts': [], 'behaviour': False, 'abstract': False,
                                                            'mode': None})
                entry['texts'].append((path, text))
                entry['abstract'] |= bool(match.group(1))
                entry['behaviour'] |= bool(match.group(3)) and match.group(3).strip(' :').endswith('Behaviour')
                mode = re.search(r'\[UdonBehaviourSyncMode\(BehaviourSyncMode\.(\w+)\)\]', text)
                if mode:
                    entry['mode'] = mode.group(1)
        problems = []
        for name, entry in sorted(classes.items()):
            if not entry['behaviour'] or entry['abstract'] or entry['mode'] == 'None':
                continue
            for path, text in entry['texts']:
                network = set(re.findall(
                    r'\[NetworkCallable[^\]]*\]\s*(?:#if\s+\w+\s*)?public\s+void\s+(\w+)\s*\(', text))
                for method in re.findall(r'^\s*public\s+(?:new\s+)?void\s+([A-Za-z]\w*)\s*\(\s*\)', text, re.M):
                    if method not in network and method not in UNITY_EVENTS:
                        problems.append(f'{name}.{method} ({path.name})')
        if problems:
            raise ValueError('Local entry points callable over the network (prefix with _ or make private): '
                             + ', '.join(sorted(set(problems))))

    def sync_mode_mismatches(self):
        """(file, program, serialized, declared) for each UdonBehaviour stored with another mode.

        The component, not the program, holds the sync mode, and Unity writes the declared one only
        when the object is drawn, compiled against or built (udon-pitfall-hardening.md, B-P1). Reads
        the UdonBehaviours stored in the package prefabs and sample scenes and in the tracked
        development scenes and prefabs themselves; a mode that a scene or a variant overrides on a
        nested prefab is not read. A NoVariableSync source accepts any stored mode but None, which
        cannot send or receive network events.
        """
        runtime = self.root / RUNTIME
        declared = {}
        for path in runtime.rglob('*.cs'):
            if path.name.endswith('.Tests.cs'):
                continue
            mode = re.search(r'\[UdonBehaviourSyncMode\(BehaviourSyncMode\.(\w+)\)\]\s*public\s+(?:abstract\s+)?'
                             r'partial\s+class\s+(\w+)', path.read_text(encoding='utf-8-sig'))
            if mode and (mode.group(1) in SYNC_METHODS or mode.group(1) == NO_VARIABLE_SYNC):
                declared[mode.group(2)] = mode.group(1)
        programs = {}
        for meta in (runtime / 'TsukimiProgramAssets').glob('*.asset.meta'):
            guid = re.search(r'^guid: (\w+)', meta.read_text(encoding='utf-8'), re.M)
            if guid:
                programs[guid.group(1)] = meta.name[:-len('.asset.meta')]
        mismatches = []
        paths = []
        for folder in (self.root / CORE, self.root / DEVELOPMENT_SCENES):
            paths += list(folder.rglob('*.prefab')) + list(folder.rglob('*.unity'))
        for path in sorted(paths):
            for block in path.read_text(encoding='utf-8-sig').split('\n--- ')[1:]:
                source = re.search(r'^  programSource: \{fileID: \d+, guid: (\w+)', block, re.M)
                method = re.search(r'^  _syncMethod: (\d+)', block, re.M)
                if not source or not method:
                    continue
                name = programs.get(source.group(1))
                if name not in declared:
                    continue
                stored = int(method.group(1))
                if (stored == SYNC_METHODS['None'] if declared[name] == NO_VARIABLE_SYNC
                        else SYNC_METHODS[declared[name]] != stored):
                    mismatches.append((path.relative_to(self.root).as_posix(), name, int(method.group(1)),
                                       declared[name]))
        return mismatches

    def check_sync_modes(self):
        mismatches = self.sync_mode_mismatches()
        if mismatches:
            names = {value: key for key, value in SYNC_METHODS.items()}
            raise ValueError(
                'UdonBehaviours stored with another sync mode than their source declares (run Tools/VVBC/'
                'Udon/Apply Declared Sync Modes To Package Prefabs; open and save a sample scene; set a '
                'NoVariableSync one to Manual): ' + ', '.join(
                    f'{file}: {name} is {names.get(stored, "Unknown")}, declared {mode}'
                    for file, name, stored, mode in mismatches))

    def check_sync_delivery(self):
        """A Behaviour with many fixed-size synced fields also syncs an array or a string.

        Without one, VRChat reports the send as successful but the other clients keep the initial
        values (docs/development/udon-pitfall-hardening.md, "Synced fields that never arrive").
        ClientSim does not reproduce it. The exact condition is unknown, so the limit is on the safe side.
        """
        classes = {}
        for path in sorted((self.root / RUNTIME).rglob('*.cs')):
            if path.name.endswith('.Tests.cs'):
                continue
            text = re.sub(r'//[^\n]*', '', path.read_text(encoding='utf-8-sig'))
            match = re.search(r'\bclass\s+(\w+)(?:\s*:\s*(\w+))?', text)
            if not match:
                continue
            entry = classes.setdefault(match.group(1), {'base': None, 'units': 0, 'carrier': False})
            entry['base'] = entry['base'] or match.group(2)
            for kind, names in re.findall(
                    r'\[[^\]]*\bUdonSynced\b[^\]]*\]\s*(?:\[[^\]]*\]\s*)*'
                    r'(?:(?:public|private|protected|internal|new)\s+)*([\w.]+(?:\[\])?)\s+([^;]+);', text):
                if kind.endswith('[]') or kind == 'string':
                    entry['carrier'] = True
                else:
                    # Commas inside an initial value are not further fields.
                    count = len(re.sub(r'\([^()]*\)', '', names).split(','))
                    entry['units'] += count * SYNC_UNITS.get(kind.split('.')[-1], 1)
        problems = []
        for name in sorted(classes):
            units, carrier, current = 0, False, name
            while current in classes:
                units += classes[current]['units']
                carrier |= classes[current]['carrier']
                current = classes[current]['base']
            if units > SYNC_UNITS_LIMIT and not carrier:
                problems.append(f'{name} ({units} units)')
        if problems:
            raise ValueError('Synced fields may never arrive (add an empty synced array): ' + ', '.join(problems))

    def fixture_files(self):
        for source in sorted((self.root / FIXTURE / 'Source/Toolchain').glob('*')):
            yield source, Path(RUNTIME) / '__ToolchainFixture' / source.name
        for source in sorted((self.root / FIXTURE / 'TsukimiProgramAssets').glob('*')):
            yield source, Path(RUNTIME) / 'TsukimiProgramAssets' / source.name

    def fixture(self, stage):
        # Validate every destination first; preserve edits. Unity owns compiled caches.
        files = list(self.fixture_files())
        for source, relative in files:
            destination = self.root / relative
            if destination.exists() and destination.read_bytes() != source.read_bytes():
                if destination.suffix == '.asset' and self.source_reference(destination) == self.source_reference(source):
                    continue
                raise ValueError(f'Fixture destination edited; reconcile first: {relative}')
        for source, relative in files:
            destination = self.root / relative
            if stage:
                destination.parent.mkdir(parents=True, exist_ok=True)
                if not destination.exists():
                    shutil.copyfile(source, destination)
            else:
                destination.unlink(missing_ok=True)
        if not stage:
            for relative in {relative.parent for _, relative in files}:
                folder = self.root / relative
                if folder.exists() and not any(folder.iterdir()):
                    folder.rmdir()
                    Path(str(folder) + '.meta').unlink(missing_ok=True)

    def consumer_prepare(self, project, scope, tsukimi_package):
        self.check()
        project = Path(project).resolve()
        compiler = Path(tsukimi_package).resolve()
        if project.is_relative_to(self.root):
            raise ValueError('Consumer must be outside the development repository')
        if not (project / 'ProjectSettings/ProjectVersion.txt').is_file():
            raise ValueError('Consumer must be an initialized Unity project')
        installed = read_json(compiler / 'package.json')
        if installed['name'] != TSUKIMI or installed['version'] != '0.11.0':
            raise ValueError('Installed Tsukimi metadata does not match core dependency')
        assets = self.root / ASSETS
        asset_metadata = read_json(assets / 'package.json')
        if asset_metadata['name'] != 'org.vvbc.assets' or asset_metadata['version'] != '0.0.1':
            raise ValueError('Assets package metadata does not match core dependency')
        # Copy only tracked files, including their Unity metas. Untracked local
        # development assets must not enter the isolated consumer snapshot.
        result = subprocess.run(['git', '-C', str(assets), 'ls-files', '-z'],
                                check=True, stdout=subprocess.PIPE)
        tracked = [Path(p.decode('utf-8')) for p in result.stdout.split(b'\0') if p]
        if Path('package.json') not in tracked:
            raise ValueError('Assets package is not a tracked repository snapshot')
        package = project / CORE
        validation = project / 'Assets/__VVBCValidation'
        if package.exists() or validation.exists():
            raise ValueError('Refusing to overwrite a previous consumer validation')
        if (project / ASSETS).exists():
            raise ValueError('Refusing to overwrite consumer assets package')
        if (self.root / RUNTIME / '__ToolchainFixture').exists():
            raise ValueError('Clean local fixture deployment before snapshotting production core')
        shutil.copytree(self.root / CORE, package)
        for relative in tracked:
            source = assets / relative
            target = project / ASSETS / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(source, target)
        if scope == 'fixture':
            for source, relative in self.fixture_files():
                target = project / relative
                target.parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(source, target)
        manifest_path = project / 'Packages/manifest.json'
        manifest = read_json(manifest_path)
        manifest.setdefault('dependencies', {})[TSUKIMI] = 'file:' + compiler.as_posix()
        write_json(manifest_path, manifest)
        editor = validation / 'Editor'
        editor.mkdir(parents=True)
        for name in ('VVBC.ToolchainValidation.cs', 'VVBC.Toolchain.Editor.asmdef'):
            shutil.copyfile(self.root / 'Assets/VirtualVenueBaseballComponents/Editor' / name, editor / name)
        write_json(validation / 'request.json', {'requireClean': True, 'scope': scope})

    def consumer_add_fixture(self, project):
        # The second stage of one consumer run: the package scope has been validated in this
        # project, so only the fixture and the programs that see it are left to compile.
        project = Path(project).resolve()
        if project.is_relative_to(self.root):
            raise ValueError('Consumer must be outside the development repository')
        request_path = project / 'Assets/__VVBCValidation/request.json'
        if not request_path.is_file() or read_json(request_path) != {'requireClean': True, 'scope': 'package'}:
            raise ValueError('Consumer is not a prepared package-scope validation')
        files = [(source, project / relative) for source, relative in self.fixture_files()]
        if any(target.exists() for _, target in files):
            raise ValueError('Consumer already contains the fixture')
        for source, target in files:
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(source, target)
        write_json(request_path, {'requireClean': True, 'scope': 'fixture'})


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('command', choices=('check', 'fixture-stage', 'fixture-clean', 'consumer-prepare',
                                            'consumer-fixture'))
    parser.add_argument('--scope', choices=('package', 'fixture'), default='package')
    parser.add_argument('--project', type=Path)
    parser.add_argument('--tsukimi-package', type=Path)
    args = parser.parse_args()
    try:
        tool = Toolchain()
        if args.command == 'check':
            tool.check()
        elif args.command.startswith('fixture-'):
            tool.fixture(args.command == 'fixture-stage')
        elif args.command == 'consumer-fixture':
            if not args.project:
                parser.error('--project is required')
            tool.consumer_add_fixture(args.project)
        else:
            if not args.project or not args.tsukimi_package:
                parser.error('--project and --tsukimi-package are required')
            tool.consumer_prepare(args.project, args.scope, args.tsukimi_package)
        print('PASS ' + args.command)
    except (ValueError, OSError, KeyError, StopIteration, AttributeError) as error:
        print(f'FAIL: {error}', file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    sys.exit(main())
