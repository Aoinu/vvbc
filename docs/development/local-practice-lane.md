# Local practice lane

`Runtime/Prefabs/LocalPracticeLane.prefab` is a batting and pitching lane that every player has to
themselves: each client runs its own copy of the lane's machine, Ball, HomePlate, mound and batting feedback, and
nothing of the lane is synced. Several players standing in the same lane each practise alone on
their own copy; nobody sees or hits another player's ball there. Bullpens and practice cages use it.

A lane shared by everyone (the main field, a group practising together) is
[HomePlateSet](home-plate-set.md). The batting machine, batting (bat contact, judgment, batted
ball) and manual pitching are the same Behaviours as on the main field; the lane only sets their
`localOnly` flags and decides when each part runs.

## Placement

```text
LocalPracticeLane         LocalLaneBehaviour (Sync None) — rear tip of home plate, +Z toward the mound
├── Controls
│   ├── BatSpawnSwitch L / R      shown while the local player stands in the batter box
│   ├── PitchSettingsPanel        the page edits the lane's machine; drawn only in Batting
│   ├── BattingSwitch             LocalLaneSwitchBehaviour, state 1 (Batting)
│   └── PitchingSwitch            LocalLaneSwitchBehaviour, state 2 (Pitching)
├── Visual/Mound                  decorative only
└── Parts                         instantiated at Start from partsPrefab (not in the scene)

LocalPracticeLaneParts    partsPrefab — identity root, placed at the lane's origin
├── HomePlate      HomePlateVisual, localOnly (StrikeZone, Contact, Crossing, Phantom, BatterBoxes, ...)
├── Ball           localOnly
├── BattingPitcherMachine         localOnly; its model starts inactive
├── ManualPitchMound              strikeZone = the parts' HomePlate; fieldMode set at Start
└── BattingFeedback               contact and flight = the parts' ContactZone and Ball; carries the BattingResultPanel
```

- Root: scale 1, yaw-only rotation (including parents), as for HomePlateSet. Every part is placed
  relative to the plate; the mound stands 18.40 m out, facing home, with its `MoundCenter` on the
  pitcher's plate (0.264 m up, 0.041 m back: 18.44 m from the rear tip) and the `RecallSwitch` at
  1.257 m, the same as the main field's ManualPitchMound, so the release range is the same.
- A scene whose model already has the bullpen's mound (Ballpark) hides the lane's `Visual/Mound`;
  the lane origin sits on the model plate's rear tip. The model has no bullpen batter boxes and its
  bullpen plates face down (culled), so each lane carries a static `Visual/HomePlate` (the parts'
  HomeBase and BatterBox meshes, no catcher box: it would reach past the catcher net), visible in
  the editor too. `partsPrefab` is a scene variant
  (`Assets/.../Scene/Prefabs/LocalPracticeLaneParts Ballpark.prefab`) that hides the parts'
  `HomePlate/Visual` so the plate is not drawn twice.
- The machine, HomePlate, Ball and mound are **not placed in the scene**. Each client instantiates
  `Runtime/Prefabs/LocalPracticeLaneParts.prefab` under the lane at Start
  (`LocalLaneBehaviour._CreateParts`). Their programs are Manual sync, and Tsukimi keeps a
  component's sync mode equal to its program's declaration, so a scene-placed copy is a networked
  object: a late joiner receives the instance owner's copy of it (machine playlist RUNNING, pitch
  id, Ball snapshot, batter-box occupant), even though `localOnly` never sends anything.
  ClientSimNet showed exactly that (`L1_LocalLane_MoundAndLateJoin`). Objects instantiated at
  runtime are never synced, so every client starts from the prefab values.
- After instantiating, the lane wires what crosses the prefab boundary (`_WireParts`): the
  HomePlate's `occupantOnlyObjects` = the lane's `batSwitches`, the page's machine, the mound's
  `fieldMode` (the lane), `playerSettings`, `statusListener` (the menu's pitching pages) and
  `timingScoreCap`, `rubberContact` and `guided` (the tutorial's lanes, `createOnRequest`: PITCHER MODE is
  always Mound there). It then adds the mound to the menu's lists (`_ListMound`):
  `ManualPitchPlayerSettingsBehaviour.mounds`, `ManualPitchPanelBehaviour.mounds` and
  `MainMenuSummonBehaviour.stickUsers`.
- The lane's menu references (`pitchPanel`, `pitcherSettings`, `menuSummon`,
  `battingInfoPage`, `battingPanelSettings`) are
  wired by the menu's Connect, and the only references that leave the lane. Connect lists no lane
  mound itself: the scene holds none.
- No `VRCObjectSync`, and no NetworkIDs for the parts.
- Program references: an UdonBehaviour runs the program its `serializedProgramAsset` names. The
  SDK refreshes that reference in scenes and in prefabs under `Assets`, not in a prefab under
  `Packages`, and the serialized programs are generated per machine (`Assets/SerializedUdonPrograms`
  is not tracked). A stale reference leaves that part without a program (the machine and mound
  never ran in ClientSimNet before this). `Editor/LocalLanePartsPrograms.cs` therefore refreshes
  the parts prefab of every lane in the open scenes before Play and before a scene is built, and
  writes the prefab only when a reference changed.
- Cost: `LocalLaneBehaviour` is 15,662 instructions / 3,638 externs (`inspect` with `cost: true`); the
  batting feedback added 1,145 / 270 of them (14,517 / 3,368 before it). They run once per client at Start,
  with the rest of creating and wiring the parts; the state changes are unchanged. The side-effecting calls are
  split into small public methods (`_CreateParts`, `_WireParts`, `_WireFeedback`, `_ListMound`) so T# does not
  save `Start`'s locals around them.
- PlayerData restore: `OnPlayerRestored` is raised once, to the behaviours that exist then. A lane
  that starts after it (inactive at load, or a slow client) creates a mound that never receives
  it; the mound's Start then reads the stored release plate position itself when the pitcher settings were
  already restored (see [manual pitching: stored data](manual-pitching.md)). The timing cap
  reaches the mound in either order (wired at creation, pushed through the settings' `mounds`).
  `L1_LocalLane_LateLaneRestoresCalibration` holds a lane inactive until after the restore.

## States

Each client holds one lane state, never synced. The two switches move it:

| State | Machine | Settings panel | Mound |
|---|---|---|---|
| OFF (start) | hidden, halted | hidden | held |
| BATTING | shown, resumed (Stopped until START) | shown | held |
| PITCHING | hidden, suspended (Ball staged) | hidden | free |

- A switch turns its state on, or back to OFF when it is on already. Pressing the other switch
  moves straight over (BATTING ⇄ PITCHING). The switch shows ON/OFF and START/END, and its
  interaction text names the practice (`Start Batting Practice`, `End Pitching Practice`).
- Leaving BATTING stops the machine and stages its Ball (`_Suspend`), so the ball is ready for the
  next practice. At Start (OFF) the machine is only halted (`_Halt`) and the Ball is left as placed.
- START / STOP of the page reach the machine only in BATTING (`RequestMachineRunning`).
- The lane is its mound's [field-mode source](manual-pitching.md): `IsPracticeMode` is always true
  and pitching is held unless the state is PITCHING. The lane tells the mound on every change
  (`_OnPitchingHeldChanged`), so a mound can never pitch the lane's Ball while the machine pitches it.
- The batter box needs no claim (`StrikeZoneBehaviour.localOnly`); standing in it is enough, also
  for a player who was already standing there when the lane started. The bat switches follow the
  local player's own box occupancy.
- The menu's Batting and Pitching pages start, stop and move to a lane too
  (`PracticeStartBehaviour.localLanes`, wired by Connect; [menu](menu.md#practice)). They ask with the same
  `RequestState` as the switches.
- A lane with `createOnRequest` belongs to another Behaviour (the [tutorial](tutorial.md)'s two): its parts are made by
  `_EnsureParts` instead of at Start, the menu leaves it out, and its switches and settings panel may be inactive.

There is no request from another client, no ownership and no late-join state (the parts are
instantiated per client): a player arriving, leaving or standing in the same lane at the same time
changes nothing on anyone else's client.

## Batting feedback

A swing in the lane shows the [batting result panel](batting-result-panel.md), the 3D Bat trail and contact
point, and the values on the menu's Batting result page, as at the main field's plate, to the batter only.

- `BattingFeedback.prefab` is a direct child of the parts root, outside every Collider and Rigidbody hierarchy
  (its visuals may not move otherwise), named `BattingFeedback`: the lane finds it by that name
  (`LocalLaneBehaviour.FeedbackName`). `LocalLaneBehaviour` is in `Gameplay/Ball/` and cannot see the types of
  the feedback, the panel or the menu's batting pages, so it holds them as `UdonBehaviour`.
- `_WireFeedback` sets the feedback's `infoPage` and the panel's `settings` from the lane's `battingInfoPage`
  and `battingPanelSettings` right after instantiating, before the parts' own Start, where the panel registers
  with the settings. RESULT PANEL and SHOW ON MISS therefore cover the main field and the lanes.
- The Batting result page shows the player's latest result, from the main field or a lane.
- There is no umpire in a lane: a miss is the feedback's own `FinalizeMiss` (Bat speed at the closest approach
  at least `missSwingSpeed`, 5 m/s), not the umpire's swing window. A hard check swing can show as a miss; it
  changes no count.
- An unused lane does no work per frame: the feedback runs only from a pitch to the Ball's reset, and the panel
  has no Update.

## Local-only parts

`localOnly` reuses the shared code paths:

- `BallBehaviour` treats this client as its only owner and publisher (`IsLocalOwner`, `OwnerId`):
  Stage, Pitch, Hit and fielding snapshots are accepted at once by `QueueSnapshot -> PublishPending`
  and never serialized; it keeps no possession history and sends no Hit event.
- `BattingPitcherBehaviour` treats this client as controller, applies edits without Ownership and
  commits each reservation directly instead of waiting for `OnPostSerialization`. Settings and the
  playlist start from the prefab values and never leave the client.
- `StrikeZoneBehaviour` (the batter box) needs no claim and serializes nothing.
- `BatContactBehaviour` binds the local player's PlayerObject `BatMotionBehaviour` and applies
  results only to its own Ball. Another player's bat is a remote copy on this client and is never
  a contact source.

Flight, aerodynamics, bounce, spin decay, aim, contact quality, batted-ball results and manual
pitching are the same code as on the main field.

## Validation

**Tools > VVBC > HomePlate > Validate Package Prefabs** checks this prefab and its parts prefab with
HomePlateSet; **Validate Open Scenes** checks every lane (`HomePlateConnections.CheckLocalLane`). Entering Play
and building a world make the same check and log an error:

- the lane: Sync None, no nested lane, no `VRCObjectSync`, and no machine, HomePlate, Ball or mound
  placed inside it;
- `partsPrefab` is a prefab asset (`CheckLaneParts`): identity root; exactly one machine, HomePlate,
  Ball and mound; the machine, HomePlate and Ball `localOnly` and connected; the machine model
  starts hidden; the mound's `strikeZone` is the parts' HomePlate and its `fieldMode` and
  `playerSettings` are empty; the HomePlate's `occupantOnlyObjects` is empty; no lane, page or
  switch inside;
- one batting feedback and one result panel in the parts: the feedback is a direct child of the root outside
  every Collider and Rigidbody hierarchy (the lane's parents included), its `contact` and `flight` are the parts' ContactZone and
  Ball, the two name each other, and `infoPage` and `settings` are empty;
- exactly one page, naming only the local lane (no machine wired); panel hidden at start; one
  Batting and one Pitching switch that name the lane; `batSwitches` inside the lane;
- the references set at Start (the lane's `pitcher`, `homePlate`, `mound`, `feedback`, the page's `pitcher`, the
  mound's `fieldMode`, `playerSettings`, `statusListener`, the feedback's `infoPage`, the result panel's
  `settings`) are absent from the Udon table: Udon
  reads a stored null GameObject, Transform or UdonBehaviour as the behaviour's own object, so the
  page would read itself as its machine until the lane wires it;
- in a scene with the menu: the lane's menu references are wired (run **Connect Unified Menu In
  Open Scene**); no reference into another lane.

## Verification

- T# tests: `LocalLaneBehaviour` (without parts: state toggling, only the two practices, the machine out only in
  Batting, pitching held unless Pitching, listener registration) and `LocalLaneSwitchBehaviour`.
  Reverting the toggle in `RequestState` turns `EachSwitchTurnsItsStateOnAndBackOff` red.
- ClientSimNet (Ballpark, several clients): see the simulation cases `L1_*` in
  `BallparkTests.LocalLane.cs` for entering the batter box and the mound later or at the same time,
  switching while another player uses the same lane, a late joiner starting from fresh parts,
  the menu listing each client's own lane mound, and the batting result (`L1_LocalLane_BattingResult`: a taken
  pitch, a miss and a contact from each box, on the batter's client only).
- Not verifiable here: a real swing contact (ClientSim cannot swing the PlayerObject Bat) and real
  VRChat clients.
