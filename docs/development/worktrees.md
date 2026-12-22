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
| `Library` | written by Unity |

`.gitmodules` sets `update = none` for the private submodule, so `git clone --recurse-submodules` and
`git submodule update --init` skip it for everyone. `worktree.py` asks for it explicitly.

## Commands

```powershell
# New worktree on a new branch from origin/main (or on an existing branch)
python Tools/VVBC.Toolchain/worktree.py add D:/path/to/tree -b feature/name
# Without the private assets, for work that does not open Ballpark
python Tools/VVBC.Toolchain/worktree.py add D:/path/to/tree -b feature/name --no-private
# Fill the submodules and VPM packages of an existing worktree or clone
python Tools/VVBC.Toolchain/worktree.py setup D:/path/to/tree
# Remove; refuses while uncommitted, unpushed or local files would be lost
python Tools/VVBC.Toolchain/worktree.py remove D:/path/to/tree
```

- Submodules borrow their objects from the main worktree's copies (`--reference`). Do not delete or
  re-clone those while other worktrees use them.
- The Git data of a submodule belongs to its worktree. Commits made in one are lost with the worktree
  unless they are pushed; `remove` checks this, `git worktree remove --force` does not.
- The first Unity start of a new worktree imports the whole project.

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
