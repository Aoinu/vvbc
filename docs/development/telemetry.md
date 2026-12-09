# テレメトリ（設計ドラフト、未承認・未実装）

試合展開・投球・スイング・守備・走塁などを VRChat の標準ログ（`output_log_*.txt`）に 1 行 1 レコードの
JSON で出力し、プレイ後に機械的に分析できるようにする。スキーマは今後の開発で変わる前提なので、
各行は自己記述的（コンポーネント・メトリクス種別・スキーマ版を持つ）にし、読み手は未知のキーを無視する。

第 1 段階は **スイング（打撃）テレメトリ** のみ。目的は次の 3 つ。

1. 打撃判定の入力と結果を、実プレイヤーのスイング（バット軌道）を再現できる粒度で記録する。
   見逃しも記録し、後から配球も分かるようにする。
2. 同じ記録をリモートプレイヤーへ同期し、各クライアントでもログ出力する。将来のバットファントム表示・
   スイングリプレイのデータ源にする（表示自体は本設計の範囲外）。
3. 記録したスイングを Unity 内のシミュレーションテストで再生し、打撃システムを修正したときに
   同条件で結果がどう変わるかを検証する（回帰検出・バランス比較）。

決定事項（2026-12-08）: パーク = 打撃に関する perk／窓は発射からコンタクトゾーン通過または打撃後数フレーム
まで／見逃しも記録／球種・コースは含めず同期済みの発射点・速度・回転だけ／ローカルとリモートで同じ精度／
同期はコントローラー座標中心で小さく、バット軌道が再現できればよい／表示名を記録／試合情報の結合は後回し／
ログ出力は統合メニューの設定で切り替え／第 1 段階は記録・同期・ログ・L1 リプレイ・抽出スクリプトまで。

## 1. 共通ログ形式

```text
[VVBC-TLM] {"fmt":1,"comp":"batting","metric":"swing","sv":1,"id":"…","rt":…,"st":…,"src":"local",…}
```

| キー | 内容 |
|---|---|
| 接頭辞 `[VVBC-TLM]` | 抽出用（`[VVBC-PROF]` と同じ流儀）。VRChat がタイムスタンプとログレベルを前に付ける |
| `fmt` | 封筒（共通キー）の版。共通キーを変えるときだけ上げる |
| `comp` | コンポーネント: `batting`（今回）、将来 `pitching` / `match` / `fielding` / `running` |
| `metric` | メトリクス種別: `swing`（今回）。将来 `pitch`、`play`、`throw` など |
| `sv` | `comp`+`metric` ごとのスキーマ版（整数）。本体のキーの意味・単位を変えたら上げる。追加だけなら上げなくてよい |
| `id` | レコード ID（下記）。複数クライアントのログを突き合わせる重複排除キー |
| `rt` | `Time.realtimeSinceStartupAsDouble`（`[VVBC-PROF]` 行と突き合わせ用） |
| `st` | 記録対象の基準サーバー時刻（スイングならリリース時刻） |
| `src` | `local`（本人のクライアントが計測）/ `remote`（同期で受信した記録） |
| `obs`、`obsName` | 出力したクライアントのローカル playerId と表示名 |
| `build` | ビルドラベル（Git コミット等、シーンの Telemetry 設定で入力） |
| `park` | 球場・シーン識別子（シーンの Telemetry 設定で入力。現状ランタイムに識別子は無い） |

規則:

- 数値は小数点 `.` 固定（ロケール非依存、`VvbcFixed` と同じ方式）。非有限値は `null`。
- 文字列（表示名など）は JSON エスケープする（`"`、`\`、制御文字）。
- 単位は m、s、m/s、rad/s。度は名前に `Deg` を付けたものだけ。km/h・rpm は派生値なので出さない。
- 座標はワールド座標で出し、同じレコードにホームプレート基準フレーム（原点・回転）を入れる。
- 時系列は列指向の数値配列（`"t":[…],"lp":[x0,y0,z0,x1,…]`）で書き、キー名の繰り返しを避ける。
- 1 レコード 1 行（スイング 1 回で数 KB）。分割が必要になったら `fmt` を上げて `part`/`parts` を導入する。

T# はモジュールフォルダをまたいでヘルパー型を共有できないため、JSON 整形は出力する Behaviour ごとに
小さなローカル関数として持つ（`VvbcFixed` と同じ扱い）。

## 2. スイングレコード（`batting.swing` sv=1）

### 2.1 記録単位と窓

- **単位:** 1 投球 × 1 打者。HomePlate の正規占有者（`IsLocalOccupant`）であるローカルプレイヤーの
  クライアントで、その間に来たすべての投球（見逃し・空振り・接触）を 1 レコードずつ記録する。
  Bat を持っていない投球も記録する（コントローラー列はそのまま、`grip` は Idle）。
- **開始:** その投球のローカル発射（`OnBallPitchStarted`、BatContact が Contact を有効にする時点）。
- **終了:** 次の早いほう。上限 `maxWindowSeconds`（1.5 s）で打ち切り。
  - 確定接触から `postContactFrames`（5 フレーム）後。
  - Ball がコンタクトゾーンを出た（または止まった・Stage された）フレームから `postZoneFrames`（5 フレーム）後。
- **中断:** 占有の喪失は `outcome:"aborted"` で閉じる（それまでの列は残す）。
- **サンプル:** フレームごと（`PostLateUpdate`、Bat Motion の保持ポーズ解決の後）。Ball は固定ステップ
  （`Time.fixedTime`）の新しいサンプルを毎フレーム取り込む（接触時に Ball の履歴が消える前に写し終える）。
  上限 220 フレーム（1.5 s × 144 fps）、Ball 80 ステップ。

### 2.2 バット軌道をコントローラー座標から再現する方式

接触判定が使う Bat Body の姿勢は、トラッキングデータではなく VRCPickup プロキシ（GripA/B）の姿勢から
`BatPoseSolver`（純粋関数）で解いている。そこで同期・記録するのは次の 2 つだけにする。

1. **毎フレーム:** 左右の手の `GetTrackingData`（位置・回転 = コントローラー座標。Power Cap の入力そのもの）。
2. **把持イベント列（変化したときだけ）:** 把持状態（Idle / LowerHeld / TwoHandHeld / Locked）、
   Lower・Upper の手、各プロキシの **手（トラッキング）基準の相対姿勢**、Lock オフセット、Bat 形状の
   Body スケール。

再現: `proxy = hand × 相対姿勢` → `BatPoseSolver`（One / TwoHand / Lock、0.04 m フォールバック含む）→ Body。

- 保持中のプロキシは手に固定されている前提だが、VRChat の実装（IK、デスクトップ）でずれ得る。
  そこで記録側が **毎フレーム、記録済みの相対姿勢で再構成した Body と実際の Body を比較** し、
  `rebaseDistance`（0.5 mm）または `rebaseAngle`（0.05°）を超えたら、そのフレームで相対姿勢を
  取り直したイベントを追加する（`gripPoseResync` と同じ考え方を細かくしたもの）。
- イベント数の上限は 32。超えたら以降は再構成誤差を許容し、`rebaseOverflow` を立てる。
- 最大再構成誤差（`recErrMm`、`recErrDeg`）をレコードに入れる。実機でイベントが頻発するなら
  （= 手とプロキシが一致しない）、この方式を見直す（実機確認項目）。
- 頭・Pickup 姿勢そのもの・Bat Body の姿勢は記録しない（再構成できるため）。

### 2.3 内容

**識別・文脈**

| キー | 内容 |
|---|---|
| `id` | `"<batterId>:<swingSeq>:<releaseSt>"`。`swingSeq` は打者クライアント内の連番 |
| `batter`、`batterName` | 打者 playerId と表示名 |
| `side` | 打席 `L`/`R`（`StrikeZone` の `_insideLeft/_insideRight` を読む getter を追加） |
| `lineage` | `{pitcher, number}`（Ball の PitchLineage。マシン・手投げ共通） |
| `pitchKind` | Pitch / HandPitch |
| `clock` | `{batT0, ballT0, stAtT0}`: フレーム列の `Time.time` 原点、Ball 列の `Time.fixedTime` 原点、その時点のサーバー時刻（両時計を再生で再構成するため） |
| `plate` | プレート原点・回転、リリース時のストライクゾーン（幅・奥行・下端・上端・中心オフセット）、Contact Zone の変換と `zoneHalfSize` |

**投球（同期済みの値だけ）**

| キー | 内容 |
|---|---|
| `release` | 発射点 `p`、速度 `v`、回転 `w`（rad/s、ワールド）、Wake（mode・方向・コーン角・位相・係数）、リリースのサーバー時刻 |
| `aero` | `drag`、`magnus`、`battedSpinHalfLife`、`gravity`、`fixedDt`（シーンごとに違う Ball の Inspector 値） |
| `ball` | 打者クライアントで実際に飛んだ固定ステップ列: `t`（fixedTime − ballT0）、`p`、`v`。ボール半径 |

球種・狙ったコースは含めない。配球（プレート通過点・球速・回転数・変化量）は `release` と `ball` から
分析側で計算する。`ball` はクライアントごとに追いつき位相が違うので、判定の再現には打者側の列が必要。

**フレーム列**

| キー | 内容 |
|---|---|
| `t` | `Time.time − batT0` |
| `lp`、`lq`、`rp`、`rq` | 左右手のトラッキング位置・回転 |
| `valid` | 手のトラッキングが有効か（ビット） |
| `rv` | Bat 接触履歴の revision が変わったフレーム（判定の履歴リセット） |

**把持イベント列:** `{i(フレーム番号), state, lowerHand, upperHand, lowerRel(p,q), upperRel(p,q), lock(p,q), reason}`。

**判定設定（リリース時のスナップショット）**

- Bat 形状: `batLength`、`radiusCurve` キー（時刻・値・接線）、`sweetSpot`、`contactStart/End`、
  `contactMargin`、`minimumQuality`、Body スケール、Grip アンカー（LowerGrip / UpperGrip のローカル位置）。
- 打撃: `powerCurve` キー、`timingYawDeg`、Cap 設定 14 個（ID 0–13）、Bunt 6 値、Homing 2 値。
- パーク（打撃）: 選択中の打撃カテゴリーのパーク ID 列と、Bat Motion に実際に適用された値
  （`battedSpeedBonusTopKmh`、`battedSpeedCapKmh`、`speedQualityGamma`、`contactWidthOffset`、
  `timingEarly/LateYawDegrees`、`contactExtensionMinimumScale`、Bunt・Homing）。
- Bat Contact: `maxExtrapolation`、`sprayScale`、`launchScale`、`maxSpinRpm`、`spinCurve` キー。

**結果**

| キー | 内容 |
|---|---|
| `outcome` | `contact` / `noContact` / `aborted` |
| `contact` | 接触時刻（フレーム列の時計）、物理平面 X/Y、補正後 X/Y、正規化 X/Y、Quality、raw / cap / final Power、Cap 理由、Bunt（パターン・Entry・上手位置・Pull）、Homing 率、幅、前方速度。BatContact の `snapshot*` |
| `hit` | 打球の初速ベクトル・回転・接触位置・接触サーバー時刻・strength（Hit Snapshot と同じ値） |

打球の行方（フェア・ファウル・飛距離・安打/アウト）や試合の Play ID・カウントは、後の `match` /
`fielding` レコードで `lineage` とサーバー時刻をキーに結合する（後回し）。

## 3. 構成

```text
VVBCPlayerObjectTemplate
└── SwingTelemetry (SwingTelemetryBehaviour, Manual Sync)   ← 新規
Scene
├── Telemetry (TelemetrySettingsBehaviour: buildLabel, park)  ← 新規
└── VVBC Main Menu … Config / Telemetry ページ                ← 新規（ログ出力の ON/OFF）
```

| 要素 | 責務 |
|---|---|
| `SwingTelemetryBehaviour`（`Runtime/Gameplay/`。Bat・Ball・BatContact が見える場所） | 本人: 窓の開始・終了、フレーム収集、把持イベントと再構成検査、記録の符号化と送信、ローカルログ。他人: 受信・復号・リモートログ、リプレイ用 API |
| BatContact | 投球開始・確定接触・ゾーン通過で記録係へ通知（既存のリスナー登録と同じ形の小さな呼び出し）。判定処理は変えない |
| Bat Motion | 既存の接触ポーズリスナーにレコーダーを登録し、同じフレームで呼ぶ。把持状態・プロキシ・Lock オフセットの読み取り getter を追加。判定・履歴は変えない |
| StrikeZone | 打席の左右を返す getter を追加 |
| Config / Telemetry ページ | 「テレメトリをログに出力」スイッチ。Config / Ball と同じく PlayerData に保存し、ページ自体が設定の置き場所（`Logic/VVBCTelemetry`） |

- **ログ出力の切り替え:** メニューの設定はこのクライアントのログ出力（ローカル・リモート両方）だけを
  切り替える。**計測と同期は常に行う**（他のクライアントがログを出したり、将来ファントムを出したり
  できるように）。
- **常時処理を増やさない:** レコーダーのフレーム処理は窓の間だけ動く（既存 Contact と同じく投球中だけ）。
  符号化と JSON 整形は窓が閉じた後に行い、JSON は数フレームに分けて組み立てて最後に 1 回 `Debug.Log`
  する。ログ OFF のクライアントは整形しない。
- **判定に影響しない:** テレメトリは読むだけ。失敗しても判定・同期・演出は変わらない。

## 4. 同期とローカル記録の精度

ローカルとリモートで精度をそろえるため、**本人も同期用に量子化した記録を自分で復号し、その値から
ログを書く**。同じ `id` のローカル行とリモート行は `src`・`obs` 以外同一になる。

### 4.1 符号化（`int[]` に 16 bit 値を 2 個ずつ詰める）

位置はプレート基準フレーム（原点をプレート中心の 1 m 上に置く）で表す。

| 項目 | 精度 | サイズ |
|---|---|---:|
| フレーム間隔 | 0.05 ms 単位 | 2 B/フレーム |
| 左右手 位置 | 0.2 mm（±6.5 m。範囲外はそのフレームを無効扱い） | 12 B/フレーム |
| 左右手 回転 | smallest-three（3 × 16 bit、約 0.005°）＋インデックス 2 bit × 2 | 12 B/フレーム |
| `valid`・`rv` | ビット | 1 B/フレーム |
| Ball 列 位置・速度 | 0.2 mm、1 cm/s | 12 B/ステップ |
| 把持イベント | 1 件約 30 B | 通常 1〜3 件 |
| ヘッダー（識別・発射・結果） | | 約 0.25 KB |
| 判定設定 | 変わったときだけ `setupRevision` 付きで送る | 約 0.6 KB（たまに） |

- 典型（窓 0.7 s、90 fps、Ball 35 ステップ）で約 **3 KB**、上限（1.5 s、144 fps）で約 7 KB。
- 判定設定は各クライアントが最新版を保持し、各スイングはその `setupRevision` を参照する（ログ行には
  展開して書くので、1 行で完結する）。
- 0.2 mm・0.005° は接触判定の幅（Bat 半径 8〜33 mm、ボール半径 18 mm）に対して十分小さい。
  量子化した記録とリプレイで本人の結果が変わらないことは L1 リプレイで確認する（記録時の実結果も
  `contact` に入るので差が分かる）。
- **送信の優先度:** Ball・Match の同期を遅らせない。窓が閉じた後、`Networking.IsClogged` の間は送信を
  遅らせる。最新 1 件だけ保持し、未送信のうちに次の記録が閉じたら古いほうは同期せずローカルログだけに
  残す（診断カウンターで数える）。
- **途中参加:** 参加前の記録はログに出さない（受信した記録のリリース時刻が参加時刻より古い場合）。
- **重複:** 同じ `id` は各クライアントで 1 回だけログに出す。

## 5. リプレイ（シミュレーションテスト）

テスト側は org.vvbc.core に入れず、`Assets/VirtualVenueBaseballComponents/Simulation/` に置く
（Git の許可リストに追加）。

1. **抽出:** `Tools/VVBC.Toolchain/Telemetry/extract.py` が `output_log_*.txt` から `[VVBC-TLM]` 行を
   取り出し、`id` で重複排除して `comp`/`metric` ごとの `.jsonl` にする。分析もこのファイルから行う。
2. **コーパス:** 回帰に使うスイングを `Simulation/Telemetry/*.jsonl` に保存する。
3. **L1 判定リプレイ（第 1 段階）:** `Simulation/Editor/Replay/`。Edit Mode のプレビューシーンで
   BatMotion・BatContact・Ball を作り（既存 `ContactIntegration` フィクスチャと同じ方式）、記録した設定を
   適用する。各フレームでコントローラー座標と把持イベントから Body を再構成して Bat 履歴に、Ball 列を
   Ball 履歴に、**記録どおりのフレーム順・時刻で 1 フレームずつ** 投入して `OnBatContactPose` を呼ぶ
   （スキャン順で結果が変わるため一括投入しない）。結果（接触の有無・時刻・平面座標・Quality・Power・
   Cap・打球初速・回転）を記録と比較し、差分と集計を `Library/VVBC/Telemetry/replay-*.json` に出す。
   - モード A「記録設定」: 記録時の設定で再生 → 判定コードの変更による差（回帰）。
   - モード B「現在設定」: 現在のプレハブ値と記録のパーク ID から求めた値で再生 → バランス変更の効果
     （接触率、打球速度・角度の分布など）。
   - 打撃系の変更だけを見るため Ball は記録列を使う。飛行モデルを変えたときは `release` と `aero` から
     `BallFlightModel` で再計算するオプションを付ける。
   - 私有の履歴配列への投入は既存フィクスチャと同じリフレクションで行い、ランタイムにテスト専用 API は
     追加しない。
4. **L2 入力リプレイ（後段階）:** ClientSim（Ballpark）で、コントローラー座標を ScenarioPose と Pickup に流し、
   記録した release で投球し、`Time.captureDeltaTime` を記録フレーム間隔に合わせて再生する
   （clientsim-simulation.md の Phase 3 と同じ方向）。

## 6. 将来の拡張（今回は実装しない）

- `pitching.pitch`（球種・狙い）、`match.play` / `match.pa`（試合展開・Play ID・カウント）、`fielding.*`、
  `running.*`。同じ封筒・接頭辞・`lineage`/サーバー時刻で結合する。
- リモートバットファントム、スイングモーションリプレイ（`SwingTelemetryBehaviour` の受信データと
  再構成関数を使う）。

## 7. 検証（実装時）

- T# テスト: 窓の開始・終了（接触後・ゾーン通過後のフレーム数、上限）・中断、把持イベントと再構成
  （One / TwoHand / Lock / 持ち替え / 昇格）、符号化の往復誤差・範囲外、重複・途中参加、JSON の数値書式と
  エスケープ、ログ OFF で整形しないこと。
- L1 リプレイ: 量子化した記録から再生して記録時の結果と一致すること。
- Performance Budget（BatContact・BatMotion・新 Behaviour）。窓の外で処理が走らないこと。
- ClientSim 2 クライアント: リモートログが出る、Ball 同期が遅れない。
- 実機: 実際のバイト数と `IsClogged`、ログ行の長さ、**手とプロキシの相対姿勢が保持中に一定か**
  （再構成イベントの件数と `recErr`）、VR とデスクトップ。
