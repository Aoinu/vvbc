# Worktrees and private assets

The Ballpark development scene uses assets whose licenses do not allow a public repository. They are
in the private repository `Aoinu/vvbc-private-assets`, the Git submodule `Assets/VVBCPrivate`. The
packages, their tests and the simulation tooling's sources do not need it; opening Ballpark does.

| Content | Where it comes from |
|---|---|
| Package assets | `Packages/org.vvbc.assets` (public submodule) |
| Non-public assets | `Assets/VVBCPrivate` (private submodule, needs access) |
| VPM packages | `Packages/vpm-manifest.json`, restored with `vrc-get resolve` |
| `Assets/SerializedUdonPrograms`, `Assets/TextMesh Pro` | copied from the main worktree, so that their GUIDs stay the same |
| `Library` | written by Unity, or copied with `--library` |

`.gitmodules` sets `update = none` for the private submodule, so `git clone --recurse-submodules` and
`git submodule update --init` skip it for everyone. `worktree.py` asks for it explicitly.

## Commands

```powershell
# New worktree on a new branch from origin/main (or on an existing branch)
python Tools/VVBC.Toolchain/worktree.py add D:/path/to/tree -b feature/name
# Without the private assets, for work that does not open Ballpark
python Tools/VVBC.Toolchain/worktree.py add D:/path/to/tree -b feature/name --no-private
# With a copy of the main worktree's Library (close its Unity first)
python Tools/VVBC.Toolchain/worktree.py add D:/path/to/tree -b feature/name --library
# Fill the submodules and VPM packages of an existing worktree or clone
python Tools/VVBC.Toolchain/worktree.py setup D:/path/to/tree
# Remove; refuses while uncommitted, unpushed or local files would be lost
python Tools/VVBC.Toolchain/worktree.py remove D:/path/to/tree
```

- Submodules borrow their objects from the main worktree's copies (`--reference`). Do not delete or
  re-clone those while other worktrees use them.
- The Git data of a submodule belongs to its worktree. Commits made in one are lost with the worktree
  unless they are pushed; `remove` checks this, `git worktree remove --force` does not.

## Copying the Library

Without a Library the first Unity start imports the whole project and compiles every T# program: 37
minutes on 2026-12-22 (114 program compiles). `--library` copies the cache of another worktree, by
default the main one, to avoid that. How much it saves has not been measured yet.

1. Close Unity in the source worktree. The tool refuses while `Temp/UnityLockfile` exists there.
2. Choose a source whose branch is close to the new one and whose last compile succeeded: everything that
   differs is imported and compiled again. `--library D:/path/to/other` takes another worktree.
3. Run `add ... --library`, or `setup D:/path/to/tree --library` for a worktree that has no `Library` yet.
4. Unity may be opened in both worktrees again when the command has finished.
5. Open the new worktree and check that the console shows no errors before relying on it. If programs or
   imports look stale, close Unity, delete the `Library` of the new worktree and open it again.

The copy leaves out `Bee` (build state with absolute paths), `ilpp.pid`, `EditorInstance.json`,
`TempArtifacts` and `VVBC` (simulation results). It is a real copy of several GB, not a link: two Editors
must never share a Library.

## Generated differences

Unity, T# and the SDK write values into tracked files that nobody has to commit: `sourceFingerprint` and
the link to the local program in the Program Assets, and in `Ballpark.unity` the SDK's lists of materials
and player objects and the links to the local programs. A Git filter keeps them out of the diff. Install it
once per clone; it then works in all its worktrees whose branch has `generated_diff.py`:

```powershell
python Tools/VVBC.Toolchain/generated_diff.py install
```

- A file that differs only in these values counts as unchanged. With any other change (the program itself, a
  scene edit, a network ID) the whole file is shown and committed as it is, generated values included.
- The files on disk are never changed by it, and a pull replaces them without a conflict.
- Git shows a file whose length changed without asking the filter. When `Ballpark.unity` shows up after a build,
  run `git add` on it: nothing is staged if only generated values differ, and it stays hidden until the length
  changes again.
- `git restore` does nothing for a hidden file, since Git sees no change. Delete the file first to get the
  committed one back.
- `python Tools/VVBC.Toolchain/generated_diff.py uninstall` shows everything again after the files are
  touched. Without the filter (CI, a new clone) the lines in `.gitattributes` do nothing.

## Rules for private assets

- Add only files that tracked scenes, prefabs or the development config use, together with their
  `.meta`. Move them; a second copy in the project duplicates the GUID.
- Keep them under `Assets/`: some contain scripts without an assembly definition.
- No Git LFS; GitHub refuses files over 100 MB. `TestStadium` (its model is 240 MB) therefore stays a
  local, untracked scene. The development config still lists it; a missing scene there is ignored.
- `org.vvbc.core` and `org.vvbc.assets` must not reference anything under `Assets/`.
  `toolchain.py check` reports such references for the files present in the checkout, so run it in a
  worktree that has the private assets; CI does not have them.
- Commit and push in the submodule first, then commit its new revision here.
