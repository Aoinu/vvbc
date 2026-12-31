# Direct TsukimiSharp package toolchain

VVBC runtime is authored directly in `Packages/org.vvbc.core`. Required versions:
Unity 2022.3.22f1, Worlds SDK 3.10.6, and `com.tsukimicode.udon-tools` 0.11.0.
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

`VVBC.Runtime` requires the four baseline references from verified Tsukimi 0.11.0's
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

6. Run the [upload checks](upload-checks.md): the EditMode tests in the assembly
   `VVBC.UploadChecks.Tests` (Unity Test Runner) must all pass. They open the Ballpark scene,
   so save open scenes first; they take seconds and run before the heavy gates below.
7. Verify each Program Asset and its actual serialized UdonProgram by running the
   development validator once with scope `package` (snippet below). A program whose asset
   already holds the program of its current sources is only verified; any other is compiled
   through the public API first, so do not run **TsukimiCode > Compile All Tsukimi Programs**
   before it. The report counts both (`reused`, `compiled`) and names the programs left over from
   other sources (`stale`). Do not run other heavy jobs
   (Performance Budget, clean consumer) at the same time.
8. Run the Python tooling tests and the clean consumer below (one run validates both scopes).

```powershell
python Tools/VVBC.Toolchain/toolchain.py check                     # every task
python -m unittest discover -s Tools/VVBC.Toolchain/tests -v        # milestone
isuzu-unity-cli call compile_request
isuzu-unity-cli call compile_status
```

Wait for `isCompiling: false`, `succeeded: true`. Check error/warning Console
logs on failure before adding diagnostics. Use the existing Editor connection.

Step 7 runs this snippet with `isuzu-unity-cli call execute_code --file <file>` (create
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
requires exactly one corresponding Program Asset and checks
`SerializedProgramAssetNoCreate.RetrieveProgram()` is non-null.
It rejects unbound/outside-source Program Assets. Program Assets belong to the
package; Unity's derived serialized-program caches are not source of truth.

Unity compiles a program whenever the sources it sees are imported, so at a milestone almost
every program is already compiled. The validator therefore compiles only the programs that are
not current. A program is current when all of these hold; anything else, or a check that
cannot be made, compiles it through the public API:

- `TsukimiProgramAsset.UnchangedSinceLastCompile()`: the last compile succeeded with the
  installed compiler and the sources it sees have not changed since (comments and whitespace
  aside).
- The stored UdonProgram is the one the Program Asset describes. The validator assembles the asset's
  text again (`udonAssembly`, with the values of `optAfterInject`) and compares the bytecode, the
  symbols, the entry points and every heap value. This takes about 40 seconds for all programs.

The second check exists because Git tracks the Program Assets but not `Assets/SerializedUdonPrograms`.
After a pull, an asset can say "compiled from the current sources" next to the stored program of the
old ones, and neither Unity nor Tsukimi compiles it again. A changed constant does not even change the
size: on 2026-12-31 the menu kept its old page numbers this way and opened the wrong pages. The report
lists such programs in `stale`, each with its first difference; they are compiled and compared again.
So after pulling runtime changes, run the validator before an upload or a simulation.

Add `\"recompile\":true` to the request to compile every program again regardless (over 20
minutes): use it only when a stored program is suspected to be wrong although it looks current.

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
- Write tests as methods of a Behaviour, not of a struct. A test on a `partial struct` runs once
  for every program that sees the struct, in every `test` call of any of them: the four struct
  test files of `Gameplay/Ball/` made up 1653 of the 1839 cases (96% of the Udon steps) of one
  `BallBehaviour.cs` run. Tests of a plain static helper go in a test file of the Behaviour that
  owns the rule (`<Behaviour>.<Topic>.Tests.cs`, for example
  `ManualPitchBehaviour.Quality.Tests.cs` for `ManualPitchQuality`), so they run once, with that
  program.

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

## Clean consumer

```powershell
./Tools/VVBC.Toolchain/Validate-Consumer.ps1
# Optional: -UnityPath <Unity.exe> -VpmPath <vpm.exe>
# -TsukimiPackagePath <installed-package-directory> -KeepOnSuccess
```

One run validates both scopes in one fresh project: `package` (the package as distributed),
then `fixture` (the same project with the toolchain fixture added). Every production program
is compiled once, by Unity's import of the package; the validator verifies those programs (see
[Required local gates](#required-local-gates)) and compiles only what is not current, which in
the fixture stage is the fixture and the programs that see its folder. Until 2026-12 the two
scopes were two projects that each compiled every program twice (about 105 minutes together,
four full passes).

Requires Windows PowerShell, Python 3.11+, .NET 8+, official VPM/network access,
a licensed Unity install and a separately acquired, licensed Tsukimi 0.11.0 install.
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

Unity runs three times: the initial import creates the SDK's utility scripts and compiles
every program, then one batch process per scope invokes
`VVBC.Toolchain.ToolchainValidation.Run`. All must exit successfully. The validator checks
registered package versions and forbids UnityMCP/development Assets. `package` validates
actual core Behaviours; `fixture` adds the canonical T# fixture **inside the consumer's core
snapshot** and must find at least one program beyond the package scope with a real
UdonProgram. Both scopes are required and both are reported; fixture success does not
substitute for production source validation. Production entries are discovered automatically,
without an Export manifest.

Reports (`package-` and `fixture-validation-result.json`, each with its `compiled` and `reused`
counts), VPM logs and the Unity logs are retained in ignored `.state/consumer/`.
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
