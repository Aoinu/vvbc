# Perk build（ポイント・スロット制、BAN、無償付与）

**状態: 2026-12-14 決定（初回実装のバランス）。実装済み（カタログ・規則・インスタンスルール・ビルド保存、メニューの Build / Perks / Players タブと Match / Perk Rules ページ）。MatchManager プレハブ、Ballpark・TestStadium の規則の配線、3 シーン（PracticeSpace を含む）のメニュー接続済み（PracticeSpace には MatchManager がないので BAN・付与は働かない）。実機確認は未実施。**
実装時に [player perks](player-perks.md)（カタログ、選択規則、同期、メニュー）と [menu](menu.md)（ページ id）を
この内容で改訂する。前提は [Pitch Repertoire](player-perks.md#pitch-repertoire-pitching-ids-2061--2071-2073)
（球種スロット perk）導入後のラインナップ。

2026-11-24 のバランス設計（基本ルールと暫定コスト表）を土台にし、2026-12-14 にテストプレイの知見で変えた点を本書に書く。
ポイントの値は perk の追加とバランス調整のたびに見直す（本書の値は初回実装の値であり、最終値ではない）。

## 背景（テストプレイからの知見）

| # | 知見 | 設計への反映 |
|---|---|---|
| 1 | 球速 perk は 1 段階で十分強い（上限は規定球速までが容易で、腕を速く振ればその先へ超えられる。フィジカル次第で 150-160 km/h）。球速カーブは厳しくしない | Pitch Speed II / III を既定で BAN（§4.3） |
| 2 | Homing III + 打球速度 III が強力、特に Homing III | Homing III を高コストにし、組み合わせにはほぼ全デバフが要るようにする（§2.4） |
| 3 | 球速 II / III 対策として、インスタンス内で使えない perk を決めたい | BAN（§4） |
| 4 | 逆に、特定の perk を制限なしで全員に配りたい（個人で外すことは可能） | 無償付与（§5） |
| 5 | 投手の球速は I で十分だが、野手の送球は II / III 水準が要る | 球速 perk を投球速度と送球速度に分離（§1.1） |
| 6 | 無制限に取れると個性が出ない | バフスロット 4 枠（§2.1） |
| 7 | 走力 2 種を両方 III にすると非現実的（一塁 3.64 s） | Max Speed III / Acceleration III を値上げ（§2.2） |
| 8 | フェード I は不要、II の性能で十分 | Pitch Fade を 1 段階化（§1.2） |

## 1. ラインナップの変更

### 1.1 球速 perk の分離

現行の Ball Speed（ids 2001 / 2011-2013）は投球上限と送球上限の 2 効果を持つ 1 系列。これを 2 系列に分ける。

| 系列 | カテゴリ | Id（Debuff / I / II / III） | 効果 | Debuff | std | I | II | III |
|---|---|---|---|---:|---:|---:|---:|---:|
| **Pitch Speed**（投球速度） | Pitching | 2001 / 2011 / 2012 / 2013（既存 id、名称変更） | 投球上限 km/h | 105 | 120 | 140 | 150 | 160 |
| **Throw Speed**（送球速度） | Fielding | 4021 / 4031 / 4032 / 4033（新規） | 送球上限 km/h | 90 | 120 | 135 | 145 | 155 |

- 能力値は現行のまま。既存 id は Pitch Speed（投球上限のみ）として残し、送球の効果を外す。永続化がないので移行処理は
  不要。
- 2026-11-24 の設計では球速は投球・送球一体の 1 perk だった。分離により、ポイントも別々に支払う（§2.3）。
- 送球は投手モードの牽制も含めて Throw Speed に従う（現行と同じく「送球」の扱い）。
- `PerkEffectsBehaviour` / `BallBehaviour.LocalThrowSpeedCapKmh` / `ManualPitchBehaviour` の読み先能力
  （`AbilityPitchSpeedCap`、`AbilityThrowSpeedCap`）は変わらず、系列と能力の対応表だけが変わる。
- メニュー: Pitching 4 枚（Pitch Speed、Spin、Control、Pitch Repertoire）、Fielding 2 枚（Catch Radius、Throw Speed）。
  Throw Speed のアイコン（`ThrowSpeed.svg`）を追加する。
- 投球上限の超過量（規定球速の 5 % ほどを意図していたが現状と一致しない）は別 Issue で扱い、本設計の範囲外。

### 1.2 Pitch Fade の 1 段階化

- Pitch Fade I（5001）を廃止（id は欠番、再利用しない）。Pitch Fade II（5002）を段階なしの **Pitch Fade**
  （4 リング、現行 II の性能）にする。
- カードは Landing Indicator と同じオン / オフスイッチ。`GetFadeLevel()` は 2 か 0。
- 受信・保存した選択に 5001 があれば、そのビルドは未知 id で無効になる（§2.5、落とさない）。

### 1.3 変更後の系列一覧

- Batting: Bunt / Homing I-III / Batted Ball Speed D, I-III / Sweet Spot D, I-III / Contact Range D, I / Timing Tolerance I-III（II / III は 2026-12-22 追加）
- Pitching: Pitch Speed D, I-III / Spin D, I-III / Control D, I-III / Pitch Repertoire D, I-III
- Running: Max Speed D, I-III / Acceleration D, I-III / Jump I
- Fielding: Catch Radius D, I-III / Throw Speed D, I-III
- Visual Aids: Pitch Fade / Landing Indicator

## 2. ポイント・スロット制

### 2.1 基本ルール（2026-11-24 確定、2026-12-14 再確認）

| 項目 | 内容 |
|---|---|
| 初期ポイント | 0 pt |
| デバフ | 取得でポイントを **獲得**（perk ごとの値、上限なし）。スロットを使わない |
| バフ | 取得でポイントを **消費**（perk ごと・段階ごとの値） |
| 残高 | マイナスのビルドは無効（§2.5、編集中の一時的な超過は可）。未使用ポイントは残してよい |
| 利用範囲 | 投球・打撃・走塁・守備・補助で共通 |
| バフスロット | 全カテゴリ共通で **4 枠**（検証基準）。バフ 1 つにつき 1 枠、I / II / III で差なし |
| 同系列の段階違い、同能力のバフとデバフ | 同時取得不可（既存の規則） |
| 無償付与された perk | ポイントもスロットも使わない（§5） |

ビルドが有効（選択が効く）なのは次の 2 条件を同時に満たすときだけ（満たさないビルドの扱いは §2.5）。

```text
獲得ポイント − 消費ポイント ≥ 0
取得バフ数 ≤ バフスロット上限（4）
```

- ポイントとスロットは別々の制約。ポイントが余っていても 5 個目のバフは取れない。スロットが余っていれば
  ポイントが足りないバフも選べるが、残高が 0 以上に戻るまでビルドは無効（Issue #52）。
- ポイント予算の上限はない。使えるポイントの上限は、取れるデバフの獲得ポイントの合計で決まる（§2.4）。
- スロット上限はコード上の定数 `PerkRules.SlotLimit`。インスタンス内では変更できない（規則ページにも設定項目を置かない）。
- 球種スロット（Pitch Repertoire の効果）はこのバフスロットとは別物（「球種スロット」と書き分ける）。
- 組み合わせ専用の加算や排他条件は作らない。重さは段階コストと、取れるデバフの合計だけで表す。
- 投手 perk のデバフが野手にとってのポイント源になるのはゲームデザイン上の想定どおり。

### 2.2 2026-11-24 の暫定コスト表からの変更

| 項目 | 変更 | 理由 |
|---|---|---|
| 球速 | Pitch Speed と Throw Speed に分離し、別々に値付け。Pitch Speed III −24 pt は維持 | 知見 5。−24 は確定値 |
| Control II | −9 → **−11** | 分離で Throw Speed D の 2 pt が増え、Pitch Speed III + Control II が成立してしまうため（§2.4） |
| Pitch Repertoire | 段階の定義を 2026-12-14 の決定（I 3 種 / II 4 種 / III 6 種）に合わせて値付けし直す | 2026-11-24 時点は I 4 種 / II 5 種の 2 段階 |
| Max Speed III / Acceleration III | −12 → **−14** / −11 → **−13** | 知見 7 |
| Homing、Pitch Fade、Landing Indicator | 新しく値付け（未確定だった） | Homing III は知見 2 |
| Pitch Fade | 1 段階化（§1.2） | 知見 8 |

### 2.3 コスト表（2026-12-24 改訂。+ は獲得、− は消費）

| 系列 | デバフ | I | II | III | 由来 |
|---|---:|---:|---:|---:|---|
| **Pitch Speed**（投球） | +4 | −8 | −14 | **−24** | III は確定値。デバフは 11-24 の球速 +6 を投球 +4 / 送球 +2 に分割 |
| **Throw Speed**（送球） | +2 | −2 | −4 | −7 | 12-24 値下げ（−3 / −6 / −10） |
| Control | +5 | −5 | **−11** | −14 | II を変更 |
| Pitch Repertoire | +3 | −3（3 種） | −5（4 種） | −10（6 種） | 12-14 の段階定義に合わせて値付け |
| Spin | +3 | −4 | −7 | −11 | 11-24 のまま |
| Batted Ball Speed | +5 | −3 | −6 | −10 | 12-24 値下げ（−4 / −8 / −13） |
| Contact Range | +4 | −2 | | | 12-24 値下げ（−6） |
| Sweet Spot Tolerance | +4 | −1 | −2 | −4 | 12-24 値下げ（−3 / −6 / −10） |
| Timing Tolerance | | −3 | −6 | −11 | 12-24 値下げ（−5 / −9 / −14） |
| Bunt | | −1 | | | 12-24 値下げ（−4） |
| **Homing** | | −3 | −6 | **−14** | 12-24 値下げ（−6 / −11 / −18）、性能は I 25 → 40 %、II 50 → 60 % |
| Max Speed | +5 | −3 | −5 | **−12** | 12-24 値下げ（−4 / −7 / −14） |
| Acceleration | +4 | −1 | −3 | **−10** | 12-24 値下げ（−4 / −7 / −13） |
| Jump | | −1 | | | 12-24 値下げ（−5） |
| Catch Radius | +4 | −3 | −5 | −8 | 12-24 値下げ（−4 / −7 / −11） |
| **Pitch Fade** | | −2 | | | 12-24 値下げ（−5） |
| **Landing Indicator** | | −1 | | | 12-24 値下げ（−3） |

- 値は `PerkCatalog` に perk ごとに持つ（デバフの獲得値も perk ごと）。全デバフの合計は 43 pt。
- Timing Tolerance（2026-12-22 実装）: 3 段階にし、効果に許容時間（I ±10 ms / II ±20 ms / III ±30 ms、
  標準 0）を加えた。yaw は全段階 60 / 45。デバフは設けない（全デバフの合計 43 pt と §2.4 の検算は変わらない）。
  新 id は 1082 / 1083。
  仕組みと 12-20 のログによる見積もりは [Bat Contact](bat-contact.md#timing-window-line-evaluation)。
- Pitch Speed I / II（−8 / −14）は送球の効果がなくなっても 11-24 の値のまま。送球の分だけ割高な可能性があり、
  テストプレイ後の調整候補。

#### 2026-12-24 の改訂

12-20 のテストプレイが打低だったことと、Timing Tolerance の拡張を受けた見直し。

- **目標: 守備走塁のデバフを取らなくても打撃に厚く張れる。** 野手が投球のデバフだけで得る 15 pt（Pitch Speed 4、
  Control 5、Repertoire 3、Spin 3）で、打撃バフの主力 2 つ以上を組めるようにする。
- 野手が使うバフだけを値下げした。投球バフの価格、全デバフの獲得値、初期 0 pt、4 枠、既定の BAN・付与は変えない
  （獲得値や初期 pt を増やすと Pitch Speed III + Control II が成立する、§2.4）。
- 効果の小さい perk（Bunt、Landing Indicator、Jump、Contact Range、Sweet Spot、Acceleration I / II）は特に安くした。
  乱用の歯止めは 4 枠。Acceleration III は Max Speed III との両取り（22 pt）が投球と守備のデバフ（21 pt）だけでは
  組めない値にしている。
- Homing は率を I 40 % / II 60 % / III 75 % にした。当たる幅の倍率（1 / (1 − 率)）は 1.7 / 2.5 / 4 倍で、段階の比が
  ほぼそろう（以前は 1.3 / 2 / 4）。I は既定の付与なので全員の打撃が上がる。
- 12-20 のログからスイングと投球を再現した試算（試合の 116 スイング、バントを除く。フェアは yaw からの推定、
  パワーは一定と仮定。段階の比較の目安）:

| 構成 | コンタクト | フェア |
|---|---:|---:|
| 旧 Homing I（付与のみ） | 22 % | 17 % |
| 旧 Homing II | 31 % | 24 % |
| 新 Homing I（付与のみ） | 29 % | 23 % |
| Homing III | 45 % | 34 % |
| 新 Homing I + Timing III | 68 % | 46 % |
| 新 Homing II + Timing II | 84 % | 49 % |

- 打高に振れたら、まず Timing II の値上げ（−7 か −8）を検討する。

### 2.4 組み合わせの検算

ある組み合わせに使えるポイントの最大値は、「その組み合わせのバフと同じ能力のデバフ」を除いた全デバフの合計になる。

| 組み合わせ | 必要 pt | 取れるデバフの最大 | 結果 |
|---|---:|---:|---|
| Pitch Speed III + Control II | 24 + 11 = 35 | 43 − 4 − 5 = 34 | **成立しない**（11-24 の方針どおり） |
| Pitch Speed III + Control I | 24 + 5 = 29 | 34 | 成立（余り 5） |
| Homing II + Timing II + Sweet Spot II + Jump | 6 + 6 + 2 + 1 = 15 | 43 − 4 = 39 | 投球のデバフ（15）だけで成立 |
| Timing III + Sweet Spot III | 11 + 4 = 15 | 39 | 投球のデバフだけで成立 |
| Homing III + 1 pt のバフ | 14 + 1 = 15 | 38 以上 | 投球のデバフだけで成立 |
| Homing III + Batted Ball Speed III | 14 + 10 = 24 | 43 − 5 = 38 | 投球と打撃のデバフ（23）では 1 pt 足りず、走塁・守備のデバフが 1 つ以上要る |
| Homing III + Batted Ball Speed III + Timing III | 14 + 10 + 11 = 35 | 38 | ほぼ全デバフで成立（余り 3）。改訂前は 45 で不成立 |
| Max Speed III + Acceleration III | 12 + 10 = 22 | 43 − 5 − 4 = 34 | 投球と守備のデバフ（21）では 1 pt 足りず、打撃のデバフが要る |

Pitch Speed III + Control II の不成立は余り 1 pt で保たれている。デバフを追加する（例: Endurance D +4）たびに
この表を検算し直す。

### 2.5 選択規則と有効性（Issue #52、2026-12-15 改訂）

判定は **規則 → 選択 → 有効性** の順に分ける。規則（BAN・付与）は審判が決め、選択は本人が編集し、有効性は
選択と規則から全クライアントが同じ純関数 `PerkRules.Validate` で判定する。**本人の選択は規則の変化でも
書き換えない**。

編集時の判定（`PerkRules.CheckAdd`、押せるかどうか）:

1. 未知 → `UnknownPerk`、未実装 → `NotImplemented`
2. BAN 中 → `Banned`（BAN 中の段階は押せない）
3. 重複 → `Duplicate`、同系列 → `SeriesConflict`、バフ / デバフ → `BuffDebuffConflict`
4. バフで枠が埋まっている → `SlotsFull`（5 個目のバフは拒否のまま）

- **ポイントは編集時に判定しない。** 先にバフを選んでからデバフで埋め合わせてよい。デバフを外して残高が
  マイナスになるのも許す。
- `TryReplacePerk`（段階変更）は、旧 perk を除いた選択に対して同じ規則で判定する（同じ系列の置き換えは枠を増やさない）。

有効性（`PerkRules.Validate`、順に最初の理由）: 選択数が範囲外・未知 id → `UnknownPerk`、未実装 → `NotImplemented`、
重複・同系列・バフ / デバフの衝突、BAN 中の perk を含む → `Banned`、バフが 4 個を超える → `SlotsFull`、残高が
マイナス → `InsufficientPoints`、それ以外は有効。

- **無効なビルドは付与だけにフォールバックする**（支払い選択も辞退も効かない。空のビルドと同じ実効選択）。
  一部の perk だけを落として残りを効かせることはしない。
- 付与の変化はビルドを無効にしない（付与は §2 の計算に入らない）。
- 無効の理由は Perks タブと Build タブに `BUILD INVALID: over budget by 3 pt` などの形で赤く出し、選択中の
  支払い perk を暗く表示する。Players タブはそのプレイヤーの実効選択（付与だけ）と `INVALID` を出す。
- 理由の例: `over budget by N pt`、`Pitch Speed II is banned`、`more than 4 buffs`、`unknown perk id`、
  `X is not implemented`、`X is selected twice`、`X conflicts with another stage of its series`、
  `X conflicts with a perk of the same ability`。

## 3. 実効選択（全員が同じ規則で算出）

選択の権威は 2 つに分ける。

| データ | 権威 | 同期 |
|---|---|---|
| 本人の支払い選択（perk id）、付与の辞退（系列）、球種構成 | PlayerObject の所有者 | `Perks`（Manual、既存） |
| BAN 一覧、付与一覧 | 審判（§4.2） | インスタンス規則 Behaviour（Manual） |

どのクライアントも次の純関数で実効選択を求める（`PerkRules.Effective`）。能力値・適用・捕手の球種参照・表示は
すべて実効選択を使う。

1. 支払い選択を `Validate`（§2.5）で判定する。有効なら支払い選択と辞退をそのまま使い、無効なら支払いも辞退も
   使わない（付与だけ）。
2. 付与一覧の各 perk について、BAN 中、本人が同じ系列を支払い選択している（デバフを含む）、本人がその系列の付与を
   辞退している、支払い選択と `BuffDebuffConflict` になる、のいずれかなら除き、残りを「付与」として加える。
3. 球種構成は切り詰めない。実効選択の球種スロット数までが使える球種で、それより後ろは保持したまま「ロック」になる
   （[Pitch Repertoire](player-perks.md)、Issue #53）。

両方の同期データから決まるので、どちらが先に届いても全クライアントの結果は一致し、受信の順序に依存する中間状態が
残らない。

## 4. BAN

### 4.1 意味

BAN 中の perk は **選択不可（`Banned`）・付与不可で、含むビルドは無効（§2.5）**。段階単位で指定する
（Pitch Speed II と III だけを BAN できる）。デバフも BAN できる。

BAN が追加されても、誰の選択も書き換えない（コミットも送信もしない）。BAN 中の perk を含むビルドは全クライアントで
同時に無効になり（付与だけ）、BAN が解除されれば元の選択のまま有効に戻る。本人は Perks / Build タブの
`BUILD INVALID: Pitch Speed II is banned` を見て、自分で外すか別のビルドに切り替える。

既に始まった投球・送球・打撃・捕球の値は変えない（既存の適用規則と同じ）。

### 4.2 誰が変更するか・同期

- 新規 `PerkInstanceRulesBehaviour`（`Runtime/Gameplay/Ball/Perk/`、Manual 同期）。同期変数は
  `_syncedBanned`（perk id、正確な長さ）、`_syncedGranted`（perk id）、`_syncedRevision`。
- **審判権限トークンと同じ GameObject（MatchManager の子 `UmpireAuthority`）に載せる。** VRChat の所有権は
  GameObject 単位なので、この Behaviour の所有者は常に審判であり、Manual 同期を送れるのも審判だけになる。
  受け付け側の権限確認、譲渡、独自の復旧が不要になる（[審判権限](umpire-authority.md) の不変条件をそのまま使う）。
  審判の交代（CLAIM・退室）では、新しい審判が受信済みの規則を引き継ぐ。
  同じ GameObject に UdonBehaviour が 2 つ並ぶので、自分の参照は `(UdonBehaviour)(Component)this` で取る。
- 編集は審判のクライアントだけ（UI も審判以外は押せない）。編集ごとに 1 回送信し、受信側はリビジョンが新しいときだけ
  取り込み、未知 id と、BAN と付与の両方にある id（BAN を優先して付与から外す）を落とす。
- 変更通知 `_OnPerkRulesChanged` を、登録した `PlayerPerkBehaviour`（全プレイヤー分）へ送る。各
  `PlayerPerkBehaviour` は有効性と実効選択を作り直して `_OnPerksChanged` を出す（ページ、マウンド、捕手リードが
  追従）。選択のコミットはしない。毎フレームの処理はない。
- `PlayerPerkBehaviour` は規則 Behaviour をシーン上のテンプレートインスタンスのフィールド `instanceRules` で参照する
  （`PerkEffects/Locomotion` と同じ設定方法）。未設定のワールドでは BAN も付与もない。

### 4.3 既定値（初回実装）

- Inspector の `defaultBannedPerks`、`defaultGrantedPerks`（perk id 配列）。MatchManager プレハブの `UmpireAuthority`
  に設定し、シーンごとに上書きできる。同期前（リビジョン 0）は全クライアントがこの既定値を使うので、編集されるまで
  送信は不要。
- **既定 BAN: Pitch Speed II（2012）、Pitch Speed III（2013）。**
- **既定付与: Homing I（1011）、Catch Radius I（4011）。** 根拠は §7.3。
- 審判は規則ページの RESET TO DEFAULTS（確認付き）でこの既定値に戻せる。
- 永続化はしない（インスタンスが変われば既定値に戻る）。

## 5. 無償付与

### 5.1 意味

付与された perk は **スロットもポイントも使わずに全員に自動で有効** になる。系列ごとに 1 段階まで
（同系列の 2 段階の付与は規則ページが受け付けない）。バフのみ（デバフは付与できない）。

### 5.2 個人での辞退と上書き

- **辞退**: 付与されたカードで STD（Landing Indicator などはスイッチのオフ）を押すと、その系列の付与を辞退する。
  辞退は系列単位で `Perks` に同期し（`_syncedOptOut`、系列 id）、後で付与の段階が変わっても辞退は続く。
  もう一度付与の段階を押すと辞退を取り消す。
- **付与の段階を押す**（Issue #52）: 付与された系列で付与と同じ段階を押すと、その系列の支払い選択（上位段階・
  デバフ）と辞退をまとめて外し、付与を FREE で使う（`TryTakeGrant`、1 回のコミット）。付与の段階を購入することは
  ない。既に付与を使っていれば何も起きない（冪等）。
- **上書き**: 付与と同じ系列の別段階を選ぶと、それは通常の選択になり、その系列の付与は使われない。上書きを外すと
  付与に戻る。
  - バフ: その段階の満額コストと 1 枠（差額方式は採らない）。
  - デバフ: 付与を辞退して、デバフの獲得ポイントを得る（例: Catch Radius I の付与を捨てて Catch Radius D の +4 pt）。

### 5.3 ポイント計算との関係

付与は §2 の計算に一切入らない（スロットにもポイントにも数えない）。付与で強くなった分のバランスはインスタンス側の
判断として扱う。

## 6. メニュー

### 6.0 Perks カテゴリの構成（2026-12-14 決定）

これまでの能力カテゴリごとのタブ（Batting、Pitching、Running、Fielding、Visual Aids）をやめ、3 タブにする。

| タブ | page id | Behaviour（`Logic/...`、Sync None） | 内容 |
|---|---:|---|---|
| **Build** | 15 | `PerkBuildPageBehaviour`（`Logic/PerkBuild`） | ビルドの切り替えと一覧（§11.5） |
| **Perks** | 8 | `PerkPageBehaviour`（`Logic/Perks`、1 つにまとめる） | perk の選択（§6.1） |
| **Players** | 16 | `PerkPlayersPageBehaviour`（`Logic/PerkPlayers`） | 他のプレイヤーのビルド（§12） |

- 旧 page id 9-12（Pitching、Running、Fielding、Visual Aids）は使わない（欠番）。Perks タブは旧 Batting の 8 を引き継ぐ。
- 色は全ページ共通で **バフ（支払い・付与とも）= 緑、デバフ = 赤**。段階はアイコンに既存のバッジ（I / II / III、
  デバフは下向きの印）を重ねる。
- Pitch カテゴリ（球種構成の Repertoire ページ）は perk システムの範囲外の独立機能として、そのまま残す。

### 6.1 Perks タブ（変更）

- **1 ページの縦スクロール**に、セクション Batting / Pitching / Running / Fielding / Visual Aids を順に並べる。
  各セクションは見出しと、そのカテゴリの系列カード（従来どおり DEBUFF / STD / I / II / III の段階選択、オン / オフの
  perk はスイッチ）。
- **上部（固定）**: セクションへ飛ぶボタン（Batting / Pitching / Running / Fielding / Visual Aids）、編集中のビルド
  （`Editing BUILD 2`）と `Slots 3 / 4`、無効なら赤い `BUILD INVALID: 理由`（§2.5）。右上にポイントを大きく
  `27 / 30 pt`（使用 / 獲得、予算内は緑・超過は赤、上に小さく `POINTS USED / AVAILABLE`、Issue #51）。ビルド番号の
  切り替えボタンはここには置かない（Build タブだけ）。
- **カード**: 段階ボタンにコストを表示（バフは `II −11`、デバフは `+5`）。BAN 中の段階は押せず錠前の表示、付与中の
  段階に `FREE` の印。枠が足りなくなる段階は押せるまま残し、押したときに理由を状態行に出す（なぜ取れないかを
  示すため）。ポイントが足りない段階は選べる（ビルドが無効になる、§2.5）。無効なビルドでは支払いの段階を暗く表示する。
- 状態行（最後の結果・拒否理由）は上部に置く。
- Build タブからアイコンで移動してきたときは、その perk のセクションまでスクロールした状態で開く
  （`ShowSection(category)`）。
- 実装メモ（2026-12-14）: BAN 中の段階は錠前の画像ではなく段階ボタンの 2 行目に `BAN` と表示する（付与は `FREE`、
  それ以外はポイント `-14` / `+4`）。オン / オフの perk はスイッチのままで、効果行にコストか `(banned)` を出す。
  右の能力値表示は全カテゴリ分をまとめて出す。

### 6.2 Match / Perk Rules ページ（新規）

- Match カテゴリに 3 枚目のタブ **Perk Rules**（Umpire、Roster の後。page id 14、`PerkRulesPageBehaviour`、
  `Logic/PerkRules`、Sync None）。審判の操作を Match カテゴリにまとめる。
  全員が閲覧でき、編集は審判だけ（審判以外はボタンを押せず、「Umpire only」と現在の審判名を表示）。
- 上部の切り替えで **BAN** / **GRANT** の 2 モード。全系列を Perks ページと同じカード（DEBUFF / STD / I / II / III）で
  並べる。
  - BAN モード: 段階ボタンごとに BAN のオン / オフ。
  - GRANT モード: 系列ごとに付与する段階を 1 つ選ぶ（STD = 付与なし）。BAN 中の段階とデバフは押せない。
- RESET TO DEFAULTS（確認モーダル）、最後の結果と現在の審判名。
- 審判権限の判定は既存の `MatchOperatorAuthorityBehaviour.IsMatchOperator` をメニュー側で行う。呼び出しルート（summon）からは
  開かない。
- 実装メモ（2026-12-14）: ページの Behaviour（`Ball/Perk`）は Match の型を参照できないので、規則の Behaviour
  （`UmpireAuthority` 上、審判トークンと同じ GameObject）の Owner かどうかで判定する。これは `IsMatchOperator` と同じ
  プレイヤーを指す。規則は `PlayerPerkBehaviour.instanceRules` から見つけ、審判が替わると規則側の
  `OnOwnershipTransferred` で描き直す。

## 7. バランス調査（2026-12-14、改訂前の値で総当たり）

> この節の消費 pt と組み合わせ数は 2026-12-24 の改訂（§2.3）より前の値。現在の値での検算は §2.4。

4 枠以内・残高 0 以上で組めるビルドを総当たりし（BAN・付与なしで 39,259 通り）、代表例はデバフの内訳まで検算した。
実際の強さはテストプレイで判断する。一塁到達は [running balance](player-perks.md#running-balance) の値。

### 7.1 BAN・付与なしの極端なビルド

| ビルド | バフ（消費） | デバフ（獲得） | 残高 | 枠 | 特徴 |
|---|---|---|---:|---:|---|
| 160 km/h 専門投手 | Pitch Speed III 24、Control I 5 = 29 | 打撃 3 種、走力 2 種、Catch、Throw、Spin = 31 | 2 | 2 | 打撃・走塁・守備を捨てて 160 km/h。Control I を外せば 24 pt で制球・球種は標準 |
| スラップヒッター | Homing III 18、Max Speed III 14 = 32 | 投球系 4 種、Throw、打撃 3 種、Catch = 34 | 2 | 2 | 打球 144 km/h 上限、一塁 3.91 s |
| 当てる能力の極致 | Homing III 18、Sweet III 10、Timing 5、Fade 5 = 38 | 全 10 種 = 39 | 1 | 4 | 打球 144 km/h 上限、一塁 5.07 s |
| 長距離砲 | Homing III 18、BBS III 13、Timing 5 = 36 | Throw 以外の 9 種 = 36 | 0 | 3 | 一塁 5.07 s |
| バント安打 | Max Speed III 14、Accel III 13、Bunt 4 = 31 | Spin 以外の 8 種 = 31 | 0 | 3 | 一塁 3.64 s + Bunt |
| 投打二刀流 | Pitch Speed I 8、Control I 5、Homing III 18 = 31 | Repertoire 以外の 8 種 = 31 | 0 | 3 | 140 km/h・2 球種、Homing III |
| 守備職人 | Catch III 11、Throw III 10、Accel II 7、Landing 3 = 31 | 投球系 4 種、打撃 3 種、Max Speed = 33 | 2 | 4 | 一塁 4.73 s |
| 先発投手 | Pitch Speed I 8、Control I 5、Spin II 7、Repertoire II 5 = 25 | 打撃 3 種、走力 2 種、Catch = 26 | 1 | 4 | |

- III を 3 つ取るビルドも組める（例: Throw Speed III + Repertoire III + Homing III、38 pt）が、同じ役割のデバフ
  （Repertoire III に Pitch Speed D と Control D）を抱えるので、数字ほど強くない見込み。
- 投手は投球系デバフを使えないので、投球バフ 4 つの上限は 28 pt（例: Pitch Speed I + Control II + Repertoire II +
  Spin I）。打者側は 38-39 pt まで届く。

### 7.2 160 km/h の球種数（現状維持で決定）

Pitch Speed III（BAN を外した場合）で投球以外のデバフをすべて取ると残り 4 pt。残高（0 以上で成立）:

| Spin | 制球＼球種数 | D（1 種） | 標準（2 種） | I（3 種） | II（4 種） | III（6 種） |
|---|---|---:|---:|---:|---:|---:|
| 標準 | D | 12 | 9 | 6 | 4 | −1 |
| 標準 | 標準 | 7 | 4 | **1** | −1 | −6 |
| 標準 | I | 2 | −1 | −4 | −6 | −11 |
| D | 標準 | 10 | 7 | **4** | 2 | −3 |
| D | I | 5 | 2 | **−1** | −3 | −8 |

160 km/h で 3 球種は制球標準なら組める。制球 I を加えると 1 pt 足りない。この状態で決定（2026-12-14）。

### 7.3 既定の BAN・付与（Pitch Speed II / III BAN、Homing・Catch Radius I 付与）

全員が約 10 pt 分（Homing I 6 + Catch Radius I 4）を無料で、スロットを使わずに持つ。比較のため Homing II 付与
（約 15 pt 分）も調べ、I を採った。

| 実効の Homing | Homing II 付与 | **Homing I 付与（採用）** |
|---|---|---|
| III（購入） | Homing III + BBS III + Sweet I（34/34、3 枠） | 同じ。I からの上積みが 2 段階になり、18 pt の価値が上がる |
| II | 付与のまま BBS III + Sweet III + Timing + Fade（33/34、4 枠） | II を 11 pt で購入し BBS III + Sweet III（34/34、3 枠）。Timing と Fade は付かない |
| I | — | 付与のまま BBS III + Sweet III + Timing + Fade（33/34、4 枠） |

- Homing II 付与では打撃全振りの完成形が安くなり、Homing III はほとんど買われない（18 pt で 1 段階）。I 付与では
  Homing II が選択肢に戻る。
- 走力 III+III（27/30、Catch I は残る）の走者に付く Homing は I。
- 投手の上限（28 pt）は変わらず、相手打者の標準が Homing I なので、II 付与より投手側の不利が小さい。
- ポイントを詰めるビルドは Catch Radius I の付与を辞退して Catch D（+4）を取る（§5.2 で許可）。付与の効果は
  ビルドを詰めない利用者に残る。

## 8. 影響範囲

| 対象 | 変更 |
|---|---|
| `PerkCatalog` | 系列分割（Throw Speed 新設、Pitch Speed 改名）、Fade I 廃止、perk ごとのポイント（獲得 / 消費） |
| `PerkRules` | `Banned` / `SlotsFull` / `InsufficientPoints`、残高とスロットの計算、`Validate`・`EffectivePaid`（§2.5）、`SanitizeOptOut` |
| `PlayerPerkBehaviour` | 実効選択と有効性のキャッシュ、辞退の API と同期（`_syncedOptOut`）、`TryTakeGrant`、`instanceRules` |
| `PerkInstanceRulesBehaviour` | 新規（BAN・付与の同期、既定値、変更通知） |
| `PerkPageBehaviour`、`PerkRulesPageBehaviour` | 表示変更、新規ページ |
| `PitchRepertoirePageBehaviour`、`CatcherLeadBehaviour` | 実効選択の球種スロット数を使う（呼び出しは既存の API 経由で変更なし） |
| プレハブ・シーン | `UmpireAuthority` に規則 Behaviour と既定値、テンプレートの `instanceRules`、メニューのタブとページ、Throw Speed アイコン。Ballpark / PracticeSpace / TestStadium の Udon 上書きテーブル（[テンプレートの上書き](player-perks.md#scene-setup)）も更新 |
| ビルドの保存（§11） | `PlayerPerkBehaviour` に `_ApplyBuild`、PlayerData の読み書き、`PerkRules.CopyIds`、`PerkBuildPageBehaviour`（page id 15） |
| Perks カテゴリの再構成（§6） | 5 タブを Build / Perks / Players の 3 タブに。Perks タブは縦スクロールのセクション構成（`PerkPageBehaviour` 1 つ）、バフの色を緑に統一、メニュー構築（`Build Menu Prefabs`）とシーンの Udon 上書きテーブルの更新 |
| 他プレイヤーの表示（§12） | `PerkPlayersPageBehaviour`（page id 16）、`PerkLookup.ForPlayer` の利用 |
| ClientSim シミュレーション | 既定の BAN・付与が既存フローの perk 選択に影響しないか確認（影響するフローは規則を明示） |

## 9. 検証（予定）

- T# テスト: 残高とスロット（§2.4 の検算表と §7 のビルド例を含む）、各拒否コードと選択不変、置き換えの差額判定、
  デバフを外すときの拒否、BAN されたデバフによるバフの除外、`Effective`（BAN、付与、辞退、バフ・デバフでの上書き、
  BAN と付与の重複）、BAN 追加時の削除コミットと球種構成の切り詰め、規則の同期（Mimic: リビジョン、遅れて入室、
  所有者以外の送信なし）、既定値、分割後の投球・送球上限、Fade の 1 段階化。
- ClientSim: 審判による BAN / 付与の編集と全員への反映、審判交代後の編集、ページ表示。ビルドの保存・切り替え・
  CLEAR、PlayerData の復元（入室し直し）、BAN 下での読み込み、他プレイヤーの一覧と詳細（入退室を含む）。
- T# テスト（§11-12）: ビルド文字列の読み書きと壊れた文字列、`Validate`、`_ApplyBuild` が 1 回のコミット・同期で
  あること、読み込みで保存データを書き換えないこと、他人の実効選択の計算。
- 実機（複数クライアント）: 審判交代をまたぐ規則の引き継ぎ、遅れて入室した人の実効選択。
- Performance Budget: 対象の Bat Behaviour は変わらない見込み。`PlayerPerkBehaviour` は `inspect cost: true` で前後比較。

## 10. 決定事項と範囲外

決定済み（2026-12-14）:

- 球速上限はハードリミットではなく、規定球速までは容易に届き、腕を速く振ればその先へ超えられる仕組み。超過量の
  不一致は別 Issue。
- ポイント予算の上限はない。制約は残高 ≥ 0 とバフスロット上限だけ（2026-11-24 の基本ルール）。組み合わせ加算は作らない。
  満たさないビルドは無効で付与だけになる（2026-12-15、Issue #52）。
- スロット上限（検証基準 4 枠）はインスタンス内で変更不可。
- デバフの獲得ポイントは perk ごとに設定可能、上限なし。
- 投手 perk のデバフが野手のポイント源になるのは想定どおり。ポイントの値は perk の追加・バランス調整のたびに見直す。
- 付与系列の上位段階は満額購入。付与された系列でも、付与を辞退して同じ系列のデバフを選べる。
- Rules ページは Match カテゴリに置く。
- ビルドは 3 パターン、自動保存、名前なし（番号で切り替え）、COPY なし、CLEAR あり。球種構成はビルドに含めない。
- Perks カテゴリは Build / Perks / Players の 3 タブ。Perks タブは縦スクロールのセクションと上部のジャンプボタン。
  ビルド番号の切り替えは Build タブだけ。バフは緑、デバフは赤。
- Players タブは PlayerID 順、詳細表示なし。
- 160 km/h の球種数は現状維持（§7.2）。
- 初回実装は §2.3 のコスト表と §4.3 の既定値（Pitch Speed II / III BAN、Homing I・Catch Radius I 付与）で行う。

本書の範囲外（カタログ未登録、2026-11-24 の決定は変えない）:

- アームスロット特殊パーク（0 pt、バフスロット 1 枠、内包デバフはポイントを生まない）。追加するときは §2.4 を検算する。
- Endurance（疲労耐性、案: D +4 / I −3 / II −7 / III −11）。作用先と回復条件が未確定。追加すると
  Pitch Speed III + Control II が成立するので、その時点でコストを見直す。
- 試合中（ロスター登録中）のビルド編集ロック。現行どおり、いつでも変更可。

テストプレイ後の調整候補: スロット上限の最終値、Pitch Speed I / II の値（分離で送球の効果が抜けた分）、各コスト。

## 11. ビルドの保存と切り替え（3 パターン）

**状態: 2026-12-14 決定。実装済み（実機確認は未実施）。**

### 11.1 ビルドの中身

1 つのビルドは、本人が決める次の 2 つの組。

| 内容 | 由来 |
|---|---|
| 支払い選択（perk id、選択順） | `Perks` の選択 |
| 付与の辞退（系列 id） | §5.2 |

- BAN・付与の一覧はインスタンスの規則なのでビルドに含めない。実効選択（§3）は、読み込んだビルドとその場の規則から
  いつも通り計算する。
- **球種構成はビルドに含めない。** perk システムが扱うのは球種スロット数（Pitch Repertoire perk の効果）だけで、
  球種構成とその表示は範囲外（Pitch カテゴリの独立機能）。ビルドの切り替えで球種スロット数が減っても球種構成は
  切り詰めず、スロット数を超えた分はロックになる（Issue #53）。球種構成は PlayerData の `vvbc.pitch.repertoire` に
  ビルドとは別に保存する（[Pitch Repertoire](player-perks.md)）。
- 名前は付けない。ビルドは番号 1 / 2 / 3 で選ぶ。

### 11.2 使い方（自動保存）

- **現在のビルドは常に 3 つのどれか（使用中のビルド）。** perk・辞退の編集が確定するたびに、使用中のビルドへ自動で
  保存する（保存ボタンはない）。
- **切り替え**: Build タブの番号ボタンで別のビルドを選ぶと、そのビルドを読み込んで現在のビルドにする。読み込みは
  1 回のコミット・1 回の同期で、旧ビルドと新ビルドが混ざった選択を他のクライアントが受け取ることはない
  （新 API `_ApplyBuild`）。
- **CLEAR**: 使用中のビルドを空にする（支払い選択と辞退を消す。付与は残る）。確認モーダル付き。従来の Perks ページの
  CLEAR ALL はこれに置き換える。
- **COPY は作らない。**
- 切り替えはいつでもできる（perk の編集と同じ。既に始まった投球・送球・打撃・捕球の値は変えない）。

### 11.3 読み込み時の整合

保存したビルドは、別のインスタンスの規則や、後のバージョンのコスト表の下で読み込まれることがある。読み込みでは
何も落とさない（`PerkRules.CopyIds` で形だけ写す。Issue #52）。未知・未実装の id、BAN 中の perk、スロット超過、
残高不足を含むビルドはそのまま読み込まれ、§2.5 の有効性で無効（付与だけ）になる。理由は `BUILD INVALID: ...` として
出るので、本人が編集して直す。**保存されたビルドは読み込みでは書き換えない**（BAN のないインスタンスで読み込めば
そのまま有効）。

### 11.4 永続化（PlayerData）

| キー | 型 | 内容 |
|---|---|---|
| `vvbc.perks.active` | int | 使用中のビルド番号（0-2） |
| `vvbc.perks.build0` / `build1` / `build2` | string | ビルドの中身 |
| `vvbc.pitch.repertoire` | string | 球種構成（ビルドとは別、`1|0,4,6` = 版と球種番号。Issue #53、[Pitch Repertoire](player-perks.md)） |

- 文字列の形式: `1|1011,3013,1021|4010` = 版 `1`、支払い選択、辞退した系列（各欄はカンマ区切り、空欄可）。版が
  分からない・壊れた文字列は空のビルドとして扱う。PlayerData は配列を持てないので文字列にする。
- ローカルプレイヤーの `OnPlayerRestored` で読み、使用中のビルドを §11.3 の手順で読み込む。それまで Perks タブの編集と
  ビルドの切り替えは押せない（「Loading saved data」）。一般に入室から数秒で届く。
- 保存データがない人（初回）は 3 つとも空、使用中は BUILD 1。
- 他人の PlayerData は読まない。他のクライアントが受け取るのは、これまでどおり `Perks` の同期（現在のビルドだけ）。
  使用中のビルド番号も同期しない。
- 書き込みは所有者のクライアントだけ、編集の確定ごとに 1 回（毎フレームの処理はない）。
- ClientSim は手動 Play で PlayerData を `ClientSimStorage` に保存するので、シミュレーション前に初期化する手順を
  既存どおり守る。

### 11.5 Build タブ

上から順に:

1. **ビルド番号**: `1` `2` `3` の切り替えボタン（トグル、使用中が点灯）と、その横に CLEAR（確認モーダル）。
2. **バフ行（1 行）**: 4 つのスロット枠。支払いのバフを選択順にアイコンで入れ、空き枠は破線のアイコン枠として見せる
   （バフが 1 つもなければ 4 枠とも破線で、先頭から空いていることが分かる）。
3. **付与行（1 行）**: 実効選択に入っている無償付与の perk のアイコン（スロット枠ではない）。付与がなければ行の先頭に
   破線のアイコン枠を 1 つ出す（行の高さは固定）。
4. **デバフ（最大 2 行）**: 選択中のデバフのアイコン。全デバフ（11 系列）が 2 行に収まるように、横幅に合わせて
   アイコンの大きさを決める（1 行 6 個）。デバフがなければ 1 行目の先頭に破線のアイコン枠を 1 つ出す。
5. **ビルド情報（右のテキスト）**: 標準から変わった能力値だけを
   `Max Speed 8.0 → 9.9 m/s` の形でカテゴリ順に並べる。値は付与を含めた実効選択によるもの（右の能力値表示と同じ
   出所、`PlayerPerkBehaviour` の適用値）。球種スロット数が変われば `Pitch slots 2 → 3` として出す。

- 上部の右にポイントを Perks タブと同じ形で大きく出す（`27 / 30 pt`、使用 / 獲得、予算内は緑・超過は赤、Issue #51）。
  ヘッダー（`BUILD 2 IN USE   SLOTS 3 / 4`）の次の行に、無効なら赤い `BUILD INVALID: 理由`。
- アイコンは Perks タブと同じもの。バフ（支払い・付与）は緑、デバフは赤、段階バッジを重ねる。無効なビルドでは
  支払いのバフ・デバフを暗く表示し、付与行は実際に効いている付与を出す。
- **破線のアイコン枠**は「何も選ばれていない」ことを示す専用の画像（アイコンと同じ大きさ、色なし、押しても何も
  起きない）。
- **アイコンを押すと**、その perk のセクションまでスクロールした Perks タブへ移動する。
- 押せるのは本人だけ（既存のページと同じ）。PlayerData の復元前は番号ボタンと CLEAR が押せない。

## 12. 他のプレイヤーのビルド表示

**状態: 2026-12-14 決定。実装済み（実機確認は未実施）。**

### 12.1 データ

新しい同期は不要。各プレイヤーの `Perks`（支払い選択、辞退）とインスタンス規則は既に全員へ同期されているので、
どのクライアントも他人の実効選択（§3）を計算できる。表示は **実効選択**（実際に効いているもの。付与を含み、BAN で
無効なものは出さない）。保存した 3 パターン、使用中の番号、球種構成は表示しない。

### 12.2 Players タブ

- 全員が閲覧できる（非公開にする設定は設けない）。
- **縦スクロール**のリストに、プレイヤーごとのカードを **PlayerID 順** に並べる（自分も含む）。
- **カード**: キャプションにプレイヤー名、その横にポイント `27 / 30 pt`（使用 / 獲得、予算内は緑・超過は赤、
  Issue #51）。無効なビルドはその後ろに赤い `INVALID`。その下の 1 行に、実効選択の支払いのバフ → 付与 →
  デバフの順でアイコンを並べる（色は Build タブと同じ。無効なら付与だけ）。段階はアイコンに重ねず、
  **アイコンの下の行** に白い太字の `I` / `II` / `III`、デバフは赤い下向きの印、段階のない perk は `ON` で出す
  （2026-12-24。以前はアイコンの右下に同じ緑の小さい文字を重ねていて読めなかった）。perk が 1 つもない（付与もない）プレイヤーは、
  行の先頭に破線のアイコン枠を 1 つ出す。最大で十数個になるので、横幅に収まるように
  アイコンの大きさを決める。
- カードを押しても何も起きない（詳細表示はない）。
- 更新: ページを表示している間だけ。表示したとき、各プレイヤーの `_OnPerksChanged`、規則の変更、入退室
  （`OnPlayerJoined` / `OnPlayerLeft`）で描き直す。毎フレームの処理はない。
- 各プレイヤーの `PlayerPerkBehaviour` は `PerkLookup.ForPlayer` で探し、見つかった分だけ変更通知に登録する。
  PlayerObject がまだない（入室直後）プレイヤーはカードに「Loading」と表示し、表示中は 1 秒ごと（最大 60 秒）に
  探し直す。
- 他人の能力値（m/s など）は出さない。perk と段階、ポイントだけを出す。
- カードは最大人数分（インスタンスの上限）を前もって用意し、使わない分を隠す（実行中に UI を生成しない）。
- 実装メモ（2026-12-14）: 用意するカードは 40 枚（`UnifiedMenuBuilder.PlayerCardCount`）。それを超える人数では
  PlayerID の大きい順に表示されない。アイコンは 1 行 20 個まで。
