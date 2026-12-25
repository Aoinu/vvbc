# Virtual Venue Baseball Components

Virtual Venue Baseball Components (VVBC) is a modular, open-source baseball system for virtual reality spaces. The project is currently in early development.

## Requirements

- Unity 2022.3.22f1

VPM dependencies (declared in `package.json`):

- VRChat SDK - Worlds (`com.vrchat.worlds`) 3.10.6
- TsukimiSharp (`com.tsukimicode.udon-tools`) 0.11.0
- VVBC Assets (`org.vvbc.assets`) 0.0.1: models, textures, materials and sounds; it
  depends on Mochie's Unity Shaders (`com.mochie.shaders`)
- VRCUI (`black.kit.vrcui`) 0.14.2 and Launchpad Icons (`black.kit.launchpadicons`) 0.14.1, from
  `https://kurone-kito.github.io/vpm/index.json`: the menu and panel UI

Implicit:

- TextMesh Pro (`com.unity.textmeshpro`, installed with the Worlds SDK) with its
  **TMP Essential Resources** imported (**Window > TextMeshPro > Import TMP Essential Resources**).
  The essential resources are not declared in `package.json`. The package's font assets are in
  `Runtime/Fonts/` and use the TMP SDF shaders from the essential resources. `org.vvbc.assets`
  does not use TextMesh Pro.

Runtime sources are T# in `Runtime/`; Program Assets belong in
`Runtime/TsukimiProgramAssets/`. No generated UdonSharp implementation is distributed.
See the repository `docs/development/tsharp-toolchain.md` for validation.

## Back screen displays

Place `InningScoreboard`, `CountDisplay`, `BaseRunnerDisplay` and two instances
of `BattingOrder` from `Runtime/Prefabs/` under a shared Canvas. Use the root
RectTransforms to position and scale each panel. The package's Match sample
shows one arrangement.

Assign the scene's MatchController to **Match** on each panel. On both batting
orders, assign the RosterManager to **Roster** and select **Away** or **Home**
in **Team**. **Team Name** is an optional local label, with AWAY and HOME as
the defaults. The batting orders remain visible independently of match readiness
when the roster is ready.

In Edit Mode, select a panel's UdonBehaviour and open **Back Screen Preview**.
Set balls/strikes/outs, select the occupied bases, or enable **Sample Lineup**
to edit names, positions and the current batter. Empty a sample name to preview
a vacant row. **Reset Preview** clears the sample output. The preview updates
the selected panel's graphics with Undo support. The appearance fields also
apply at runtime, where the game and roster supply the data.

All text uses the shared Barlow Semi Condensed Bold TMP asset. Keep the global
TextMeshPro **Fallback Font Assets** list empty to use VRChat's built-in fallback.
Multilingual sample names can show missing glyphs in Unity's Editor even with
the correct runtime configuration. See [VRChat's TextMesh Pro documentation](https://creators.vrchat.com/worlds/components/textmeshpro/).

## License

MIT License

### Third-party assets

- `Runtime/Fonts/Archivo/`: Archivo SemiExpanded Black, Copyright 2020 The Archivo Project Authors
  (https://github.com/Omnibus-Type/Archivo), licensed under the SIL Open Font License 1.1
  (`OFL.txt` beside the font). The TMP SDF Font Asset in that folder is generated from it and is
  distributed under the same license. The MIT License does not cover these files.
- `Runtime/Fonts/BarlowSemiCondensed/`: Barlow Semi Condensed Bold, Copyright 2017 The Barlow
  Project Authors (https://github.com/jpt/barlow), licensed under the SIL Open Font License 1.1
  (`OFL.txt` beside the font). The TMP SDF Font Asset in that folder is generated from it and is
  distributed under the same license. The MIT License does not cover these files.
- `Runtime/Fonts/LiberationSans/`: Liberation Sans, Copyright (c) 2012 Red Hat, Inc., digitized
  data Copyright (c) 2010 Google Corporation, licensed under the SIL Open Font License 1.1
  (`LiberationSans - OFL.txt` beside the font). The TMP SDF Font Asset in that folder is a copy of
  TextMesh Pro's essential resource, without its fallback font (VRChat's built-in fallback applies),
  used by the package's prefabs and Editor builders instead of the project's TMP Settings default
  font. The MIT License does not cover these files.
