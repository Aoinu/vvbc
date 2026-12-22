# アップロード前チェック（Upload Checks）

**状態: 2026-12-15 設計決定・実装。2026-12-17 に放送 UI と QvPen・FpsViewer2 も修正し、除外なしで全テスト pass。音と UI の実機確認は未実施。**

VRChat SDK のビルドパネル（Build タブの Review Any Alerts）が出す次の4項目を、本番シーン
`Assets/VirtualVenueBaseballComponents/Scene/Ballpark.unity` に対して自前で検査し、1件でも
該当すれば fail にする EditMode テスト。SDK の判定そのものは呼ばず、同じ条件を書き直している。
SDK 側の判定の変化は、SDK 更新時に目視で確認する（後述）。

## 置き場所

- `Assets/VirtualVenueBaseballComponents/UploadChecks/Editor/`
  - `VVBC.UploadChecks.Tests.asmdef`：Editor 専用、`UNITY_INCLUDE_TESTS` のときだけコンパイル、
    `autoReferenced: false`。
  - `UploadChecksTests.cs`：テスト本体（`VVBC.UploadChecks.Tests.UploadChecksTests`）。
  - `UploadCheckExclusions.json`：除外リスト。
- 対象シーンが Assets 側にあるため、パッケージではなく Assets 側に置く。

## 実行

- マイルストーンの最初の手順として、Unity Test Runner（EditMode）でアセンブリ
  `VVBC.UploadChecks.Tests` を実行し、全件 pass を確認する（[toolchain](tsharp-toolchain.md#required-local-gates)）。
  毎回の作業の手順には含めない。
- 未保存の変更があるシーンが開いていると、破棄せずに全テストを fail にする。Play Mode 中も fail。
- 実行前のシーン構成を記録して Ballpark を単独で開き、終了後に元の構成へ戻す（パスのない
  Untitled シーンを開いていた場合は戻せないので Ballpark が開いたままになる）。
- 収集範囲は SDK の `GatherComponentsOfTypeInScene` と同じ（`Resources.FindObjectsOfTypeAll`、
  非アクティブも含む、`NotEditable`／`HideAndDontSave` を除く）で、Ballpark シーン内に限る。
- fail のメッセージは、SDK のように最初の1件だけでなく全件を、階層パスと出どころ（オブジェクトを
  定義しているプレハブのアセットパス、シーンに直接置かれたものは `scene`）付きで列挙する。

## 検査項目

| テスト | fail 条件 | SDK の該当箇所（`com.vrchat.worlds/Editor/VRCSDK/SDK3/VRCSdkControlPanelWorldBuilder.cs`） |
|---|---|---|
| `SpatialAudio` | AudioSource に `VRCSpatialAudioSource` が付いていない。2D／3D の両方（2D の判定は `IsAudioSource2D` と同じで、表示の区別にだけ使う） | `OnGUISceneCheck` の AudioSource ループ（"Found 2D/3D audio source with no VRC Spatial Audio component"） |
| `ParticleRoll` | `ParticleSystemRenderer.renderMode == Billboard` かつ `allowRoll` | "Found one or more particle systems set to roll with the camera" |
| `DefaultUiShader` | Graphic の `material` と `materialForRendering` のシェーダー名がどちらも `UI/Default`（`TMP_SubMeshUI` は `sharedMaterial` で判定、読み取りで例外が出るものは対象外）。シェーダー `VRChat/Mobile/Worlds/Supersampled UI` が見つからなければ fail | "Found one or more UI graphics using Unity's built-in UI shader" |
| `BoxMipFilter` | Renderer の sharedMaterials が参照するテクスチャのうち、`TextureImporter` でミップマップ有効かつ `mipmapFilter == BoxFilter` のもの。テクスチャごとに1行 | `VerifyTextureMipFiltering` → `VRCSdkControlPanel.GetBoxFilteredTextureImporters`（`com.vrchat.base`） |
| `ExclusionList` | 除外リストの書式の誤り、またはどれにも一致しなかった除外項目 | — |

`DefaultUiShader` の補足：3D の TextMeshPro（`TextMeshPro`）も Graphic として検出される。描画は
MeshRenderer 側のフォントマテリアルで行われるので実際には影響しないが、SDK と同じく検出する。
扱いは除外リストで決める。

## 除外リスト（`UploadCheckExclusions.json`）

```json
{ "exclusions": [
  { "check": "DefaultUiShader", "hierarchy": "AiActors/", "reason": "3D TextMeshPro は MeshRenderer で描画される" },
  { "check": "BoxMipFilter", "asset": "Packages/net.ureishi.qvpen/", "reason": "外部パッケージ" }
] }
```

- `check`：`SpatialAudio`、`ParticleRoll`、`DefaultUiShader`、`BoxMipFilter` のいずれか、または `*`。
- `hierarchy` と `asset` のどちらか一方を指定する（どちらも前方一致、大文字小文字を区別）。
  - `hierarchy`：シーン内の階層パス（ルートから `/` 区切り）。
  - `asset`：出どころのプレハブのパス。`BoxMipFilter` ではテクスチャのパスにも一致する。
- `reason` は必須。
- 書式の誤り（不明な check、一致指定がない・両方ある、reason が空）と、どの検出にも一致しなかった
  項目は `ExclusionList` テストが fail にする（直し終わった除外を残さないため）。
- 何を除外するかは別途検討する。

## 生成側での対処（`Packages/org.vvbc.core/Editor/UploadReadiness.cs`）

シーンへの Auto Fix はビルダーの再実行で消えるので、プレハブとビルダーの側で直す。

- `AddSpatialAudio`：`VRCSpatialAudioSource` を付ける。値は、付いていない音源にクライアントが
  実行時に付けるものに合わせる（コンポーネントの既定値 = 公式ドキュメントの既定値：Gain 10 dB、
  Near 0、Far 40 m、Volumetric Radius 0、`UseAudioSourceVolumeCurve` オフで逆二乗減衰、
  AudioSource の Max Distance や Rolloff は効かない）。2D 音源（`IsAudioSource2D`）は SDK の
  Auto Fix と同じく `EnableSpatialization` をオフにする。付いていない 2D 音源を実行時に
  クライアントがどう扱うかは公開情報では確定できないため、2D のまま鳴らす意図を優先した。
  呼び出し元：`UmpireConsoleBuilder`。
- `ApplySuperSampledUi`：`UI/Default` で描画する Graphic の `m_Material` に SDK の
  `VRCSuperSampledUIMaterial`（GUID 参照）を設定する。ワールド空間の TextMeshPro はフォント
  マテリアルで描画されるので、Graphic 側の設定は描画に影響しない。呼び出し元：`MenuBuilder`、
  `BattingResultPanelBuilder`、`AiFieldersBuilder`、`MatchBatterBoxBuilder`、`PitchTypeTooltipBuilder`、`BroadcastBuilder`。
- `UmpireCallEffectBuilder`：Billboard の `allowRoll = false`、テクスチャのミップマップを Kaiser。
  `PitchTypeTooltipBuilder`：テクスチャのミップマップを Kaiser。
- ビルダーを持たないプレハブ（`HomePlate`、`TagContactFeedback`、`PitchPlaylistRow`、
  `PitchSettingsPage`）と Ballpark に直接置かれたもの（`Bases/*/TouchBox` の音、AI アイコンなど）は
  2026-12-15 に一度だけ直接修正した。以後の後退はこのテストが検出する。

除外は現在なし。2026-12-15 に QvPen（`Packages/net.ureishi.qvpen/`）、FpsViewer2（現 `Assets/VVBCPrivate/FpsViewer2/`）、
PUDDLE（現 `Assets/VVBCPrivate/Anagura_Works/`、`BoxMipFilter`）をリポジトリ外として除外したが、2026-12-17 に
Ballpark 上の QvPen と FpsViewer2 を直接修正し、PUDDLE は該当がなくなったため、すべて外した。

## SDK 更新時の目視確認

VRChat SDK（`com.vrchat.worlds`／`com.vrchat.base`）を更新したら、上表の該当箇所の条件と
メッセージを読み比べ、変わっていればこのテストを合わせる。あわせて Ballpark で Build タブを開き、
このテストが pass しているのに4項目のいずれかが表示されていないかを確認する。
