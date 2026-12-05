# VVBC 共通設定管理 — 実装前データ監査

共通設定管理システム（ScriptableObject → 各Sceneの `VVBCConfigRoot` へBake）を導入する前に、既存のScene・Prefab・T#コード・UdonBehaviourのシリアライズデータを監査した記録。**監査のみ。実装・データ変更は行っていない。**

---

## 1. Executive Summary

| 項目 | 値 |
|---|---|
| ブランチ / Commit | `feature/unified-menu-ui` / `3e41a2bab89927f9af399f610b06410af8201efc`（作業ツリーに監査前からの未コミット変更あり: `PitchReticle.png.meta`、`EditorBuildSettings.asset`、`TimelineSettings.asset`、`org.vvbc.assets` サブモジュール内テクスチャ meta 2件。監査対象外で、監査中は変更していない） |
| `org.vvbc.assets` サブモジュール | `5c1c72c`（`feature/batting-pitcher-ui-playlist`） |
| 調査日時 | 2026-12-03 02:00–03:10 (JST) |
| 調査Scene | **15**（core Samples 6、`org.vvbc.assets` 1、`Assets/Development` 8。うち `Unsaved/Ballpark_unsaved_20261203.unity` はバックアップで、集計では参考扱い） |
| 調査Prefab | **49**（core `Runtime/Prefabs` 42、PracticeSpace用 Variant 1、`org.vvbc.assets` 1、`Assets/Development` 5） |
| コンポーネント | UdonBehaviour 2,685（VVBC以外のQvPen・FpsViewer・UIColor等を含む）/ VVBC T#プログラム 79種 / AudioSource 136 |
| 音声関連T# Behaviour | 7種（`BallBehaviour`、`FeedbackImpactAudioBehaviour`、`GloveBehaviour`、`TagContactFeedbackBehaviour`、`UmpireCallBehaviour`、`MatchPresentationBehaviour`、`AutomaticKnockBehaviour`）+ 呼び出し経路として `BatContactBehaviour`、`BatBehaviour` |
| Phase 1 共通設定候補 | **61項目**（AudioClip参照 21、音量・ピッチ・速度範囲 40） |
| Phase 1 項目の実効値競合 | **5件**（下記 §3.1 C1–C5）。ほかにローカルSandboxの古いOverride 1件、3D音響（Local扱い）の相違 1件 |
| 全VVBCフィールドで実効値が分岐している項目 | 79フィールド（意図的なScene固有値を含む。§3.3） |
| 未確認・要技術検証 | **9件**（§6.3） |
| Phase 1 移行可否 | **開始可能**。§8 の判断 D1–D4 は決定済み、§9 の着手前検証 V1・V2 は確認済み（V3 は実装中に確認） |

### 調査方法

1. Runtime T# ソースから音声再生経路を抽出（`AudioClip` / `AudioSource` / `Play` / `PlayOneShot` / `volume` / `pitch`）。
2. Unity Editor 上で **読み取り専用** の C# を実行し、全対象Prefab・Sceneの各UdonBehaviourについて次を取得した。
   - `publicVariables` の保存値（あれば）と、Tsukimi Program Asset のコンパイル済みHeap初期値
   - Prefabインスタンスの場合、対応するPrefab Asset側の保存値（`PrefabUtility.GetCorrespondingObjectFromSource`）
   - `serializedPublicVariablesBytesString` / `publicVariablesUnityEngineObjects` のProperty Modification有無（＝変数表全体のOverride）
   - AudioSource（clip、volume、pitch、spatialBlend、距離、rolloff、doppler 等）と `VRCSpatialAudioSource`
3. Prefab は `AssetDatabase.LoadAssetAtPath`（インスタンス化しない）、未オープンSceneは `OpenScene(Additive)` → 読み取り → `CloseScene(removeScene: true)`（保存なし）。開いていた `Ballpark.unity` は未Dirtyのまま。監査前後で `git status`（本体・サブモジュール）に差分なし。
4. 実効値 = 保存値があればそれ、なければProgram AssetのHeap初期値（`UdonFields.Read` と同じ優先順位）。

### 範囲外

- サードパーティのScene・Prefab（`Assets/TowelCloud`、`VeryAnimation`、`Shinano`、`FpsViewer2`、`Mochie`、`[Pini_3D_Prod]`、`#Siyu`）。VVBCコンポーネントを含まない。
- VRChatクライアント・ClientSimでの実際の聞こえ方（実行していない）。
- `Tools/VVBC.Toolchain/.state/*` の一時展開。

---

## 2. Audio Configuration Inventory

### 2.1 音声ごとの経路

| Setting ID | 用途 | Component / Field | Clipの設定場所 | 音量・ピッチ計算 | トリガー | ローカル / リモート | AudioSource | Clip未設定時 |
|---|---|---|---|---|---|---|---|---|
| `bat.contact` | 打球音（打撃・自動ノック） | `FeedbackImpactAudioBehaviour.contactClip`（Bat Body）`FeedbackImpactAudioBehaviour.cs:25` | Udon変数。AudioSource.clipは再生時に上書き | `volume = Lerp(contactMinVolume, contactMaxVolume, strength)`、`pitch = Lerp(contactMinPitch, contactMaxPitch, strength)`（`:85-93`） | ローカル: `BatContactBehaviour.cs:480` → `PlayLocalContact`（＋VRハプティクス）。リモート: Hit Snapshot受信 → `BallBehaviour.PlayBatContactAudio`（`BallBehaviour.Network.cs:1180`）がバッターのPlayerObject Batを`GetProgramVariable("vvbcBatContactEffects")`で探して`PlayRemoteContact`。自動ノック: 打ち出したクライアントが自分のBatで同経路（`AutomaticKnockBehaviour.Cycle.cs:378`、強さ = 速度 / `hitSoundFullSpeedKmh`） | 両方。リモートは `maximumHitAudioAge`(0.75s) 以内のみ | `Bat/Contact Audio`（Bat直下、再生時に接触点へ移動） | 無音（`:72`） |
| `bat.drop` | バット落下・衝突音 | `FeedbackImpactAudioBehaviour.impactClip` | 同上 | `ImpactVolume(speed, minimumSpeed, maximumSpeed, minimumVolume, maximumVolume)`、`pitch` 固定（`:46-54,108-113`） | Body所有者の`OnCollisionEnter`（`cooldown` 0.2s）→ `BatBehaviour.SendImpact` → 他クライアント`ReceiveImpact`（`BatBehaviour.cs:720-746`、10回/s制限） | 所有者ローカル → ネットワーク中継 | `Bat/Body/Drop Audio` | 無音 |
| `ball.bounce` | ボールのバウンド音 | `BallBehaviour.impactClip`（`BallBehaviour.Audio.cs:7`） | Udon変数。再生時に`impactAudio.clip`へ代入 | Bat dropと同じ式（別フィールド、`cooldown` 0.1s） | 各クライアントの物理衝突（`requireLocalOwner`=false） | 各クライアント独立。同期なし | `Ball/Audio/Bounce` | 無音 |
| `ball.wind` | 飛球の風切り音 | `BallBehaviour.windClip`（`:44`） | Udon変数 | `Clamp01((v - windStartSpeed)/(windMaxSpeed - windStartSpeed)) * windMaxVolume` を毎フレーム（`:50-64`） | 飛行中の`UpdateWind`。`windAudio.clip != windClip` のときだけ開始する1ショット、リセットでclipをnullに戻す | 各クライアント独立 | `Ball/Audio/Wind` | 無音・停止 |
| `glove.catch` | 通常の捕球音 | `GloveBehaviour.normalCatchClip`（`GloveBehaviour.CatchEffects.cs:14`） | Udon変数 | `Lerp(catchMin*, catchMax*, InverseLerp(catchSlowSpeedKmh, catchFastSpeedKmh, km/h))`、volume 0–1、pitch 0.5–2 にクランプ | `BallBehaviour` が捕球を判定 → `PlayCatch` | ローカル捕球者は即時（＋ハプティクス）。リモートは `maximumCatchAudioAge`(0.75s) 以内、見えているグローブのソケット位置で | `Glove/CatchAudio1..2`（空いている方を使用） | 無音 |
| `glove.fastPitchCatch` | 速球捕球音 | `GloveBehaviour.fastPitchCatchClip` | 同上 | 同上 | 投球かつ `>= fastPitchThresholdKmh` | 同上 | 同上 | **`normalCatchClip` にフォールバック**（`:88-92`） |
| `tag.contact` | タッチ接触音 | （Behaviourにclipフィールドなし） | **AudioSource.clip** に直接 `TagContact.wav` | `sound.volume = volume`（`TagContactFeedbackBehaviour.cs:126`） | 野手クライアント即時（`PlayLocal`）、他はMatchManager Ownerの承認通知（`PlayConfirmed`、`maxAgeSeconds` 1.5s） | 両方、event idで重複排除 | `MatchManager/TagContactFeedback/Sound` | AudioSourceにclipが無ければ無音 |
| `umpire.<call>` ×11 | 審判コール（Play/Ball/Strike/StrikeThree/Foul/Fair/Out/Safe/Time/Walk/HitByPitch） | `UmpireCallBehaviour.<call>Clip`、`<call>Volume`（`UmpireCallBehaviour.cs:47-68`） | Udon変数 | `PlayOneShot(clip, VolumeFor(call))`（AudioSource.volumeと乗算）、長さは`audioSource.pitch`で換算 | 同期済みPlayStateのルーリングから各クライアントが生成。`maxCallAgeSeconds` 3s、`callSpacingSeconds` 0.7s | 各クライアント独立（同期済み状態から） | `MatchManager/UmpireCall`（`twoDimensional`=trueで2D化） | テキストのみ。**StrikeThree→Strike、Walk→Ball のclip・音量フォールバック**（`:378-410`） |
| `crowd.<effect>` ×3 | 歓声・落胆・拍手 | `MatchPresentationBehaviour.cheer/groan/applauseClip`, `*Volume` | Udon変数 | `audioSource.volume = VolumeFor`、再生前に`Stop`（1チャンネル） | 審判のボタン → ネットワークイベント → 受信側で審判か確認 | 全員（後参加者は再生しない） | `MatchManager/Presentation`（Startで2D化） | 無音 |

自動ノック（`AutomaticKnockBehaviour`）は独自のClip・AudioSourceを持たず、`bat.contact` をそのまま使う（`docs/development/automatic-knock.md#hit-sound`）。共通化はすでに達成されている。

### 2.2 実効値（AudioClip）

GUIDは `Assets/Development` のローカル資産を含む。`(D)` はProgram Asset初期値（保存値なし）。

| Setting ID | 実効値 | 該当 |
|---|---|---|
| `bat.contact` | `Assets/Development/Sounds/bat_contact.mp3` {d3ead63852d2a2444b1eb66bfacb069f} | `VVBCPlayerObjectTemplate.prefab`（tracked）、Dev Template、core Samples 4（Bullpen/LaneIsolation/Match/PracticeSpace）、Ballpark、TestStadium |
| | null (D) | `Bat.prefab`、Sandbox、Sandbox_BattingFeedback |
| `bat.drop` | `Assets/Development/Sounds/bat_drop.mp3` {692d24ee2b33dab439a7aaf770529d2b} | `Bat.prefab`以外の全11箇所 |
| | null (D) | `Bat.prefab` |
| `ball.bounce` | `Assets/Development/Sounds/ball_bounce.wav` {27229eba3ca1cd14da3641e12e9f9549} | Ballpark / TestStadium の `AutomaticKnock/SharedRig/Ball`、Sandbox の `Ball` |
| | null | それ以外の全Ball（30箇所。Ballparkの `Bullpens/*/HomePlateSet_*/SharedRig/Ball` 4個を含む） |
| `ball.wind` | `Packages/org.vvbc.assets/Runtime/Sounds/wind_noise.ogg` {d8fea92cf6f354e42b18bb50f28efec0} | 全34 Ball（一致） |
| `glove.catch` | `Assets/Development/Sounds/catch.mp3` {eaab5a4259038eb498511be1ef05bb99} | Dev Template、Ballpark、TestStadium |
| | null | `Glove.prefab`、`VVBCPlayerObjectTemplate.prefab`、core Samples 4、Sandbox 2 |
| `glove.fastPitchCatch` | `Assets/Development/Sounds/catcher_catch.mp3` {71f7f211775bd084a818c10235089731} | Dev Template、Ballpark、TestStadium |
| | null | 上と同じ8箇所 |
| `tag.contact` | `Packages/org.vvbc.core/Runtime/Sounds/TagContact.wav` {7d602bb06f6580f4e9cf353bf23aee2e}（AudioSource.clip） | 全6箇所（一致） |
| `umpire.play` | `Assets/Development/Sounds/UmpireCalls/UmpirePlayCall.ogg` {fd70bfe396d0a4648941eda2e4d84df8} | Match.unity（tracked）、Ballpark、TestStadium |
| `umpire.ball` | `.../Sports Human Voice Male Young Man Baseball Umpire Ball 04.wav` {b7466add172323348b0647c54a07c55c} | 同上 |
| `umpire.strike` | `... Strike 02.wav` {81ae2d51475d88e439ec2ffa8b6a73d5} | 同上 |
| `umpire.foul` | `... Foul Ball 02.wav` {2e13cbfe23c71104896472723920e51a} | 同上 |
| `umpire.out` | `... You're Out 01.wav` {f2accb3815cbf5e478046f1a1aba3889} | 同上 |
| `umpire.safe` | `... Safe 03.wav` {19617cb6ee9ae7243b77fe527ea7dd01} | 同上 |
| `umpire.time` | `... Time 02.wav` {e0129aa969c3f0547b6ee29a1f392eec} | 同上 |
| `umpire.*`（上記7種） | null (D) | `MatchManager.prefab` |
| `umpire.strikeThree / fair / walk / hitByPitch` | null（全箇所） | 意図的な未設定。StrikeThree・Walkはフォールバックあり。Fair・HitByPitchはテキストのみ |
| `crowd.cheer / groan / applause` | null（全箇所） | 意図的な未設定（パッケージは音源を同梱しない） |

`Assets/Development/Sounds/Fielding/tag.wav` {8844075574eed8c4382877022b26022a} はどこからも参照されていない。

### 2.3 実効値（音量・ピッチ・速度範囲）

以下はすべて **全インスタンスで一致**（相違なし）。

| Setting ID | Field | 実効値 | ソース初期値 | 保存状況 |
|---|---|---|---|---|
| `bat.contact` | contactMinVolume / contactMaxVolume | 0.45 / 1 | 同じ | 一部保存（Template系） |
| | contactMinPitch / contactMaxPitch | 0.8 / 1.2 | 同じ | 同上 |
| `bat.drop` | minimumSpeed / maximumSpeed | **1** / 10 | 0.8 / 10 | minimumSpeed=1 は全箇所で保存値（`Bat.prefab`由来） |
| | minimumVolume / maximumVolume / pitch | 0.35 / 1 / 1 | 同じ | |
| `ball.bounce` | minimumSpeed / maximumSpeed | 0.8 / 10 | 同じ | |
| | minimumVolume / maximumVolume / pitch | 0.35 / 1 / 1 | 同じ | |
| `ball.wind` | windStartSpeed / windMaxSpeed / windMaxVolume | 20 / 40 / 0.35 | 同じ | |
| `glove.catch*` | catchSlowSpeedKmh / catchFastSpeedKmh | 30 / 150 | 同じ | |
| | catchMinVolume / catchMaxVolume | 0.35 / 1 | 同じ | |
| | catchMinPitch / catchMaxPitch | 0.9 / 1.1 | 同じ | |
| | **fastPitchThresholdKmh** | **130 / 100（不一致、C4）** | 130 | |
| `tag.contact` | volume | 0.8 | 0.8 | AudioSource.volumeにも0.8（再生時に上書きされるので効果なし） |
| `umpire.*` | 11個の`<call>Volume` | 全て1 | 1 | 全箇所Heap初期値 |
| `crowd.*` | 3個の`*Volume` | 全て1 | 1 | 全箇所Heap初期値 |
| knock | hitSoundFullSpeedKmh | 160 | 160 | |

### 2.4 AudioSource / VRCSpatialAudioSource（Scene/Prefab Local）

| Source | spatialBlend | min / max distance | rolloff | VRCSpatial Gain / Far / Use Volume Curve | 相違 |
|---|---|---|---|---|---|
| `Bat/Contact Audio` | 1 | 1 / 350 | Custom | 20 / 40 / on | なし（12箇所） |
| `Bat/Body/Drop Audio` | 1 | 1 / 250 | Custom | 10 / 40 / on | なし（12） |
| `Ball/Audio/Bounce` | 1 | 1 / **20** | Custom | 10 / 40 / on | なし（34）。ただし `batting-feedback.md` の表は 250 m |
| `Ball/Audio/Wind` | 1 | 1 / **10** | Custom | 10 / 40 / on | なし（34）。ただし同表は 200 m |
| `Glove/CatchAudio1..2` | 1 | 1 / **350 または 200** | Custom | VRCSpatialはDev Template系の8箇所のみ | **maxDistance 350/200、dopplerLevel 1/0、VRCSpatialAudioSourceの有無がpackage TemplateとDev Templateで異なる** |
| `TagContactFeedback/Sound` | 1 | 1.5 / 30 | Linear | なし | なし（6） |
| `MatchManager/UmpireCall` | 0 | 6 / 90 | Linear | なし | なし（5） |
| `MatchManager/Presentation` | 0 | 1 / 500 | Logarithmic | なし | なし（5） |

全AudioSourceの`clip`は `TagContactFeedback/Sound` 以外null、`playOnAwake`=false。VVBC以外の `YamaPlayer/Audio Source`（Ballpark/TestStadium）と、Sandbox_BattingFeedback の旧 `VVBC Batting Pitcher/Bounce Audio`（参照元Behaviourなし）は対象外。

---

## 3. Prefab / Scene Override Analysis

### 3.1 Phase 1 項目の実効値競合

| # | Setting ID | 問題 | 値 | 動作への影響 |
|---|---|---|---|---|
| **C1** | `bat.contact`, `bat.drop` | 追跡対象 `Packages/org.vvbc.core/Runtime/Prefabs/VVBCPlayerObjectTemplate.prefab` が、Nested `Bat.prefab` の Body `FeedbackImpactAudioBehaviour` の変数表全体をOverrideし、**未追跡のローカル資産** `Assets/Development/Sounds/bat_contact.mp3` / `bat_drop.mp3` を参照している（commit `cd1cee0` 以降）。`Bat.prefab` 自体はnull | Template: 上記GUID / Bat.prefab: null | このリポジトリのcloneや利用者のプロジェクトではMissing参照になり無音。開発環境では鳴る。設計文書（`bat-system.md`「The package does not supply clips」）と食い違う |
| **C2** | `ball.bounce` | `ball_bounce.wav` は Ballpark/TestStadium の自動ノック用Ballと Sandbox のBallだけに設定。同じScene内のブルペン `HomePlateSet` のBallや他Sceneは全てnull | 4箇所設定 / 30箇所null | 同じ球場内でも、ノックの球はバウンド音が鳴り、投球の球は鳴らない。共通化すると全Ballで鳴るか全Ballで無音になる（§8 D2） |
| **C3** | `glove.catch`, `glove.fastPitchCatch` | 捕球音はDev Template（`Assets/Development/Prefabs/VVBCPlayerObjectTemplate Development.prefab`）とそれを使うBallpark/TestStadiumのみ。package Templateとcore Samplesはnull | Dev: catch.mp3 / catcher_catch.mp3、他: null | Samplesでは捕球音なし |
| **C4** | `glove.fastPitchThresholdKmh` | Dev Template系だけ100 | 100（Dev Template, Ballpark, TestStadium）/ 130（ソース初期値、他8箇所） | 100〜130 km/h の投球の捕球音が変わる |
| **C5** | `umpire.*` clips | `MatchManager.prefab` はclipなし。Scene側（追跡対象 `Samples/Scenes/Match.unity` と Ballpark/TestStadium）がローカル資産 `Assets/Development/Sounds/UmpireCalls/*` を参照 | 7種設定 / prefab null | 設計どおり（`automatic-umpire.md` §Audio material）だが、追跡対象SceneにMissing参照の可能性がある点はC1と同じ |

### 3.2 Overrideの構造的な問題

1. **UdonBehaviourのOverrideは変数表単位**。`serializedPublicVariablesBytesString` と `publicVariablesUnityEngineObjects` がまとめてOverrideされるため、Prefab側のフィールドを1つ変えても、変数表をOverrideしたインスタンスには伝わらない。変数表全体のOverrideを検出した主な箇所:
   - `VVBCPlayerObjectTemplate.prefab`: `Bat/Body` FeedbackImpactAudio、`Bat/Motion` BatMotion、`Glove` GloveBehaviour
   - `HomePlateSet.prefab`: `SharedRig/Ball`、`HomePlate`、`ContactZone`、`PitchCrossing`、`BattingPitcherMachine`、`PitchSettingsPage`
   - Scene側: core Samples 6 Sceneで計48件（Bullpen 19、Match 15、PracticeSpace 7、LaneIsolation 3、Roster 3、Locomotion 1）、Ballpark/TestStadiumの `UmpireCall`、Glove等多数

   既知の事例: Body FeedbackImpactAudio の `minimumSpeed`=1、`requireLocalOwner`=true、`bat`、`cooldown` は Template 側にも明示的に書く必要があった（commit `1490500`）。共通設定移行の主な動機になる。
2. **Sandbox系の古いOverride**（ローカルSandbox、追跡対象外）: `Sandbox.unity` / `Sandbox_BattingFeedback.unity` の `VVBCPlayerObjectTemplate/Bat/Body` は変数表がOverrideされ、`bat`=null、`contactAudio`=null、`contactClip`=null。`vvbcBatContactEffects` も未設定。これらのSceneでは打球音・リモート落下音・リモート打球音が鳴らない。Sandboxの `BatMotion.powerCurve` / `radiusCurve` もnull（実行時に既定カーブを生成）。
3. **AudioSource側とUdon側の二重設定**: `TagContactFeedback/Sound` の AudioSource.volume 0.8 は `TagContactFeedbackBehaviour.volume` に毎回上書きされ、効果がない。その他のAudioSourceのvolume / clipも、Behaviourが再生時に上書きする（UmpireCallだけは `PlayOneShot` の音量にAudioSource.volumeが**乗算**される）。
4. **プログラムに存在しない保存値**（コード側で削除・改名済み）: `BattingPitcherBehaviour`（courseMask、pitchSpinAxes、pitchType、presetAssetGuid）がDev `VVBC Batting Pitcher.prefab` 系に3件、`ThrowAimBehaviour`（velocityWindowSeconds、maxTrackingSpeed）が6件、`ManualPitchBehaviour`（rangeMarker、release*Marker / Line）が4〜5件、Sandboxの `BatContactBehaviour.powerCurve`。実行時には読まれない。Tsukimi の Inspector を描画すると `ShouldDropStoredValue` で削除されるため、その時点でDirtyになる。
5. **型不一致の保存値**: `BallBehaviour.pickup`（保存型 `VRC_Pickup`、プログラム型 `VRCPickup`）がBallを含む全Prefab/Scene、`PlayerPerkBehaviour.changeListeners`（`UdonBehaviour[]` / `Component[]`）が全Template系。Tsukimi Inspector の `MatchStoredType` が描画時にエントリを作り直す。現状の動作には影響していない（音声とは無関係）。
6. **未使用Prefab**: `Runtime/Prefabs/BallImpactAudio.prefab`（AudioSource + VRCSpatialAudioSource、Behaviourなし）はどのScene・Prefab・コード・文書からも参照されていない。Ball内蔵の `Audio/Bounce` に移行する前の残骸と思われる。

### 3.3 Phase 1 以外で実効値が分岐している主な項目（参考）

79フィールドのうち、Scene固有の配置値（`baseIndex`、`isLeft`、`team`、`displayName`、色、`localOnly`、診断フラグ等）を除いた、バランス・物理に関係するもの:

| Field | 値（該当） |
|---|---|
| `BatMotionBehaviour.powerCurve` | `Bat.prefab`: 13キーの既定カーブ（`CreateDefaultPowerCurve`相当）/ `VVBCPlayerObjectTemplate`系・全Scene: 4キーの調整済みカーブ (0,0)(1.7247,0.00398)(10.311,0.8155)(40,1) / Sandbox: null → 実行時生成 |
| `BatMotionBehaviour.radiusCurve` | `Bat.prefab`: 0.0084→0.0334 m / Template系: 0.0634→0.09 m / Sandbox: null |
| `BatMotionBehaviour.sweetSpotNormalized` | 0.8421（全般）/ 0.7953（Sandbox、ソース初期値） |
| `BatContactBehaviour.spinCurve` | `BatContact.prefab`: (0,0)(1,1) / HomePlate系27箇所: 3キー調整済み / Sandbox: null |
| `BatContactBehaviour.maxSpinRpm` / `zoneHalfSize` / `contactTime` | 2000 / (0.4,0.4,0.8) / 0（`BatContact.prefab`）と 3000 / (0.4,0.5,1.2) / 0.14（HomePlate系） |
| `BallBehaviour.magnusCoefficient` | 0.00055（大半）/ 0.00045（PracticeSpace）/ 0.001（core `Bullpen.unity`、Sandbox） |
| `BallBehaviour.battedSpinHalfLife` | 5 / 15（PracticeSpace） |
| `GloveBehaviour.minScale / maxScale` | 0.8 / 1.2（package）と 0.5 / 2（Dev Template系） |
| `ThrowAimBehaviour.slowArmSpeed / fastArmSpeed / maxErrorDegrees` | 監査時: 2 / 10 / 0（prefab、Bullpen、PracticeSpace）と 5 / 20 / 8（Ballpark、TestStadium）。2026-12-05 に Ballpark の値（5 / 20 / 0、仰角上限 30°）で VVBC Config へ移行済み（[config-system.md](config-system.md#fielding-settings)） |
| `StrikeZoneBehaviour.topHeightRatio / eyeToHeightOffset` | 0.58 / 0.2（HomePlate系）と 0.535 / 0.1（`StrikeZoneAndPhantom.prefab`、Sandbox） |
| `WorldSettingsBehaviour.runSpeed / strafeSpeed / voiceDistance*` | Scene固有（Ballpark 7 / 7 / 1–300、TestStadium 7 / 7 / 1–150、他 4 / 2 / 0–25） |

`ManualPitchBehaviour.armSpeedCurve` は20箇所すべて一致。

---

## 4. Configuration Classification

### 4.1 Phase 1（音声）

| Cat. | 項目 | 移行後に削除できる既存フィールド |
|---|---|---|
| **A** Asset Registry | `bat.contact`, `bat.drop`, `ball.bounce`, `ball.wind`, `glove.catch`, `glove.fastPitchCatch`, `tag.contact`, `umpire.*`(11), `crowd.*`(3) — 21 Clip | `FeedbackImpactAudioBehaviour.contactClip / impactClip`、`BallBehaviour.impactClip / windClip`、`GloveBehaviour.normalCatchClip / fastPitchCatchClip`、`UmpireCallBehaviour.*Clip`(11)、`MatchPresentationBehaviour.*Clip`(3)。`tag.contact` は現在AudioSource.clipにあるため、`TagContactFeedbackBehaviour` に再生時の`sound.clip`代入を足す（削除対象のフィールドなし） |
| **B** Balance Config | 上記の音量・ピッチ・速度範囲 40項目（§2.3） | `FeedbackImpactAudioBehaviour.contactMin/MaxVolume, contactMin/MaxPitch, minimum/maximumSpeed, minimum/maximumVolume, pitch`、`BallBehaviour` の同名5項目、`windStartSpeed / windMaxSpeed / windMaxVolume`、`GloveBehaviour.catch*`(6) + `fastPitchThresholdKmh`、`TagContactFeedbackBehaviour.volume`、`UmpireCallBehaviour.*Volume`(11)、`MatchPresentationBehaviour.*Volume`(3)、`AutomaticKnockBehaviour.hitSoundFullSpeedKmh` |
| **C** System Config（Phase 1では移行しない） | `BallBehaviour.maximumHitAudioAge / maximumCatchAudioAge`、`cooldown`（Ball 0.1 / Bat 0.2）、`UmpireCallBehaviour.maxCallAgeSeconds / callSpacingSeconds / textSeconds`、`TagContactFeedbackBehaviour.maxAgeSeconds`、`impactLayers` | — |
| **D** Scene / Prefab Local | 全AudioSource参照（`impactAudio`, `windAudio`, `contactAudio`, `catchAudioSources`, `sound`, `audioSource`）、AudioSourceの3D音響設定とVRCSpatialAudioSource、`UmpireCallBehaviour.twoDimensional / callPosition`、`FeedbackImpactAudioBehaviour.bat / requireLocalOwner`、`BallBehaviour.requireLocalOwner`、ハプティクス（`hapticDuration` 等、Glove `catchHaptics*`）、`AutomaticKnockBehaviour.playHitSound`、`TagContactFeedbackBehaviour.effect / emitCount / effectScale` | — |
| **E** Runtime State | `remoteContactStrength / Position`、`remoteImpactVolume / Position`、`catchSoundsPlayed` 等の診断カウンタ、Wind AudioSourceの`clip`（1ショット判定に使う） | — |

補足:

- **用途が違うので統合しない**: Ball bounce と Bat drop は式とフィールド名が同じでも初期値（`minimumSpeed` 1 / 0.8、`cooldown` 0.2 / 0.1）と用途が違う。別項目として持つ。
- **既に共通化済み**: Bat contact と自動ノックの打撃音。Knockに専用Clipを追加しない。
- **フォールバックの扱い**: `umpire.strikeThree / walk` と `glove.fastPitchCatch` の「null = フォールバック」は設定値の意味の一部なので、共通設定でもnullを有効値として保持する。
- **ハプティクス**は音声ではないため、Phase 1ではLocal（D）のまま残す。将来Balanceに移してもよい。

### 4.2 優先度2（将来の移行対象の棚卸し）

| Cat. | 項目 | 保存場所 | 依存・注意 |
|---|---|---|---|
| B | 打撃パワーカーブ `BatMotionBehaviour.powerCurve` | Udon変数（AnimationCurve）。null時は `CreateDefaultPowerCurve()` を実行時に生成。`SetBattingPowerCurve` は keys だけをコピーする | `Bat.prefab` とTemplateで値が違う（§3.3）。Perkの打撃系（`battedSpeedBonusTopKmh`、`battedSpeedCapKmh`、`speedQualityGamma`、`contactWidthOffset`、`timing*YawDegrees`、各種Cap 14値）は `CaptureBattingDefaults` で基準値として取り込まれる |
| B | バット形状 `radiusCurve`, `batLength`, `sweetSpotNormalized`, `contactStart/EndNormalized`, `contactMargin`, `minimumQuality` | Udon変数。Editorの `VVBCTSharpBehaviourInspector.DrawBatGeometry` が `UdonFields` で編集する | `BattingFeedbackBehaviour` が `radiusCurve` の同一インスタンスへのin-place編集をスナップショットで検出している（`BattingFeedbackBehaviour.Scan.cs:12`）。バットごとの個体差として扱うなら D |
| B | 打球スピン `BatContactBehaviour.spinCurve`, `maxSpinRpm` | Udon変数 | `BatContact.prefab` と HomePlate系で値が違う |
| B | 投球 `ManualPitchBehaviour.armSpeedCurve` | Udon変数 | 全箇所一致。評価時にwrap modeを書き換える（`ManualPitchBehaviour.cs:1668`） |
| B | Perk倍率・段階値 | **コード定数**（`Ball/Perk/PerkCatalog.cs`、`PerkStats`）。シリアライズされていない | 移行にはコード変更が要る。cost・slotは未実装（`player-perks.md#future-cost-and-slots`） |
| C | Ball物理 `magnusCoefficient`, `battedSpinHalfLife`, drag等 | Udon変数 | Sceneで値が分岐（§3.3）。意図的な練習場向けの値か要確認 |
| B/C | 送球 `ThrowAimBehaviour.*ArmSpeed / *ErrorDegrees`（**移行済み**、送球・捕球の他の値とともに [Fielding settings](config-system.md#fielding-settings)）、Glove `min/maxScale`、StrikeZone `topHeightRatio / eyeToHeightOffset` | Udon変数 | Glove・StrikeZoneはBallpark系だけ調整済みの値 |
| D | Locomotion・WorldSettings（走速度、ボイス距離） | Udon変数 | 球場固有。共通化の対象外 |

---

## 5. Proposed Canonical Values（Phase 1）

**一致している項目はそのまま候補値とする。** 競合項目は現状値と候補を示し、確定しない。

| Setting ID | 候補値 | 根拠 / 状態 |
|---|---|---|
| `bat.contact.volume` (min/max) | 0.45 / 1 | 全一致 |
| `bat.contact.pitch` (min/max) | 0.8 / 1.2 | 全一致 |
| `bat.drop.speed` (min/max m/s) | 1 / 10 | 全一致（minは保存値1。ソース初期値0.8とは違うが、実効値は全箇所1） |
| `bat.drop.volume` (min/max)、`pitch` | 0.35 / 1、1 | 全一致 |
| `ball.bounce.speed` (min/max) | 0.8 / 10 | 全一致 |
| `ball.bounce.volume` (min/max)、`pitch` | 0.35 / 1、1 | 全一致 |
| `ball.wind` start / max speed、max volume | 20 / 40 m/s、0.35 | 全一致 |
| `ball.wind.clip` | `wind_noise.ogg` (org.vvbc.assets) | 全一致・パッケージ同梱 |
| `glove.catch` speed slow / fast | 30 / 150 km/h | 全一致 |
| `glove.catch.volume` (min/max)、`pitch` (min/max) | 0.35 / 1、0.9 / 1.1 | 全一致 |
| `tag.contact.clip` / `volume` | `TagContact.wav` (org.vvbc.core) / 0.8 | 全一致・パッケージ同梱 |
| `umpire.*.volume` ×11 | 1 | 全一致 |
| `crowd.*.clip` / `volume` | null / 1 | 全一致 |
| `knock.hitSoundFullSpeedKmh` | 160 | 全一致 |
| `umpire.strikeThree / fair / walk / hitByPitch.clip` | null | 全一致（フォールバック・テキストのみ） |
| **`bat.contact.clip` / `bat.drop.clip`** | 現状: package Template と全Sceneで `bat_contact.mp3` / `bat_drop.mp3`（ローカル資産）、`Bat.prefab` null | **D1で判断** |
| **`ball.bounce.clip`** | 現状: ノック用Ball 2個とSandboxのみ `ball_bounce.wav`、他null | **D2で判断** |
| **`glove.catch.clip` / `fastPitchCatch.clip`** | 現状: Dev系のみ `catch.mp3` / `catcher_catch.mp3`、他null | **D1・D3で判断** |
| **`glove.fastPitchThresholdKmh`** | 現状: 100（Dev系、Ballpark）/ 130（ソース・package） | **D3で判断** |
| **`umpire.play / ball / strike / foul / out / safe / time.clip`** | 現状: Scene側でローカル資産を設定、prefab null | **D1で判断** |

---

## 6. Technical Feasibility

### 6.1 T# 側

| 事項 | 結果 | 根拠 |
|---|---|---|
| `GameObject.Find()` | 使用可。本番コードで既に使っている | `Ball/BallBehaviour.Fielding.cs:74`（`GameObject.Find(ThrowAimRootName)` → `GetComponentInChildren<ThrowAimBehaviour>(true)`）。**非アクティブなGameObjectは見つからない**ので、ConfigRootは常にアクティブのルートオブジェクトにする。T# `test` では notRunnable |
| 型付き `GetComponent<VVBCConfigRootBehaviour>()` | **配置フォルダ次第**。T#のBehaviourから見える型は、自分のフォルダとその配下だけ（プロジェクトで確認済みの制約: Match/ は Ball/ を参照できず、ルートのアダプタ `MatchBallQueryAdapterBehaviour` を経由する）。ConfigRootを `Runtime/` 直下に置くと、ルートのプログラム（`FeedbackImpactAudioBehaviour`、`BatContactBehaviour`、`BattingFeedbackBehaviour`、`PerkEffectsBehaviour` 等）は型付きで参照できる。`Ball/`、`Ball/Fielding/`、`Match/` の `BallBehaviour`、`GloveBehaviour`、`UmpireCallBehaviour`、`MatchPresentationBehaviour`、`TagContactFeedbackBehaviour`、`AutomaticKnockBehaviour` は参照できない | `docs/development/match-state.md`、既存アダプタ構成。**V1で確認済み（§9.1）** |
| `UdonBehaviour.GetProgramVariable()` 方式 | サブフォルダの利用側はこれになる。`GameObject.Find(name).GetComponent(typeof(UdonBehaviour))` → 初回に必要な値を自分のprivateフィールドへコピーする。本番コードに前例あり（`BallBehaviour.Network.cs:1200`）。制約: 名前を文字列で書く（フィールド名の変更に追従しない）、struct・property・`__`で始まる名前は不可（TUKI0296–0298） | 同じGameObjectにUdonBehaviourが複数ある場合、`GetComponent(typeof(UdonBehaviour))` は先頭のものを返すので、ConfigRootは専用GameObjectに1つだけ置く |
| AudioClip / float の受け渡し | 問題なし。現状もUdon変数としてシリアライズ・参照されている | §2 |
| AnimationCurve | `publicVariables`（Odin）でキー・接線・Weight・`weightedMode`・Wrap Modeまで往復保存されていることを実データで確認（例: powerCurve の inWeight/outWeight 0.0245 等）。**GetProgramVariable・型付き参照はどちらも同じインスタンスへの参照を返す**ため、利用側の書き換えが共有される。既存コードは評価時にWrap Modeを書き込む（`BatMotionBehaviour.Batting.cs:247-248`、`ManualPitchBehaviour.cs:1668-1669`。同じ値なので冪等）。`SetBattingPowerCurve` は参照を差し替える、`CaptureBattingDefaults` は複製する | Phase 2で扱う。利用側は読み取り専用で使うか、初回に `CloneCurve` する |
| 無効化コンポーネント / 実行時生成のPrefab | PlayerObject（`VVBCPlayerObjectTemplate` のクローン）はScene内ConfigRootを `Find` で取得できる。Bat Body はPrefab上で非アクティブ（`active=False`）なので、取得は `Start` 固定ではなく**初回使用時に遅延取得**する。遅延イベントは無効なUdonBehaviourでも実行される（既知） | 要ClientSim検証（V3） |
| ConfigRoot自身の初期化順序 | Bake値は `publicVariables` として読み込み時に入る。**ConfigRootのフィールドにコンパイル時に計算できない初期化子を書くと、最初のイベントで実行されてBake値を上書きする**（TUKI0131の説明）ので禁止 | 設計上の制約 |
| キャッシュ後の利用 | 値を自分のフィールドへコピーすれば、以後は現状と同じコスト。`GameObject.Find` は1回だけ | — |
| T# `test` | `GameObject.Find`、`GetComponent<T#>` は notRunnable。設定の読み込みは薄いラッパーに分け、テストからは値を直接与える（既存の `...At(now, serverNow)` パターンと同じ） | 既存テスト（例: `GloveBehaviour` の `CatchVolume` 系）はフィールドを直接設定しているので、コピー先フィールドを残せば影響は小さい |

### 6.2 Editor 側（`Packages/org.vvbc.core/Editor/UdonFields.cs` の再利用）

| 事項 | 再利用できる | 追加が必要 |
|---|---|---|
| `publicVariables` への書き込み | `UdonFields.Write`（値が同じなら何もしない、型がなければ `UdonVariable<T>` を追加） | Bake用に **Undoを記録しない版**（保存時・Play開始時・ビルド時にUndo履歴を汚さない）。`Write` は `Undo.RecordObject` を必ず呼ぶ |
| Program Asset 初期値の読み出し | `UdonFields.Read`（保存値 → Heap初期値） | Bake先シンボルがコンパイル済みProgramに**存在するか**の確認。存在しないシンボルを書くと、Tsukimi Inspectorの描画時に `ShouldDropStoredValue` が削除する（`TsukimiProgramAsset.cs:2062`）。`[HideInInspector] public` フィールドは `inspectorFields` に含まれ、削除されないことを確認済み（`BatBehaviour.vvbcBatContactEffects`） |
| 値の等価性比較 | `UdonFields.ValuesEqual`（UnityEngine.Object・配列・AnimationCurve。カーブは time/value/接線/Weight/weightedMode/Wrap Mode） | Keyframeの旧 `tangentMode` は比較しない（実行時評価には影響しない）。それで十分か確認 |
| Scene Dirty化 / Prefab Override記録 | `UdonFields.MarkChanged`（`RecordPrefabInstancePropertyModifications` + `SetDirty` + `MarkSceneDirty`） | ConfigRootはPrefabインスタンスにしない（変数表Overrideを避ける）運用を推奨 |
| 保存時Bake | — | `EditorSceneManager.sceneSaving` で差分Bake。保存中の `publicVariables` 書き込みは保存に含まれ、保存後もDirtyにならない（**V2で確認済み、§9.1**） |
| Play Mode開始時Bake | — | `EditorApplication.playModeStateChanged`（ExitingEditMode）。Tsukimi側の購読はどれもこの段階で値を書き換えないため、順序の衝突はない（**V2で確認済み、§9.1**） |
| VRChatビルド時のBake・検証 | — | SDKはビルド要求コールバックの後に `SaveOpenScenes` を呼ぶので、保存時Bake（`sceneSaving`）がビルドでも自動で走る。ビルド要求コールバックは検証専用にし、Sceneを書き換えない（**V2で確認済み、§9.1**） |
| T#コンパイル結果との整合 | Tsukimi Inspectorの `MatchStoredType` が型不一致の保存値を作り直す | Bake前にProgram Assetがコンパイル済み・最新であることを確認（`SerializedProgramAssetNoCreate != null`） |

### 6.3 未検証・要技術検証

1. ~~サブフォルダのBehaviourから、ルート配置の `VVBCConfigRootBehaviour` 型を参照できないこと~~ — 確認済み（§9.1）。
2. `GetProgramVariable` で受け取ったAudioClip / AnimationCurveを、各利用側Behaviourの型へキャストして使えること — コンパイルは確認済み（§9.1）。実行はClientSimで確認する。
3. ~~`sceneSaving` 中の `publicVariables` 書き込みが、そのSceneの保存に含まれること~~ — 確認済み（§9.1）。
4. ~~Play Mode開始時のBakeとTsukimi自動コンパイルの順序~~ — 確認済み（§9.1）。
5. ~~ビルド時Bakeと `TsukimiBuildGuard` の衝突~~ — 確認済み（§9.1）。
6. PlayerObjectクローンからの遅延 `Find` とキャッシュ（ClientSim・複数クライアント）。
7. 音声移行後、リモート再生（打球・落下・捕球・タッチ・審判・歓声）の挙動が変わらないこと（ClientSim・実機）。
8. ConfigRootをルート直下に追加したときの、ルートプログラム再コンパイル時間（既知: 約10分）と影響範囲。
9. `batting-feedback.md` の表（Ball Bounce/Wind maxDistance 250 / 200 m）と実データ（20 / 10 m）の食い違いがどちらの意図か（Phase 1では Local 扱いなので変更しない）。

---

## 7. Migration Risks

| # | リスク | 対策 |
|---|---|---|
| R1 | null = フォールバックの意味が失われる（Umpire StrikeThree→Strike・Walk→Ball の clip と音量、Glove fastPitch→normal、Wind の1ショット判定 `windAudio.clip != windClip`） | 既存の `ClipFor` / `VolumeFor` / `CatchClipChoice` をそのまま使い、値の出所だけを差し替える。AudioSource.clipへClipを事前設定しない（Windが鳴らなくなる） |
| R2 | C2: `ball.bounce.clip` を1つの値にすると、Ballpark のブルペン球など今まで無音だったBallが鳴る、または逆にノック球が無音になる | D2で決める |
| R3 | C1/C3/C5: 追跡対象のPrefab・Sceneが未追跡ローカル資産を参照している。共通設定Assetの置き場所次第で、同じ問題がAssetへ移るだけになる | D1で決める |
| R4 | 変数表全体のOverride: 既存フィールドを削除するまでは、Template・Sceneに古い値が残り、Inspectorに表示される（実行時は読まれないので混乱だけ）。削除後は孤立した保存値になり、Inspector描画時に削除されてDirtyになる | 利用側の読み替えとフィールド削除を同じ変更で行い、対象Scene・Prefabを一括で保存して差分を1回で出す |
| R5 | `tag.contact` はAudioSource.clipにある。共通化には `Show()` で `sound.clip = clip` を足す必要がある（現在は代入なし） | 振る舞い（音量・位置・重複排除）は変えない |
| R6 | UmpireCall は `PlayOneShot` で AudioSource.volume と乗算、再生長は `audioSource.pitch` で換算。AudioSourceをLocalに残すとこの乗算も残る | AudioSource設定はD（Local）のまま変更しない |
| R7 | AnimationCurveを共有参照にすると、ある利用者の書き換えが全員に波及する（Phase 2） | 初回に複製するか、読み取り専用の約束にする |
| R8 | T# `test` で `Find` / 型付き `GetComponent` が notRunnable | 読み込みラッパーを分離。既存テストの対象メソッドは値を引数で受ける形を維持 |
| R9 | ConfigRootの `.cs` をRuntime直下に追加すると、ルートプログラムの再コンパイル（約10分）と `sourceFingerprint` 差分が出る。Plain static helperの `static readonly` 配列は全ルートプログラムへ複製される | 編集をまとめてから1回コンパイル。設定キーの表に静的配列を使わない |
| R10 | Bake・ClientSimのPlayで追跡対象Sceneに差分が出る（Play時のNetwork ID等の書き戻しは既知） | `.unity` の差分を確認してからステージする |
| R11 | `GameObject.Find` の名前衝突・非アクティブ | 固定名のルートオブジェクトを1つだけ。ビルド時検証でSceneに1つだけあることを確認 |
| R12 | リモート再生は受信側クライアントの設定を使う（バッターのBatを経由するが、Clip・音量は受信側Sceneの値） | 全クライアントは同じビルドなので結果は同じ。現状も受信側のTemplateコピーの値を使っている |
| R13 | Sandbox系の古いOverride（`bat`/`contactAudio` null）は共通化しても直らない（AudioSource参照はLocal） | Sandboxはローカル資産。必要なら別途Override解除（今回の範囲外） |

---

## 8. Decisions Required

### D1. 開発用ローカル音源の置き場所と、共通設定Assetの範囲

- **問題**: 追跡対象の `VVBCPlayerObjectTemplate.prefab`（Bat contact/drop）と `Samples/Scenes/Match.unity`（審判コール7種）が、Git管理外の `Assets/Development/Sounds/*` を参照している。設計文書は「パッケージは音源を同梱しない、ワールド側で割り当てる」としている。共通設定Assetをどこに置き、どのClipを入れるかで、この状態が解消するか、Assetへ移るだけかが決まる。
- **現状**: package同梱の音源は `TagContact.wav`（core）と `wind_noise.ogg`（assets）だけ。Bat・捕球・バウンド・審判の音源はすべてローカル。
- **選択肢**:
  - (a) パッケージには同梱音源だけを入れた既定の設定Asset（他のClipはnull）を置く。開発プロジェクトは `Assets/Development/` に自前の設定Assetを持ち、ローカル音源を割り当てる。移行時に、追跡対象のPrefab・Sceneからローカル音源への参照をなくす。
  - (b) Bat・捕球・バウンド・審判の音源を `org.vvbc.assets` に同梱し、パッケージ既定の設定Assetに割り当てる（ライセンス確認が必要）。
  - (c) 現状どおり、追跡対象からローカル音源を参照し続ける。
- **推奨**: (a)
- **理由**: 文書化済みの方針（パッケージは音源を同梱しない）と一致し、利用者のプロジェクトでMissing参照が起きない。開発環境の聞こえ方は変わらない。
- **判断しない場合**: 共通設定Assetが同じGUIDを参照し続け、cloneや利用者の環境ではMissingになる。

### D2. ボールのバウンド音を全Ballで共通にするか

- **問題**: `ball_bounce.wav` は自動ノック用Ball（Ballpark・TestStadium）とSandboxのBallだけに設定され、ブルペン・投球用のBallは無音。共通設定は1つの値なので、どちらかに揃う。
- **現状**: 設定4箇所 / null 30箇所（同じBallpark内でもノック球だけ鳴る）。
- **選択肢**: (a) 全Ballで `ball_bounce.wav` を鳴らす。(b) 全Ballで無音（現在のパッケージ既定）。(c) 用途別に2項目（`ball.bounce.knock` / `ball.bounce.default`）を持つ。
- **推奨**: (a)（開発プロジェクトの設定Assetで）。
- **理由**: 同じ `BallBehaviour`・同じ物理で、ノック球だけ鳴る理由がコードにも文書にもない。後から設定された結果の偏りと思われる。(c) は共通設定の目的（値の分散をなくす）に反する。
- **判断しない場合**: 移行時にどちらかへ揃えるとBallpark・TestStadiumの聞こえ方が変わる。移行を保留するなら `ball.bounce.clip` だけPhase 1から外す。

### D3. 捕球音の正本（Clipと速球判定速度）

- **問題**: 捕球音2種と `fastPitchThresholdKmh` が、Dev Template系（Ballpark・TestStadium）とpackage Template・core Samplesで違う。
- **現状**: Dev: `catch.mp3` / `catcher_catch.mp3` / 100 km/h。package: null / null / 130 km/h（ソース初期値、`GloveBehaviour.CatchEffects.cs:18`）。
- **選択肢**: (a) 開発プロジェクトの設定AssetはDev値（100 km/h）、パッケージ既定は130 km/hとnull Clip。(b) 両方とも130 km/h。(c) 両方とも100 km/h（ソース初期値・Tooltipも100に変える）。
- **推奨**: (a)
- **理由**: 利用者が普段使うBallparkの聞こえ方を変えずに、パッケージの文書化済み既定値も保てる。D1(a)と同じ考え方。
- **判断しない場合**: 1つの値に揃えた時点で、100–130 km/h の捕球音がどちらかの環境で変わる。

上記以外（Bake方式、アクセス方式、AudioSourceをLocalに残すこと、C項目を後回しにすること、Phase 2の項目）は §5・§6・§9 の推奨案で進め、確認は求めない。

### 決定事項（2026-12-03）

- **D1**: 音源は `Packages/org.vvbc.assets` に置く。対応する音源がない項目は、レトロゲーム風の電子音を仮に生成して置き、パッケージ既定として設定する。Ballpark・TestStadium は `Assets/Development/Sounds` の音源で参照を上書きし、上書き済みのものを Prefab Variant として管理する（例: 既存の `Assets/Development/Prefabs/VVBCPlayerObjectTemplate Development.prefab` は `VVBCPlayerObjectTemplate.prefab` の Variant）。
- **D2**: バウンド音は全ボールで鳴らす。
- **D3**: 捕球音は仮の音を生成して `org.vvbc.assets` に置く。Scene用には `Assets/Development/Sounds/Fielding/Sports Baseball Glove Catch Ball 03.wav` {e3138d3e9cbb6564e839d11877bfe2e0} を使う。速球捕球音も仮の音を別に生成してパッケージ既定とし、判定速度は 130 km/h のまま。開発Sceneでは `catcher_catch.mp3` と 100 km/h で上書きする。
- **D4（上書き方式）**: 開発Sceneの上書きは、Prefab Variantではなく**開発用の設定Asset**で行う。`Assets/Development` に開発用の設定Assetを置き、Ballpark・TestStadium の ConfigRoot はそれを Bake 元にする。これに伴い、確定方針の「同一Project内のSceneは同じ共通設定Assetを使う」を「SceneごとにBake元の設定Assetを1つ指定できる（既定はパッケージの設定Asset）」に改める。Prefab個別Overrideを認めない方針は維持する。共通設定へ移行するまでの間は、既存のPrefab Variant（`VVBCPlayerObjectTemplate Development.prefab` など）での上書きを続けてよい。

#### 決定を反映した Phase 1 のClip割り当て

| Setting ID | パッケージ既定（`org.vvbc.assets`） | 開発用設定Asset（Ballpark・TestStadium） |
|---|---|---|
| `bat.contact` | 生成した仮音 | `Assets/Development/Sounds/Batting/bat_hit_normal.ogg` {ede5c18c2895fb04a89f9d59335894b4}（2026-12-03、移行前の暫定として Dev Variant `VVBCPlayerObjectTemplate Development.prefab` の Body に設定済み） |
| `bat.drop` | 生成した仮音 | `bat_drop.mp3` |
| `ball.bounce` | 生成した仮音（全ボールで鳴らす） | `ball_bounce.wav` |
| `ball.wind` | `wind_noise.ogg`（既存） | 同じ |
| `glove.catch` | 生成した仮音 | `Fielding/Sports Baseball Glove Catch Ball 03.wav` |
| `glove.fastPitchCatch` | 生成した仮音 | `catcher_catch.mp3` |
| `glove.fastPitchThresholdKmh` | 130 | 100 |
| `tag.contact` | `org.vvbc.assets` `Runtime/Sounds/TagContact.wav`（2026-12-03 core から移動、GUID 7d602bb06f6580f4e9cf353bf23aee2e は不変） | 同じ（`Fielding/tag.wav` は未使用） |
| `umpire.*` ×9 | 生成した仮音（Play/Ball/Strike/Foul/Fair/Out/Safe/Time/HitByPitch） | 用意済みの7種（Play/Ball/Strike/Foul/Out/Safe/Time）。Fair・HitByPitch は仮音 |
| `umpire.strikeThree / walk` | null（Strike・Ballの音と音量へフォールバック。2026-12-03 決定） | 同じ |
| `crowd.*` ×3 | 生成した仮音 | 同じ |

---

## 9. Phase 1 Implementation Readiness

**判定: 開始可能**（2026-12-03、D1–D4 決定・V1–V2 確認済み）。

### 実装開始前に解消すること

| # | 内容 |
|---|---|
| D1–D4 | §8 の判断（Clipの置き場所、バウンド音、捕球音、開発Sceneの上書き方式）— 2026-12-03 決定済み |
| V1 | アクセス方式 — 2026-12-03 確認済み（§9.1） |
| V2 | Bakeを差し込む位置 — 2026-12-03 確認済み（§9.1） |

### 9.1 着手前検証の結果（2026-12-03）

**V1: アクセス方式**

- サブフォルダからルートの型は見えない。`Ball/AutomaticKnockButtonBehaviour.cs` を、ルートの `FeedbackImpactAudioBehaviour` 型のフィールドを足した版に差し替えて `inspect`（`path` で実ファイル構成のまま）すると、`CS0246 FeedbackImpactAudioBehaviour` で失敗した。保存済みのファイルは変更していない。ルートのプログラム同士は、既存コード（`BatContactBehaviour` などがルートの型を参照）のとおり型付きで参照できる。
- `GetProgramVariable` 経路はコンパイルできる。次の形を `inspect` に通し、`compiles: true`、`runtimeRisk` と `nullDerefRisks` はどちらも空だった。
  - `GameObject.Find("/VVBCConfigRoot")` → `(UdonBehaviour)GetComponent(typeof(UdonBehaviour))` → `GetProgramVariable(...)`
  - `(AudioClip)`、`(float)`、`(AnimationCurve)` へのキャスト
  - 取得結果を自分の private フィールドへコピーし、`AnimationCurve.Evaluate` する
- `(float)` の取り出しには `TUKI0203`（info: 値型の取り出し）が出る。シンボルが無いと `GetProgramVariable` は null を返し、値型のキャストはUdonでイベントを止める。そのため、Bake・ビルド検証でシンボルの存在を保証する。値型は利用側で `object` を null 判定してからキャストする。
- 既存の前例: `Ball/BallBehaviour.Fielding.cs:74` が、固定名の `GameObject.Find` と回数上限つきの再検索で ThrowAim を取得している。

**V2: Bakeを差し込む位置**

- **保存時**（Editorで実験し、後片付け済み）
  - 手順: 一時Scene `Assets/__VVBCBakeProbe.unity` に `FeedbackImpactAudioBehaviour` のUdonBehaviourを置き、`sceneSaving` ハンドラから `publicVariables` の `minimumSpeed` を 123.5 にした。Undo と SetDirty は使っていない。
  - 結果: 再オープン後の値は 123.5 で、保存直後のSceneはDirtyでなかった。
  - 後片付け: 一時Sceneは削除した。Ballpark は開いたまま、Dirtyにはなっていない。
- **Play開始時**
  - `TsukimiAutoCompile.OnPlayModeChanged` は `EnteredEditMode` でだけ動く。
  - `TsukimiGeneratedValueCheck` は `ExitingEditMode` で報告を集めるだけで、値を書かない。
  - `MochiGenerate` は `ExitingEditMode` で生成の確認をするが、VVBCのBehaviourの値は扱わない。
  - したがって ExitingEditMode でのBakeと順序の衝突はない。ただし、Play移行時のスクリプト再読み込みで未コンパイルの `.cs` があると、`OnScriptsReloaded` がプログラムを組み直す。シンボルの存在チェックはBakeの直前に、その時点のプログラムで行う。
- **ビルド時**
  - `VRCSdkControlPanelWorldBuilder.Build`（`:2656`）は、まず `VRCBuildPipelineCallbacks.OnVRCSDKBuildRequested` を呼ぶ。`TsukimiBuildGuard`（order 10）はここで走る。
  - その後 `:2692` で `VRC_SdkBuilder.PreBuildBehaviourPackaging()` を呼び、その中で `EditorSceneManager.SaveOpenScenes` が走る（DLLのILで確認）。
  - したがって、保存時Bake（`sceneSaving`）はビルドでも書き出しの直前に自動で走り、結果は保存される。
  - `TsukimiBuildGuard` が未保存のSceneでビルドを止めるのは、未使用なら警告で済むプログラム（空のアセット、更新後に組めなくなったパッケージ内のプログラム）が失敗している場合だけ（`TsukimiBuildGuard.cs:124`）。ビルド要求コールバックでSceneをDirtyにしなければ、この判定には関わらない。
  - 方針: ビルド要求コールバック（order 10より後でよい）は**検証のみ**とし、ConfigRootが無い・複数ある・シンボルが無い・正本Assetが無い場合に `false` を返してビルドを止める。値の書き込みは `sceneSaving` に任せる。

### 実装中に検証できること

- V3: PlayerObjectクローン（非アクティブなBat Bodyを含む）からの遅延取得とキャッシュ（ClientSim）
- 各音声のローカル・リモート経路の回帰（打球・落下・ノック・捕球・タッチ・審判・歓声）。ClientSim 2クライアント以上
- 移行で削除するフィールドの孤立保存値の掃除と、追跡対象Scene/Prefabの差分確認
- `UdonFields` のUndoなし書き込み版と、シンボル存在チェックの追加

### 推奨設計案（確認不要の事項）

1. `VVBCConfigRootBehaviour` は `Runtime/` 直下に置き、Sceneのルートに固定名・アクティブ・Prefabインスタンスではない単独GameObjectとして1つだけ配置する。フィールドには実行時に計算される初期化子を書かない。
2. 利用側は初回使用時に `GameObject.Find` → ルートのプログラムは型付き、サブフォルダは `GetProgramVariable` で値を読み、**自分のprivateフィールドへコピー**する。以後は既存の再生コードをそのまま使う（フォールバック、1ショット判定、ネットワーク経路は変更しない）。読み込みに失敗したら現在のフィールド値で動く（移行途中の安全策）か、何もしないかは、フィールド削除の時期に合わせて実装時に決める。
3. AudioSource参照・3D音響・ハプティクス・タイミング閾値はPhase 1ではLocal（D/C）のまま。
4. Bake: Undoを記録せず、値が同じなら書かない（`ValuesEqual`）。保存時・Play開始時は開いているSceneだけ。ビルド時は対象Sceneの検証を必ず行う。AnimationCurveは変換せず、そのまま `publicVariables` に入れる。
5. 移行で使われなくなるもの（`BallImpactAudio.prefab`、各Behaviourの古いClip・音量フィールド）は、Phase 1の利用側切り替えと同じ変更で削除する。§3.2の4・5（Phase 1と無関係の古い保存値や型不一致）は別作業とする。

### 9.2 生成した仮音（2026-12-03）

`Packages/org.vvbc.assets/Runtime/Sounds/` に、NES風の電子音（矩形波・三角波・LFSRノイズ。音量は1/60秒ごとに16段階）で作った仮音を置いた。モノラル、44.1 kHz、16 bit、ピーク -2 dB の WAV で、Import設定は既定のまま。既存の作品の音を写したものではない。パッケージ既定値として `VVBC Default Config.asset` に割り当てた（§9.3）。

| 項目 | ファイル | 長さ |
|---|---|---|
| `bat.contact` | `BatContact.wav` | 0.45 s |
| `bat.drop` | `BatDrop.wav` | 0.55 s |
| `ball.bounce` | `BallBounce.wav` | 0.14 s |
| `glove.catch` | `GloveCatch.wav` | 0.18 s |
| `glove.fastPitchCatch` | `GloveFastPitchCatch.wav` | 0.32 s |
| `umpire.play / ball / strike / foul / fair / out / safe / time / hitByPitch` | `UmpirePlay.wav` … `UmpireHitByPitch.wav` | 0.46–0.75 s |
| `crowd.cheer / groan / applause` | `CrowdCheer.wav`、`CrowdGroan.wav`、`CrowdApplause.wav` | 1.6–2.2 s |

`umpire.strikeThree` と `umpire.walk` は null のまま（Strike・Ballへフォールバック）。`ball.wind` は既存の `wind_noise.ogg`、`tag.contact` の `TagContact.wav`（core から assets へ移動。GUID は維持）も、同じ方式の 0.16 s の電子音（E6→A6 の25%デューティ矩形波とノイズのクリック）に作り直した。

### 9.3 Phase 1 実装（2026-12-03）

設計どおり実装した。構成・Bake・検証・読み取り方・設定一覧は [config-system.md](config-system.md) にまとめた。

- `VVBCConfigAsset`（Editor専用 ScriptableObject）、パッケージ既定 `Packages/org.vvbc.core/Editor/Config/VVBC Default Config.asset`、開発用 `Assets/Development/Config/VVBC Development Config.asset`（Ballpark・TestStadium、ローカル）。
- `VVBCConfigRootBehaviour`（同期なし、61フィールド、初期化子なし）。Bake は Scene保存・Play開始時、VRChat ビルド時は保存経由。ビルドコールバックは検証のみ。
- 読み手 7 Behaviour の公開設定フィールドを private の既定値に置き換え、最初の再生直前に1回だけ `GameObject.Find` で読み込む（AudioSource がないときは探さない）。
- Prefab 9個と Scene 8個から旧フィールドの保存値を削除し、core サンプル6 Scene と Ballpark・TestStadium に Config Root を追加して Bake した。assets の `Bullpen.unity` は VVBC Behaviour を含まないため Root 不要。
- 未実施: V3（PlayerObject 複製からの遅延 Find を複数クライアント／実機で確認）と、マイルストーン時の検証（validator、クリーン consumer、Python ツールテスト）。
