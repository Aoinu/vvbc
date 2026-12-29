# 診断ログ

**状態: 2026-12-09 承認（§10 の決定事項）。第 1 段階を実装中。**

実機テストの VRChat ログ（`output_log_*.txt`）だけで、「なぜ判定されなかったか」「誰が何をしたか」を後から
追えるようにする。対象は、試合とロスターの進行、審判権限、自動審判への入力と判定、打球と捕球の競合。

## 背景（2026-12-08 の実機テスト）

1 台分のログ（88,000 行、うち VVBC の行は大半が性能計測と毎フレームに近い診断）を調べたが、次が分からなかった。

- 試合モードで PLAY! がコールされた後、約 36 分間なにも判定されなかった理由。考えられる原因は、
  投手が登録上の守備側 P でない（投球を読み飛ばす）、判定材料のイベントの拒否、他クライアントでライブ状態が
  表示されていない、のいずれかだが、どれも黙って起き、ログに出ない。
- 打者のクライアントが投球結果を送らなかったのか、受け手が拒否したのか。
- 審判権限が誰に、いつ、なぜ移ったか（同期回数の増減から時刻を推定するしかなかった）。
- player ID と名前の対応（入室順から推定するしかなかった）。
- review の引数の意味（例: `Missed base player 2 arg 4` が「打者走者が本塁の判定範囲に入った」ことだと、
  コードを読まないと分からない）。

## 1. 原則

1. **状態が変わったとき、要求を拒否したとき、入力を無視したときに、理由付きで必ず 1 行出す。**
   黙って捨てる経路を残さない。
2. **要求した側と決めた側の両方に出す。** 要求側は「送った」、決めた側（所有者）は「適用 / 拒否と理由」。
   要求番号で突き合わせる。
3. **打撃処理中はフレームごとのログを書き込まない。** 投球中の追跡値はメモリに記録し、§3.7 の方法で後から出力する。既存の高頻度の診断
   （`FlightDiag`、`BallNetwork[diag]`、`PitchSync[diag]`、`[VVBC Locomotion] sample`）は対象外で、
   既存のスイッチのまま（§7）。
4. **コードの数値ではなく名前で出す**（`RejectedNotBatter` → `"NotBatter"`、base 4 → `"home"`）。
5. ログはローカル出力のみで、同期量は増えない。例外は、審判の訂正時などに対象のプレー 1 回分を審判の端末へ送る
   [プレー記録の収集](play-record.md)だけ。

## 2. 形式

[テレメトリ設計](telemetry.md#1-共通ログ形式) と同じ封筒（共通キー）を使い、接頭辞だけ分ける。

```text
[VVBC-EVT] {"fmt":1,"comp":"match","ev":"live.start","sv":1,"rt":3475.71,"st":2067724.96,"obs":1,"req":12,"by":4,"result":"Applied","play":7}
```

| キー | 内容 |
|---|---|
| 接頭辞 `[VVBC-EVT]` | 抽出用。`[VVBC-PROF]`、`[VVBC-TLM]` と同じ流儀 |
| `fmt` | 封筒の版 |
| `comp` | 分類: `session` `authority` `match` `roster` `umpire` `events` `pitch` `ball` |
| `ev` | 事象名（下表） |
| `sv` | `comp`+`ev` ごとのスキーマ版 |
| `rt`、`st` | `Time.realtimeSinceStartupAsDouble` とサーバー時刻（性能計測行や他クライアントのログとの突き合わせ用） |
| `obs` | 出力したクライアントのローカル player ID |
| `req` | 要求番号（要求側と決めた側の突き合わせ用。要求を伴う事象だけ） |
| `result` / `reason` | 結果名と、拒否・無視の理由名 |

数値と文字列の規則（小数点、エスケープ、単位）はテレメトリ設計と同じ。T# はモジュールフォルダをまたいで
ヘルパー型を共有できないため、整形は出力する Behaviour ごとの小さなローカル関数にする（`VvbcFixed` と同じ扱い）。

**名前の扱い**: 毎行に名前は入れない。`session.player` 行で ID と名前の対応を出し、事象の行は ID だけにする。
ただし審判の交代と、ライブ開始時の登録の行には読みやすさのため名前も入れる。

## 3. 出力する事象

### 3.1 セッション（`session`）

| ev | いつ | 内容 |
|---|---|---|
| `session.start` | 初期化時 | ビルドラベル、球場識別子、自分の ID と名前、マスターかどうか、VVBC_PROFILING の有無 |
| `session.player` | 入室・退室のたび（自分を含む） | ID、名前、入室 / 退室、マスターの ID |
| `session.owner` | 主要オブジェクトの所有権移動のたび（MatchManager、RosterManager、UmpireAuthority） | オブジェクト、旧 → 新の所有者 |

### 3.2 審判権限（`authority`）

| ev | いつ | 内容 |
|---|---|---|
| `authority.claim` | CLAIM を確定したクライアント | 要求番号、見ていた審判と世代 |
| `authority.changed` | 全クライアント（所有者が変わったと分かったとき） | 旧 → 新の審判（ID と名前）、理由（初期 / 取得 / 退室）、世代。取得（claim）と記録した直後（2 秒以内）に旧審判の退室が届いたら、同じ交代を `reason:"leave"`、`corrects:"claim"` でもう 1 行出す（#62: トークンの移動が退室の通知より先に届くことがある）。このとき `session.player` の退室行の `umpire` も true |
| `authority.refused` | 世代違いや所有者でないことで操作を拒否した受け手 | 要求番号、送り手、送り手の世代と受け手の世代 |

### 3.3 試合の進行（`match`）

| ev | いつ | 内容 |
|---|---|---|
| `match.request` | 要求側（モード切替、ライブ開始、TIME、判定入力、補正、初期化） | 要求番号、種類、引数 |
| `match.result` | 決めた側（MatchManager の所有者） | 要求番号、送り手、`Applied` か拒否理由（`RejectedRoster`、`RejectedAttention` など）、残っている注意フラグ |
| `match.correction` | 手動操作で状態を変更した所有者 | 入力者、操作、適用前後の表示値、変更した試合状態、関連する投球候補。拒否、重複、変化なしは `match.result` のみ |
| `match.live` | 全クライアント（ライブ状態を受け取り、表示するか決めたとき） | プレー ID、採用 / 不採用、不採用なら `FindViolation` の理由。採用時は開始からの経過 `sinceStart`（PLAY 遅延の段階時間） |
| `match.lock` | 決めた側（ライブ開始後のロスターロック） | `requested` / `retry`（保持されないまま `lockTimeoutSeconds` 経過、再要求と警告。TIME はかけない）/ `confirmed`。プレー ID、要求回数、開始からの経過、スナップショットと現在のロスター版 |
| `match.commit` | 決めた側と受け取った各クライアント | プレー ID、終了理由（TIME、スリーアウト、デッドボール…）、カウントと得点 |
| `match.recovery` | 復旧の開始と終了 | 結果、採用した版、候補ごとの不採用理由 |

### 3.4 ロスター（`roster`）

| ev | いつ | 内容 |
|---|---|---|
| `roster.request` / `roster.result` | 登録、解除、並べ替え、ロック | `match` と同じ組み立て |
| `roster.snapshot` | ライブ開始時（決めた側） | 両チームの守備位置（P..RF）と打順、打者と投手。ID と名前 |

`roster.snapshot` があれば、今回のような「投手が登録上の P でない」をすぐ確かめられる。

### 3.5 自動審判（`umpire`、MatchManager の所有者だけ）

| ev | いつ | 内容 |
|---|---|---|
| `umpire.pitch` | 投球をボール履歴で見つけたとき | 投手、投球番号、公式 / 練習、扱う / 読み飛ばす。読み飛ばす理由（`NotDefenseP`、`BeforePlay`、`Older`） |
| `umpire.ruling` | 判定を適用・拒否したとき | 判定名、対象（走者・打者）、根拠の事象と時刻、結果 |
| `umpire.default` / `umpire.dropped` | 観測できなかった・前後を決められなかった場面を既定の判定で裁いたとき（default）、適用できない判定や投球を捨てたとき（dropped）。プレーごとに同じ内容は 1 回 | `note`（`NoPitchResult`、`SwingUnknown`、`RulingRefused` など）、`code`、`play`、`t`、投球（`pitcher`、`pitch`）または対象のプレイヤー。既定の判定の一覧は [automatic-umpire.md](automatic-umpire.md#default-rulings) |
| `umpire.tag` | タッグを 1 件判定するごと（issue #32） | `play`、`fielder`、`runner`、`t`（判定に使った時刻。人のタッグは「実際の時刻 − 表示の遅れ」と捕球時刻の遅いほう）、`raw`（タッグの実際の時刻）、`delay_ms`（野手のクライアントが測った走者の表示の遅れ。0 以下は未計測）、`near`（直近の `touch` / `leave`）と `base`、`gap`（その触塁・離塁と `t` の時間差。負は `t` より前）、`ruling`（判定コード。0 は判定なし）、`result`（`out` / `safe`）。セーフのときだけ `late`（走者の判定が確定した後に届いた）、`afterThirdOut`（3 アウト成立より後。2026-12-24 追加、issue #70）、`unknown`（触塁が不明だった塁と理由 `塁:番号`。1 = イベントか触塁ビットの欠落、2 = プレー開始前、3 = 保持ログより前、4 = 開始時の状態と矛盾、5 = 状態が分からない、6 = 現在の触塁ビットと矛盾）と `log`（保持ログの件数） |
| `umpire.passing` | 前の走者を追い越す位置の触塁を無視したとき（アウトにはしない。手動判定の根拠にする） | `runner`、`from`（いまの塁）、`touched`（触れた塁）、`ahead`（前の走者）、`aheadBase`、`play`、`t` |
| `umpire.thirdStrike` | 2026-12-22 追加（常時、issue #68）。第 3 ストライクの捕球 / 振り逃げを決めたとき。待ち時間のあとに捕手の捕球が届いたときも 1 行（判定は変えない） | `basis`（`catcherCatch` 捕手の捕球 / `catcherBounce` 捕手側でバウンド後 / `ownerGround` 捕球が届かず Owner 側の接地 / `timeout` どちらも無し / `bouncedBeforePlate` / `foulTip` / `lateCatch`・`lateBounce` 判定後に届いた）、`pitcher`、`pitch`、`play`、`strike`、`catch`（捕球のみ届かず送球で代用したときは `throw`）、`ownerGround`。`catch` と `ownerGround` は別のクライアントの時刻なので前後を比べない |
| `umpire.fairFoul` | 2026-12-19 追加（常時）。打球のフェア / ファウルを決めたとき（野手のタッチが決定を置き換えたときも、もう 1 行） | `decision`（`fair` / `foul`）、`basis`（`landing` 塁より先の落下 / `bag` 一・三塁ベース / `pass` 塁の通過 / `settle` 静止 / `earlyFoul` / `fence` フェンス等 / `touch` 野手のタッチ / `timeout`）、`x` `y` `z`（決めた点）、`t`、`pitcher`、`pitch`。[フェア/ファウルマーカー](fair-foul-markers.md)と突き合わせる。場外とノーバウンド捕球は `umpire.ruling` |
| `umpire.fact` | 2026-12-29 追加（常時）。打者から届いた接触・場外（`ball.factRecv`）で、審判側のボールが出していた判定か場外が変わったとき | `kind`（1 接地 / 2 フェンス等 / 10 + 場外の種類）、`decisionBefore` `decision`（0 未定 / フェア / ファウル）、`exitBefore` `exit`、`pitcher`、`pitch`。[打球の一致](batted-ball-agreement.md) |
| `events.accept`（`BaseTouchEnter` / `BaseTouchExit`） | 受け付けた触塁・離塁のすべて | `source`（プレイヤー）、`base`、`t`（事象の時刻）、`play`、`seq`。触塁の順序をログから復元できる |
| `umpire.timeout` | 待ち時間切れで判断を打ち切ったとき | 何を待っていたか（投球結果、打球の確定、着地…）、経過時間 |

`umpire.review` は廃止した（2026-12-12、issue #24。Review の仕組みそのものを撤去）。代わりに `umpire.default` / `umpire.dropped` を見る。拒否された判定は `umpire.dropped` の `note` が `RulingRefused` で、`player`（対象）、`ruling`（判定コード）、`t`（判定の時刻）、`reason`（`Contradiction`）を持つ。

### 3.6 判定材料のイベント（`events`）

| ev | いつ | 内容 |
|---|---|---|
| `events.record` | 送り手（自分の EventCollector に記録したとき） | 種類（投球結果、塁の接触、タッチ）、対象、時刻 |
| `events.accept` / `events.reject` | 受け手（MatchEventReceiver） | 種類、送り手、拒否理由（`NotBatter`、`NotParticipant`、`NotFielder`、`HoldTime` など） |

### 3.7 打者の投球結果（`pitch`、打者候補のクライアントだけ）

| ev | いつ | 内容 |
|---|---|---|
| `pitch.swing` | 打者側の計測終了時 | 投球ごとの判定、動作、時刻、欠測、音、MISS 通知。受理やカウント反映とは別に記録 |
| `pitch.traceEnd` | 詳細の出力完了または滞留による打ち切り | 保存フレーム数、出力数、欠落数と理由 |
| `umpire.ruling` | 所有者が自動裁定を実行した直後 | 投球キー、裁定コード、処理結果、実際の適用有無と前後の B/S/O |
| `pitch.report` | 投球結果を記録したとき | 投手、投球番号、フラグ名（ストライクゾーン、バウンド、スイング、コンタクト）、スイング測定値の要約 |
| `pitch.drop` | 記録しなかったとき | 理由（`NotBatter`、`NoCollector`、`CollectorRefused`、`NoLineage` など）。2026-12-09 から打者側は常に送り、打者かどうかは受け手が決める（`OtherBattersPlay` / `PlayWaitTimeout` / `NotLive` は廃止）。`pitch.report` には自分が見たライブ状態と打者（`live`、`batterUp`）を載せる |

今回、打者が送らなかったのか、受け手が拒否したのかを区別できなかった問題は、`pitch.drop` と
`events.reject` で解消する。

#### スイング詳細の読み方

試合とメイン球場の練習で、打者側だけがリリースから判定終了まで記録する。接触で裁定を先に進めたときは
動作が終わるまで追跡できる。投球のない素振りでは詳細を記録しない。バットと両手の姿勢はネットワークに送らない。

```powershell
python Tools/VVBC.Toolchain/Diagnostics/swing_trace.py output_log_1.txt output_log_2.txt > events.jsonl
python Tools/VVBC.Toolchain/Diagnostics/swing_trace.py --frames output_log_1.txt > poses.jsonl
```

出力は 1 行 1 件の JSON。ファイルごとに `session.start` で区切り、`obs / id / pitcher / pitch` で
要約、詳細、終了を束ねる。`complete=false` は出力欠落や重複、終了行がない場合を含む。
`valid` の欠測と区別する。端末間では球場、試合番号、練習区分、投手、投球番号、`releaseSt`、
プレーの順に照合する。時刻差は `ServerTimeRules.Delta` に従う。異なる端末の行番号や `id` は照合に使わない。

`pitch.swing` の `swing` は空振りの計測値。`flags` はゾーン内 1、先に接地 2、スイング 4、接触 8、
未通過 16、不明 32 の和。接触で 4 と 8 が立つ場合がある。`miss` はパネルの予約、`sounds` はローカルでの再生要求数。
`releaseSt` は投球のサーバー時刻、`viewSt` は打者に投球が現れたサーバー時刻。各 `Us` は表示開始からの
マイクロ秒で、未観測は −1。`rules=2`（2026-12-19 から）の時刻と角度条件は [判定仕様](automatic-umpire.md#swing) 参照。
`rules=2` では `finishUs` は深い振り込みの時刻、`offer` は通過時にバットがプレート上にあったか（1 ならスイング）。
受付は表示開始からなので `openUs` と `before` は出さない（`rules=1` の行にはある）。
`plateOrigin / zoneOrigin / zone / samplePoint` は 0.1 mm 単位。ゾーンの幅、下端、上端は順に `zone` に入る。
`forward` の各成分は 10 万倍。`plateSize` は幅と奥行き、`bat` は実効長、打撃部の両端、芯の比率、実スケール。
長さは m。`passFrame` は通過を検出した行の 0 始まりの番号で、推定時には直前の行も確認する。
`skippedPoses` はこの投球の計測中に、ピックアップの位置が更新されていないとして接触履歴から外したバット姿勢の数
（[Bat Contact](bat-contact.md) 参照。スイング詳細の行には残る）。

`hit` はこの投球で確定した接触（なければ `null`）。`us` は接触時刻（表示開始からの µs）、`speed` は芯の速さ（m/s）、
`angular` はバットの角速度（°/s）、`raw` は Cap 前のパワー、`cap` は手の動きによる上限。`cap` が 1 未満のとき
`capReason` に理由（`oneHand` 片手、`wrist` 手首、`push` 押し出し、`spike` トラッキングの跳び）を書き、上限なしは
`none`。`capped` は `cap` が `raw` より小さく実際に下げた場合 1。`bunt`、`buntCap`、`pulled` はバント、`final` は
最終パワー、`quality` はコンタクトクオリティー、`nx / ny` は接触位置の正規化座標、`band` は Contact Range の弱い帯の割合、
`tauMs` は Timing Tolerance の許容時間で成立した接触のずれ（ms、正は早振り、負は振り遅れ、面を横切る点での接触は 0）、
`hands` は保持していた手（左 1、右 2）、`extrapolated` は外挿した履歴（バット 1、ボール 2）。打球は `exitKmh`（初速 km/h）、
`launchDeg`（打ち出し角）、`exit`（ワールドの速度、0.01 m/s）、`spinRpm`。

詳細は `[VVBC-TLM]` の `fmt=2, comp=batting, metric=swingTrace, sv=1, src=local`。
`st` は投球の表示開始時刻、`rt` は書き出した時刻。`part` と `firstFrame` は 0 始まり。
1 球 640 行の固定バッファを 3 枠使い、次球の計測中、振り込み中、60 ms 超のフレームを避けて、
判定後のフレームごとに最大 4 行分を 1 レコードにまとめる。容量超過は要約の `dropped`、
未出力のまま枠を再利用した場合は終了行の `Backlog` で区別できる。

| フレーム列 | 内容 |
|---|---|
| 0〜4 | Unity フレーム番号、リリース表示からの µs、有効ビット（Bat 1、左手 2、右手 4）、握り（状態×100＋下手×10＋上手、未保持 0、解決待ち −1）、履歴世代 |
| 5〜9 | 状態（待機 0、構え 1、振り込み 2、深い振り込み 3、完了 4）、通過（なし 0、実測 1、前後の実測から推定 2）、動作連番、理由（通常 0、チェック 1、切断 2、本塁外 3、根拠不足 4、成立 5）、打席の符号 |
| 10〜13 | 観測点のビット（A 1、M 2、S 4、P 8、D 16、Q 32）、実効長（0.1 mm）、音の累計、前回間隔（µs） |
| 14〜16 | 水平角（0.01°）、芯の投手方向位置（0.1 mm）、最大角からの戻り（0.01°） |
| 17〜19 | バット根元、左手、右手。各列はワールド位置 xyz（0.1 mm）と回転 xyzw（10 万倍）。欠測は `null` |

#### 手動操作と自動裁定を照合する

`match.request` と `match.result` は入力側と適用側それぞれが見た投球候補を残す。
`cmd`、要求者、世代、連番、プレーと状態版で照合する。連番のない補正は理由と時刻も確認する。
`match.correction` の `before / after` は表示中の B/S/O、塁上の選手、打者、得点、打順、対象投手の球数。
`fields` は `[MatchRules の添字, 変更前, 変更後]` の配列。練習での `committedBefore` は編集直前の
確定見込みの B/S/O と一〜三塁。`op=4` はカウント編集で、項目 `a` を値 `b` に変更する。
ボールを減らしてストライクを増やした場合は 2 件の記録を残す。

`link=inferred` は同じ試合・練習区分で直前に観測した投球。`ambiguous` は打者、権限世代、直前の
自動裁定のいずれかが競合する場合。`unlinked` は候補がない場合。入力側と適用側の候補が異なる場合も
確定扱いにしない。`autoCode / autoSt` と `umpire.ruling` を照合し、`applied=1` の行で実際の反映を確認する。
訂正だけからスイングの誤検出とは断定できない。

### 3.8 ボール（`ball`）

既存の `BallNetwork[diag]` は送受信ごとに出るので詳しすぎる。判定に関わる決定だけを常時出す行にする。

| ev | いつ | 内容 |
|---|---|---|
| `ball.hit` | 打者が打球を出したとき、受け取ったとき | 投球、打者、接触位置 |
| `ball.catch` | 投球を捕った、受け取ったとき | 投球、捕手、捕球位置（本塁からの距離） |
| `ball.conflict` | 打球と捕球が競合したとき（打球に譲る / 捕球を無視 / 打球を拒否） | どちらを採用し、なぜか |
| `ball.ownerView` | 実装済み（2026-12-11、Ball の `networkDiagnostics` が有効なときだけ）。他クライアントが 10 秒ごとに送る「自分が見ている Owner と最新 sequence」を受け取り、自分の認識と食い違ったとき（warning） | `finding`（`split`: Owner の認識が違う / `behind`: 相手のほうが新しい sequence を見ていて、こちらは 3 秒以上受信がなく、さらに 3 秒後に見直してもその sequence が届いていない（#59: 相手は送信直前の sequence を申告するので、申告が先に届くだけの場合は記録しない））、ボール名、自分の `owner` と `seen`、相手 `by` の `byOwner` と `bySeen`、受理状態、最後の受信からの秒数。移転直後の 1 行は移転の途中でも出る。繰り返し出るなら所有権認識の分裂（[ball network](ball-network-prototype.md#diagnostics)） |
| `ball.recall` | 実装済み（2026-12-18、常時）。ほかのプレイヤーがボールを Recall（審判の Ball to P、マウンドの Recall Ball）したと知らされたクライアント（`RecallOwner` の受信時） | ボール名、`by`（Recall したプレイヤー）、`ownerBefore`（受信時点で自分が見ていた Owner。`by` と違えば自分の Owner 認識を `by` に向け直した）、`dropped`（自分の未送信の操作や保持を捨てたか）、受理状態。所有権認識の分裂（#60）からの手動復旧の記録（[ball network](ball-network-prototype.md#diagnostics)） |
| `ball.ownerStall` | 実装済み（2026-12-23、常時、warning）。自分がボールの Owner だと認識していて送信を要求したのに、1 秒後も `OnPreSerialization` が来ていないとき（通常は最大 0.21 秒、分裂時は約 2 秒以上） | ボール名、`owner`、`seq`、`kind`（受理状態）、`lastOther`（最後に Owner と見た他プレイヤー）、`recent`（他プレイヤーへの移転を知ってから 0.15 秒以内に送信を要求したか）、`cause`（最後の他プレイヤーへの移転より後に、自分がボールを要求した経路。`pending` / `pendingDelayed` / `check` / `reassert`、VRCPickup や Recall などは `none`）。所有権認識の分裂（#60）の候補を示すだけで、混雑でも出る（[ball network](ball-network-prototype.md#diagnostics)） |

### 3.9 打席（`batterbox`、全クライアント）

| ev | いつ | 内容 |
|---|---|---|
| `batterbox.occupant` | 本球場の打席の占有者、または誤打者の判定が変わったとき | 占有者、そのチーム（未登録は負）、期待する打者、誤打者か、試合中か、ゾーン表示（0 なし / 1 TIME / 2 STANDBY） |
| `batterbox.block` | 自分のバット使用の制限が変わったとき | `blocked`（試合中で攻撃側でない） |

### 3.10 ネットワーク混雑（`net`、送信するクライアントだけ）

`Networking.IsClogged` が真のときの MatchManager の同期送信を記録する（2026-12-09 追加、
[同期グループ](match-state.md#sync-groups-and-send-priority)）。混雑していない送信は出さない。

| ev | いつ | 内容 |
|---|---|---|
| `net.clogged` | 混雑中に送信したとき、送信を保留したとき、保留していた送信を出したとき | `obj`（送信したオブジェクト: `match` / `practice` / `receiver` / `log`）、`action`（`send` 即時送信を混雑中に出した / `defer` 遅延送信を保留した / `sent` 保留後に送った）、`waited`（保留した秒数、`sent` のとき）、`play`（現在のプレー id） |

`defer` は保留が続く間 1 回だけ出す（0.25 秒ごとの再確認では出さない）。

`net.clogged` は MatchManager の送信の瞬間しか見ない。つまりの始まり・終わり・続いた時間と、その時点の
直前 1 秒・10 秒の送信量（GameObject 別の上位）は、プロファイル出力の `[VVBC-PROF] type=CLOG` 行に出る
（`VVBC_PROFILING`、[実機プロファイリング](runtime-profiling.md#ネットワークのつまりclog)、Issue #39）。

### 3.11 自動ノック（`knock`、全クライアント）

2026-12-19 追加（常時）。ノックの Owner 以外でノッカーの表示・スイング・打球音が出ない件の調査用
（[自動ノック](automatic-knock.md#network)）。同期状態が届いたか、届いたときに何をしたかを全クライアントで記録する。
Owner と Owner 以外のログを `shot` と `st` で突き合わせて読む。どの行にも `owner`（そのクライアントが見ている
Owner の playerId）が入る。

| ev | いつ | 内容 |
|---|---|---|
| `knock.start` | Start | `owner`、`shown`、`model`（ノッカーの activeSelf: 1 / 0、未設定は -1）、`animator`（設定の有無）、`swingState`、`sound`（`playHitSound`） |
| `knock.owner` | `OnOwnershipTransferred` | `to`（通知された新 Owner）、`mine`、`stateKnown`、`awaiting`（同期状態待ちだったか）、`ops`（未適用の操作数）、`applied`（再生中の shot） |
| `knock.request` | Owner 以外の操作 | `action`（`SetOwner` 同期状態ありで所有権を取る / `AskState` 再送を頼む / `Waiting` 依頼中 / `AskAgain` 再依頼 / `GiveUp` 3 回で諦めて操作を捨てる）、`ops`、`asks` |
| `knock.resend` | Owner が `ResendState` を受けたとき | `by`（依頼したプレイヤー）、`result`（`Sent` / `NotOwner` / `NoState`） |
| `knock.send` | `OnPostSerialization`（送ったクライアント） | `success`、`bytes`、`shown`、`running`、`shot`、`launchIn`（打ち出しまでの秒数）、`cancelled`、`commit`（この送信で予約を確定したか）、`retries` |
| `knock.state` | `OnDeserialization`（受け取ったクライアント） | `first`（初めての同期状態か）、`shown`、`running`、`shot`、`launchIn`（負なら打ち出し時刻を過ぎて届いた）、`cancelled`、`accepted`（新しい shot として受け取ったか）、`applied` |
| `knock.display` | ノッカーの表示を反映した後、`shown` か activeSelf が前回の行から変わったときだけ | `shown`、`model`、`inHierarchy`（親を含めて表示されているか）、`pos`（ノッカーの位置） |
| `knock.swing` | スイングの予定時刻 | `shot`、`result`（`Played` / `TooLate` 遅れが `swingSeconds` 以上 / `AnimatorInactive` Animator が無効）、`late`（スイング開始からの遅れ秒）、`animatorActive`、`model` |
| `knock.launch` | 打ち出しの予定時刻 | `shot`、`result`（`Local` 自分で打ち出した / `TooLate` `maximumLocalLaunchLateness` 超え。Ball の Hit スナップショットで表示される / `BallRefused`）、`sound`（`Played` / `Off` / `NotLaunched` 自分で打ち出していない / `TooLate` Ball の `maximumHitAudioAge` 超え）、`late` |

1 球あたり Owner 以外で 3〜4 行（state、swing、launch、表示が変わったときだけ display）、Owner で 4〜5 行
（send を含む）。

### 3.12 フェア/ファウルマーカー（`marker`、全クライアント）

2026-12-19 追加（常時）。メインフィールドの打球の落下点・一三塁線通過点・捕球位置
（[フェア/ファウルマーカー](fair-foul-markers.md)）。各クライアントが自分のボールで見た点（`marker.local`）と
打者から届いた点（`marker.recv`）を突き合わせれば、クライアント間の打球のずれが測れる（issue #64）。
どの行にも打球の `pitcher`、`pitch`（ノックは 0）、`hitBy`（打者 = Hit の送信者）、`hitT`（Hit の時刻。未確定は 0）が入る。

| ev | いつ | 内容 |
|---|---|---|
| `marker.physics` | Start と、打球の開始時に `Time.fixedDeltaTime` が前回の行から変わったとき | `dt`（小数 6 桁） |
| `marker.local` | 自分のボールの最初の接地・フェンス接触、一三塁線の最初の通過 | `kind`（`landing` / `fence` / `crossing`）、`x` `y` `z`、`t`（サーバー時刻）、`ft`（自分の打球開始からの秒数）、`dt` |
| `marker.send` | 打者が点を送ったとき | `kind`、`x` `y` `z`、`t` |
| `marker.recv` | 点が届いたとき | `by`、`kind`、`x` `y` `z`、`t`、`result`（`shown` / `waiting` Hit 未着 / `stale` 別の打球） |
| `marker.catch` | 打球の最初の捕球（Possession） | `holder`、`publisher`、`x` `y` `z`、`t` |
| `marker.hide` | 落下点が捕球で消えた、または通過点が捕球より後だったとき | `kind`、`gap`（捕球の時刻 − 点の時刻） |
| `marker.drop` | 次の投球までに送れなかった点を捨てたとき | `kinds` |

打球の一致（[設計](batted-ball-agreement.md)、`comp` は `ball`）。打者のボールの最初の接触と場外を全員に送り、
違う結果になったボールを合わせる。

| ev | いつ | 主な項目 |
|---|---|---|
| `ball.factSend` / `ball.factRecv` | 打者が送ったとき / 届いたとき | `hitBy`、`hitT`、`kind`（1 接地 / 2 フェンス等 / 10 + 場外の種類）、`x` `y` `z`、`t` |
| `ball.factAlign` | 自分のボールを打者の状態に合わせたとき（まれなはず） | 同上と `gap`（自分の接触点との距離 m、-1 は自分の接触なし） |

1 打球あたり各クライアント 2〜5 行、打者は送信の 2 行が加わる。

### 3.13 AI 野手（`ai`、AI Director のホストだけ）

2026-12-27 追加（常時、issue #113）。打球を誰が捕りに行くかの判断
（[AI 野手](ai-fielders.md#flies-where-to-wait-and-when-to-leave-one-to-a-player-2026-12-27)）。

| ev | いつ | 内容 |
|---|---|---|
| `ai.chase` | 打球ごとの最初の判断と、人に譲ったフライを AI が引き継いだとき | `why`（`hit` 最初の判断 / `takeover` 引き継ぎ）、`serial`（打球の番号。同じ打球の 2 行を結ぶ）、`role` と `by`（捕りに行く AI の守備位置の番号と ID。人に任せたときは -1 と 0）、`yield` と `yieldTo`（フライを譲った人の守備位置の番号と ID。譲っていなければ -1 と 0）、`x` `z` `h`（目標の位置と、そこでの打球の地面からの高さ）、`in`（打球がそこに来るまでの秒数）、`ground`（接地後か）。守備側に人がいれば、目標に最も近い人の `player`（ID）、`dist`（目標までの距離）、`spare`（走力の計算による余裕の秒数。負は間に合わない） |

守備位置の番号は 0 から順に P、C、1B、2B、3B、SS、LF、CF、RF。1 打球あたり 1 行、引き継ぎがあれば 2 行。

## 4. 出力量の見積もり

| 場面 | 1 クライアントあたりの行数 |
|---|---|
| 1 球（MatchManager の所有者） | 約 5〜10 行（投球、結果、判定、イベント） |
| 1 球（打者・捕手） | 約 2〜4 行 |
| 1 球（その他） | 0〜2 行 |
| 1 プレー | 約 20 行 |

1 行は 200〜400 バイト程度で、2 時間のテストでも数千行に収まる見込み。今回のログ全体（約 88,000 行）よりはるかに
少ない。文字列の連結は Udon では重いので、出力は事象のときだけにし、実装時に該当する Behaviour の
Performance Budget で確認する。

## 5. 有効化

**常時出力する**（2026-12-09 決定）。一般プレイヤーが設定を変えなくても実機テストで記録が残る。量は §4 のとおり
少ない。メニューの設定は設けない。

## 6. 段階

1. **第 1 段階**（今回の分からなかった点を解消する分）: `session`、`authority`、`match`（要求・結果・
   ライブ採否）、`roster.snapshot`、`pitch`、`events.reject`、`umpire.pitch` の読み飛ばし理由、
   `umpire.review` の読みやすい引数。
2. **第 2 段階**: `umpire.ruling` と `umpire.timeout`、`events.accept`、`ball`。
3. **第 3 段階**: 抽出・突き合わせスクリプト（複数人のログを `st` と `req` で並べ、プレーごとの時系列にする）。
   テレメトリの抽出スクリプトと共通化する。

審判権限の作り直し（[umpire-authority.md](umpire-authority.md)）を実装するときは、`authority` 分類を同時に入れる。

### 第 1 段階の実装（2026-12-09）

| 分類 | 出す Behaviour | 実装した ev |
|---|---|---|
| `session` | `ProductionMatchOperatorAuthorityBehaviour`（MatchManager、全クライアント） | `session.start`（ID、名前、マスター、VVBC_PROFILING、人数、MatchManager の所有者。ビルドラベルと球場識別子は実行時に持たないので未出力）、`session.player`（入室・退室）、`session.owner`（MatchManager） |
| `authority` | 同上 | `authority.claim`、`authority.changed`（理由 initial / claim / leave）、`authority.generation` |
| `match` | `MatchControllerBehaviour`（`MatchControllerBehaviour.Log.cs`） | `match.request`、`match.result`（編集を含む）、`match.live`（所有者: start / startCancelled、他: adopted / rejected と違反コード / ended）、`match.ruling`（適用されなかった判定）、`match.commit` |
| `roster` | 同上（ライブ開始時に取った表） | `roster.snapshot`（守備位置の表 `roles` はチーム × `roleCount`、打順 `order`） |
| `pitch` | `UmpirePitchReporterBehaviour` | `pitch.report`、`pitch.drop`（NotLive、NotBatterUp、NoLineage、OtherBattersPlay、PlayWaitTimeout、NoCollector、CollectorFull）。NotLive / NotBatterUp は打席に立っている人のクライアントだけ |
| `events` | `MatchEventReceiverBehaviour` | `events.reject`（全種類）、`events.accept`（投球結果だけ） |
| `umpire` | `UmpireEngineBehaviour` | `umpire.pitch`（handle、skip: NotDefenseP / BeforePlay）、`umpire.default` / `umpire.dropped`（`umpire.review` は廃止。投球系は `pitcher` と `pitch`、走者系は `player` と `arg`） |

どの Behaviour も、ログは `Start` の後だけ出す（Udon は他のイベントより先に `Start` を実行する）。`Start` を呼ばない
T# テストでは時計を読まない。`Time.time` などテストで扱えない呼び出しを、ログのためにテスト対象の経路へ入れない。

## 7. 既存ログの整理

| 既存 | 扱い（2026-12-09 決定） |
|---|---|
| `[VVBC Umpire] review:` | 廃止（`umpire.default` / `umpire.dropped` に置き換え） |
| `[VVBC Locomotion] sample` など（今回約 9,000 行） | 初期値をオフにする（移動の調整用の診断なので） |
| `BallNetwork[diag]`、`PitchSync[diag]`、`FlightDiag`（今回約 7,000 行） | 変更しない（Inspector のスイッチのまま） |
| `[VVBC-PROF]` | 変更なし（[runtime-profiling.md](runtime-profiling.md)） |

## 8. 検証（実装時）

- 整形関数は純粋な static 関数にし、T# テストで出力文字列を確認する（JSON として正しいこと、
  名前の変換、エスケープ）。
- 拒否・無視の経路ごとに、ログが 1 行出ることを確認するテストを置く（拒否理由の名前を返す関数を分けて
  テストする）。
- ClientSim で、ライブ開始の拒否、打者以外からの投球結果、P 以外の投球、審判の交代を起こし、
  期待するログ行が出ることを確認する。
- 変更した Behaviour の Performance Budget。

## 9. 関連する別課題（本設計の範囲外）

ログの調査で見つかったが、ログ出力とは別に直す必要がある問題。

- 解消済み（2026-12-09）: `Missed base` の誤検出（打者走者が 1 塁到達前に本塁の判定範囲に入ると、得点の
  踏み忘れとして review されていた）。Missed base の review 自体を廃止し、打者走者の本塁接触は読まない
  （automatic-umpire.md の Advance and runs）。
- MatchManager の同期量: 7 個の Manual 同期 Behaviour が 1 回 10,168 バイトでまとめて送られ、ピーク 17 KB/s
  （設計書の見積もりは約 3.5〜3.7 KB）。
- 黙って拒否・無視される操作を、ログだけでなく画面でも知らせること（審判コンソールの結果表示など）。

## 10. 決定事項（2026-12-09）

1. 有効化: 常時出力（§5）。
2. 既存の高頻度診断: Locomotion の sample は初期値オフ。BallNetwork、PitchSync、FlightDiag は変更しない（§7）。
3. 第 1 段階の範囲: §6 のとおり。
