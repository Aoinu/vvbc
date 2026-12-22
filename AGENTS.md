# VVBC development rules

- VVBC runtime is authored directly in TsukimiSharp (T#). T# source in `org.vvbc.core` is the source of truth.
- TsukimiSharp is a required development/compile dependency of `org.vvbc.core`; use the version declared by VVBC.
- Put `<Name>.Tests.cs` beside its implementation in the same module directory.
- Keep Tsukimi Program Assets in `Packages/org.vvbc.core/Runtime/TsukimiProgramAssets/`.
- Validation runs in two tiers (see [toolchain](docs/development/tsharp-toolchain.md#required-local-gates)):
  - Every runtime task: successful Unity compilation, clean T# inspect, green relevant tests, the Performance Budget when the Bat Behaviours it covers change, toolchain check and `git diff --check`.
  - Milestones only (before merging to main, before real-device testing): full T# Program compilation/UdonProgram generation through the validator, both clean consumer scopes and the Python tooling tests. Run them only after the user approves; when a milestone is reached, report them as pending and ask.
- Keep T# compile waits short (see [toolchain](docs/development/tsharp-toolchain.md#compile-time-discipline)):
  - Never run Tsukimi MCP `inspect`/`test` batches, the Performance Budget or other heavy jobs while Unity is compiling T# programs; run them before or after.
  - Converge source edits with MCP `inspect` (unsaved text can be passed in `sources`) before Unity imports them, then write the whole batch of edits at once and let Unity compile once. Do not save follow-up fixes (renames, formatting) while a Unity compile is running.
  - Test only the programs whose sources changed, one program per `test` call (never a whole module or Runtime folder). Iterate with `fast: true`; finish with one default-path run.
- Work in a Git worktree by default (see [worktrees](docs/development/worktrees.md)): one worktree and branch per task, so that tasks can run in parallel.
  - Create it with `python Tools/VVBC.Toolchain/worktree.py add <path> -b <branch>`, not with plain `git worktree add`, which leaves the submodules, VPM packages and generated assets out. Put it outside the main checkout, e.g. `D:/Workspaces/VVBC/wt/<task>`.
  - Add `--library` when the task needs Unity and the source worktree's Unity is closed; do not close an Editor the user is working in to get it. Use `--no-private` when the task does not open Ballpark.
  - Several Editors can be open: name the worktree in every Unity call (`isuzu-unity-cli ... --project <folder>`) and check which project the Unity MCP tools are attached to before using them. An Editor with Ballpark takes over 10 GB of memory; check the free memory before opening another one.
  - Remove a finished worktree with `worktree.py remove`. When it refuses, commit and push or report what is left; do not use `--force` without the user's approval.
- Before implementing a subsystem, read its applicable design document and any nested `AGENTS.md`.
- Do not invent or silently change subsystem behavior or architecture not defined by the applicable design.
- Separate state authority, input, physics and client-local visual correction by responsibility and lifecycle; avoid duplicated authoritative state and keep cross-Behaviour APIs minimal. Do not add abstractions or defensive states without a concrete need.
- Minimize continuously running Udon work: start high-frequency Behaviours only while needed, avoid redundant calculations and network polling, and give periodic reconciliation an explicit recovery purpose. See [Bat design](docs/development/bat-system.md) for the Motion example.
- Keep synchronized physics transforms separate from observer-specific visual correction and tracking. Verify ownership guarantees against the SDK and actual clients; account for missing or reordered pickup and input events.
- Preserve behavior when optimizing. Distinguish Udon instruction counts and event frequency from measured CPU time, and validate with Unity, ClientSim and multiple clients as appropriate.
- Write T# for low re-entry cost; do not rely on the T# optimizer (on VVBC-sized programs it removes ~2% of instructions and almost no externs). See [T# performance tips](docs/development/tsharp-performance.md):
  - A call that can run other code on the spot (another Behaviour's method or property, `SendCustomEvent`, `SetProgramVariable`, `SetActive`, `enabled`, `Destroy`, `SetOwner`, `SetParent`, ...) makes T# save and restore every live local of the calling method. About 44% of VVBC externs are these saves.
  - Read other Behaviours through public fields, not getters or properties (about 10x cheaper; field reads never trigger saves).
  - Keep such calls out of large or hot methods: compute first into fields, then apply side effects in a small public method. Batch `SetActive`-style loops into a public method that holds only its loop counter; a private helper is inlined back and does not help.
  - In hot inner loops of large Behaviours, inline small helpers by hand and hoist loop invariants (T# stops inlining in large programs). Avoid two-dimensional arrays.
  - Measure before and after with `inspect` `cost: true` (externs first) and the Performance Budget, and report the numbers.
- Do not create placeholder modules or directories for future systems.
- Keep toolchain fixtures separate from production runtime code; clean temporary deployments before committing.
- Treat `Assets` as a local sandbox: track only explicitly allowlisted paths, and do not depend on local Sandbox scenes for packages, tests or builds.
- Do not modify `Packages/org.vvbc.assets` unless the task explicitly requires it.
- Keep TsukimiCode-generated AI/MCP/skill configuration local and untracked.
- Do not create releases, commit, or push unless requested.

Canonical workflow and validation procedure:
[docs/development/tsharp-toolchain.md](docs/development/tsharp-toolchain.md).
