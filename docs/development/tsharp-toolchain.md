# Direct TsukimiSharp package toolchain

VVBC runtime is authored directly in `Packages/org.vvbc.core`. Required versions:
Unity 2022.3.22f1, Worlds SDK 3.10.6, and `com.tsukimicode.udon-tools` 0.10.2.
The compiler ID/version were verified against installed `package.json` metadata.
Both SDK and compiler are formal VPM dependencies of core, as is the UI theme
`black.kit.vrcui` 0.14.2 (with its `black.kit.toybox` dependency) and
`black.kit.launchpadicons` 0.14.1, whose icons core uses directly, from their author's listing `https://kurone-kito.github.io/vpm/index.json`.
The development project installs them through VPM (`Packages/vpm-manifest.json`); the
clean consumer adds them with the VPM CLI. It is never copied into core. There is no generated
UdonSharp distribution or Export compatibility gate.

## Layout

```text
Packages/org.vvbc.core/
  Runtime/
    VVBC.Runtime.asmdef
    IsExternalInit.cs
    <Name>.cs                         (adapters that join Match/ and Gameplay/ only)
    Gameplay/<Name>.cs                (Behaviours that join Gameplay modules)
    Gameplay/<Module>/<Name>.cs       (Ball, Bat, Locomotion, Menu)
    Gameplay/<Module>/<Name>.Tests.cs
    <Module>/<Name>.cs                (Match, World, Profiling)
    TsukimiProgramAssets/<Name>.asset
  Editor/
Tools/VVBC.Toolchain/
  Fixtures/Source/Toolchain/ToolchainFixtureBehaviour.cs
  Fixtures/Source/Toolchain/ToolchainFixtureBehaviour.Tests.cs
  Fixtures/TsukimiProgramAssets/ToolchainFixtureBehaviour.asset
  toolchain.py
  tests/
  Validate-Consumer.ps1
  Run-PerformanceTests.ps1
  perf/                      (Performance Budget tests: budgets.json, harness, README.md)
Assets/VirtualVenueBaseballComponents/Editor/
  VVBC.ToolchainValidation.cs
  VVBC.Toolchain.Editor.asmdef
```

`<Module>` is defined by the relevant subsystem design. Production Bat Behaviours
and their Program Assets are present; do not reserve empty modules or directories.
Development Editor tooling stays out
of the distributed package. Never duplicate runtime source in development Assets.

`VVBC.Runtime` requires the four baseline references from verified Tsukimi 0.10.2's
`Editor/TsukimiScriptCreator.cs` template: `TsukimiCode.UdonTools.Runtime`,
`UdonSharp.Runtime`, `VRC.Udon`, `Unity.TextMeshPro`. Additional runtime references
are allowed when required by implemented subsystems. Development-only references
remain forbidden by the package boundary validation. The compiler shim is in the
same assembly (its original GUID is preserved). The old `VVBC.TSharp` assembly
is removed. No UdonSharp assembly registration is used: T# is compiled by
Tsukimi, not by the UdonSharp parser. Do not add dummy code to make empty
assemblies compile; an empty `VVBC.Editor` warning is acceptable.

## Required local gates

The gates run in two tiers. A full pass of the Program compilation takes over ten
minutes (the Bat Behaviours alone take several) and holds the Editor main thread, and
the clean consumers start fresh Unity projects, so they are not run after every task.

**Every runtime task:**

1. Finish edits and confirm Unity C# compilation succeeded. An idle Editor or
   an empty Console alone is not evidence of successful compilation.
2. Run Tsukimi MCP `inspect` on package source/Program Asset paths. Require
   `compiles: true`, clean diagnostics, and a resolved extern database.
3. Run relevant MCP `test` cases in the default Udon path. Require actual cases,
   `allPassed: true`, and no failed/notRunnable cases. Keep tests beside source.
4. Run the Performance Budget when the change touches the Behaviours it covers (see
   below), and `python Tools/VVBC.Toolchain/toolchain.py check`.
5. Review the full diff, clean fixture deployments, and run `git diff --check`.

**Milestones only** (before merging to main, and before real-device testing), and only
after the user approves running them; until then report them as pending:

6. Compile each Program Asset and verify its actual serialized UdonProgram by running the
   development validator once with scope `package` (snippet below). It compiles every
   Program Asset through the public API itself, so do not run **TsukimiCode > Compile All
   Tsukimi Programs** before it: that only compiles every program a second time. Do not
   run other heavy jobs (Performance Budget, clean consumers) at the same time.
7. Run the Python tooling tests and both clean consumer scopes below.

```powershell
python Tools/VVBC.Toolchain/toolchain.py check                     # every task
python -m unittest discover -s Tools/VVBC.Toolchain/tests -v        # milestone
isuzu-unity-cli call compile_request
isuzu-unity-cli call compile_status
```

Wait for `isCompiling: false`, `succeeded: true`. Check error/warning Console
logs on failure before adding diagnostics. Use the existing Editor connection.

Step 6 runs this snippet with `isuzu-unity-cli call execute_code --file <file>` (create
`Tools/VVBC.Toolchain/.state/` first if needed). It requires `success: true` and as many
`udonPrograms` as `programEntries`:

```csharp
System.IO.File.WriteAllText("Tools/VVBC.Toolchain/.state/request.json",
    "{\"requireClean\":false,\"scope\":\"package\"}");
return VVBC.Toolchain.ToolchainValidation.Validate(
    "Tools/VVBC.Toolchain/.state/request.json",
    "Tools/VVBC.Toolchain/.state/development-result.json");
```

Create Program Assets with Tsukimi's supported UI or public Editor API:
`ScriptableObject.CreateInstance<TsukimiProgramAsset>()`, assign `sourceCsScript`,
save at the canonical package path, then `CompileFromSource()`. The validator
references `TsukimiCode.UdonTools.Editor`, `TsukimiCode.UdonTools.Runtime`,
`VRC.Udon.Editor`, and `VRC.Udon`. It discovers concrete T# classes via MonoScript,
requires exactly one corresponding Program Asset, compiles through the public
API and checks `SerializedProgramAssetNoCreate.RetrieveProgram()` is non-null.
It rejects unbound/outside-source Program Assets. Program Assets belong to the
package; Unity's derived serialized-program caches are not source of truth.

## Compile-time discipline

Unity compiles T# programs one at a time on the Editor main thread, and VVBC programs are
large (70k-135k Udon instructions for the biggest; about 1.9M across all 74). A program is
recompiled whenever any source it can see changes: a module's programs see their whole folder
tree, the programs directly under `Runtime/Gameplay/` (Bat Contact, Batting Feedback, Perk
Effects, Feedback Impact Audio, Config Root) see every Gameplay module, and the five adapters
directly under `Runtime/` see every runtime source. Editing files in every module therefore
recompiles every program (20-30 minutes on the development PC).

A program cannot see a sibling folder, only its own folder tree. Put a Behaviour in the deepest
folder that still contains everything it reads: one that needs both `Match/` and `Gameplay/`
goes directly under `Runtime/`, one that joins Gameplay modules without Match goes directly
under `Runtime/Gameplay/`. Keep the `Runtime/` level to small adapters, because a `Match/` edit
recompiles everything there.

- Do not run Tsukimi MCP `inspect`/`test` batches, the Performance Budget or clean consumers
  while Unity is compiling T# programs (the Editor shows "Hold on ... TsukimiEditorLater.Drain").
  They compete for CPU and memory and both get slower.
- Converge edits with MCP `inspect` first. `inspect` needs no Unity; pass changed text in
  `sources` under the file's project path to override the saved file. Then write all edits at once
  and let Unity compile once. Saving a follow-up fix (a rename, reformatting) during a compile
  queues the affected programs again. Developers can turn off Preferences > Asset Pipeline >
  Auto Refresh and refresh (Ctrl+R) once the batch is written.
- Run `test` per changed program (`path` = that program's main `.cs`), never on a module or the
  whole `Runtime/` folder: each call compiles everything the program sees, and a large module
  program can take 10-15 minutes on the default path. Iterate with `fast: true`, then finish
  with one default-path run.

## Regression fixture

`ToolchainFixtureBehaviour`, namespace `VVBC.Toolchain.Fixtures`, verifies
T# package source -> Program Asset -> UdonProgram. It defines no production
architecture. Canonical source, tests and Program Asset GUIDs remain under Tools.
There is no generated UdonSharp fixture.

```powershell
python Tools/VVBC.Toolchain/toolchain.py fixture-stage
isuzu-unity-cli call compile_request
isuzu-unity-cli call compile_status
```

This temporarily deploys fixture source/tests into core Runtime's
`__ToolchainFixture/` and its asset into `Runtime/TsukimiProgramAssets/`.
Inspect/test `Packages/org.vvbc.core/Runtime/__ToolchainFixture/ToolchainFixtureBehaviour.cs`.
Tsukimi MCP path inputs must be under Assets or Packages; Tools paths do not work.
To validate the deployed fixture in the development Editor, write this C# snippet
to a local file, then use `isuzu-unity-cli call execute_code --file <file>`:

```csharp
System.IO.File.WriteAllText("Tools/VVBC.Toolchain/.state/request.json",
    "{\"requireClean\":false,\"scope\":\"fixture\"}");
return VVBC.Toolchain.ToolchainValidation.Validate(
    "Tools/VVBC.Toolchain/.state/request.json",
    "Tools/VVBC.Toolchain/.state/development-result.json");
```

Create `.state/` first if needed. After validation:

```powershell
python Tools/VVBC.Toolchain/toolchain.py fixture-clean
isuzu-unity-cli call compile_request
python Tools/VVBC.Toolchain/toolchain.py check
```

Deploy/cleanup validates all known files before overwriting/removal. Edited
source/test/meta files block the operation; reconcile them explicitly. Unity may
update a deployed asset's derived cache if its source binding stays intact.
Empty temporary directories and their metas are removed; other contents remain.
No transaction journal, source/output fingerprints or Export receipts are needed.
Static checks intentionally reject fixture code left in the distributable package.

## Clean consumers

```powershell
./Tools/VVBC.Toolchain/Validate-Consumer.ps1 -Scope package
./Tools/VVBC.Toolchain/Validate-Consumer.ps1 -Scope fixture
# Optional: -UnityPath <Unity.exe> -VpmPath <vpm.exe>
# -TsukimiPackagePath <installed-package-directory> -KeepOnSuccess
```

Requires Windows PowerShell, Python 3.11+, .NET 8+, official VPM/network access,
a licensed Unity install and a separately acquired, licensed Tsukimi 0.10.2 install.
The default compiler location is this project's installed package directory.
The runner creates a fresh project from the VCC `World 2022` template (Unity 2022.3.22f1;
the unversioned templates now target Unity 6) in a unique OS temporary directory,
installs Worlds 3.10.6 via official VPM CLI 0.1.28, embeds core's snapshot and
the tracked files of the local `org.vvbc.assets` package snapshot
and deploys the independent validator. It never copies development Assets,
Library, the development manifest, UnityMCP, or Tsukimi source/binaries.

The assets snapshot excludes untracked files and does not prove VPM feed
resolution for `org.vvbc.assets`. The consumer explicitly references the installed compiler via a local UPM
`file:` dependency. This tests isolation from development Assets and other
packages, T# recognition, C# compile, Program Asset compilation and actual
UdonProgram generation with the declared compiler version. It **does not prove
VPM repository resolution** of Tsukimi or a future published VVBC listing.
Static validation separately checks the exact VPM dependency declarations.
Validate repository resolution through VCC with the official Tsukimi feed when
publishing; do not report a local file reference as successful VPM resolution.

Unity runs twice: initial SDK import creates utility scripts, then a second
batch process invokes `VVBC.Toolchain.ToolchainValidation.Run`. Both must exit
successfully. The validator checks registered package versions and forbids
UnityMCP/development Assets. `package` validates actual core Behaviours;
`fixture` adds the canonical T#
fixture **inside the consumer's core snapshot** and must generate at least one
real UdonProgram. Both scopes are required; fixture success does not substitute
for production source validation. Production entries are discovered
automatically, without an Export manifest.

Reports, VPM logs and both Unity logs are retained in ignored `.state/consumer/`.
Failed consumer projects/logs remain at the printed OS temp path. A successful
consumer is removed unless `-KeepOnSuccess` is set. Failure never changes the
development project. Missing tools, licensing, network or compile errors are
failed/blocked validation, never green results.

## CI and distribution boundary

Hosted CI runs package metadata/asmdef checks, meaningful Python tooling tests,
development dependency boundary checks and whitespace checks. It neither
installs nor redistributes Tsukimi. Actual Unity/T# execution remains a required
local gate until licensed runners and permitted compiler installation are
configured. Static checks do not establish T# compile or UdonProgram success.
Do not vendor, mirror, patch or redistribute the proprietary compiler. The
package's MIT license covers VVBC code, not its separately licensed dependencies.
Tsukimi-generated AI/MCP/skill settings remain local and ignored.

Performance regressions in Bat Motion, Bat Contact and Batting Feedback are gated by
Udon step/extern budgets: `pwsh -File Tools/VVBC.Toolchain/Run-PerformanceTests.ps1`
(see `Tools/VVBC.Toolchain/perf/README.md`; budgets are in `perf/budgets.json` and change only
through reviewed edits). It is a local-only gate: it needs the installed Tsukimi package but no Unity
Editor, and is not run by CI. Run it for runtime changes that touch these Behaviours. Steps/externs are not CPU time. Profiler/CostLimit/CallLimit remain available for
other measured budgets. Runtime fixes are made
in package T# source, followed by all relevant gates. No manual Export, sync,
hash receipts, fresh output comparison or UdonSharp compatibility is required.
