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
3. **毎フレームや一定間隔のログは増やさない。** 出すのは事象が起きたときだけにする。既存の高頻度の診断
   （`FlightDiag`、`BallNetwork[diag]`、`PitchSync[diag]`、`[VVBC Locomotion] sample`）は対象外で、
   既存のスイッチのまま（§7）。
4. **コードの数値ではなく名前で出す**（`RejectedNotBatter` → `"NotBatter"`、base 4 → `"home"`）。
5. ログはローカル出力のみで、同期量は増えない。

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
| `authority.changed` | 全クライアント（所有者が変わったと分かったとき） | 旧 → 新の審判（ID と名前）、理由（初期 / 取得 / 退室）、世代 |
| `authority.refused` | 世代違いや所有者でないことで操作を拒否した受け手 | 要求番号、送り手、送り手の世代と受け手の世代 |

### 3.3 試合の進行（`match`）

| ev | いつ | 内容 |
|---|---|---|
| `match.request` | 要求側（モード切替、ライブ開始、TIME、判定入力、補正、初期化） | 要求番号、種類、引数 |
| `match.result` | 決めた側（MatchManager の所有者） | 要求番号、送り手、`Applied` か拒否理由（`RejectedRoster`、`RejectedAttention` など）、残っている注意フラグ |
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
| `umpire.tag` | タッグを 1 件判定するごと（issue #32） | `play`、`fielder`、`runner`、`t`（判定に使った時刻。既定はタッグの実際の時刻）、`raw`（タッグの実際の時刻）、`delay_ms`（野手のクライアントが測った走者の表示の遅れ。0 以下は未計測）、`near`（直近の `touch` / `leave`）と `base`、`gap`（その触塁・離塁とタッグの時間差。負はタッグより前）、`ruling`（判定コード。0 は判定なし）、`result`（`out` / `safe`） |
| `umpire.passing` | 前の走者を追い越す位置の触塁を無視したとき（アウトにはしない。手動判定の根拠にする） | `runner`、`from`（いまの塁）、`touched`（触れた塁）、`ahead`（前の走者）、`aheadBase`、`play`、`t` |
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
| `pitch.report` | 投球結果を記録したとき | 投手、投球番号、フラグ名（ストライクゾーン、バウンド、スイング、コンタクト）、スイング測定値の要約 |
| `pitch.drop` | 記録しなかったとき | 理由（`NotBatter`、`NoCollector`、`CollectorRefused`、`NoLineage` など）。2026-12-09 から打者側は常に送り、打者かどうかは受け手が決める（`OtherBattersPlay` / `PlayWaitTimeout` / `NotLive` は廃止）。`pitch.report` には自分が見たライブ状態と打者（`live`、`batterUp`）を載せる |

今回、打者が送らなかったのか、受け手が拒否したのかを区別できなかった問題は、`pitch.drop` と
`events.reject` で解消する。

### 3.8 ボール（`ball`）

既存の `BallNetwork[diag]` は送受信ごとに出るので詳しすぎる。判定に関わる決定だけを常時出す行にする。

| ev | いつ | 内容 |
|---|---|---|
| `ball.hit` | 打者が打球を出したとき、受け取ったとき | 投球、打者、接触位置 |
| `ball.catch` | 投球を捕った、受け取ったとき | 投球、捕手、捕球位置（本塁からの距離） |
| `ball.conflict` | 打球と捕球が競合したとき（打球に譲る / 捕球を無視 / 打球を拒否） | どちらを採用し、なぜか |
| `ball.ownerView` | 実装済み（2026-12-11、Ball の `networkDiagnostics` が有効なときだけ）。他クライアントが 10 秒ごとに送る「自分が見ている Owner と最新 sequence」を受け取り、自分の認識と食い違ったとき（warning） | `finding`（`split`: Owner の認識が違う / `behind`: 相手のほうが新しい sequence を見ていて、こちらは 3 秒以上受信がない）、ボール名、自分の `owner` と `seen`、相手 `by` の `byOwner` と `bySeen`、受理状態、最後の受信からの秒数。移転直後の 1 行は移転の途中でも出る。繰り返し出るなら所有権認識の分裂（[ball network](ball-network-prototype.md#diagnostics)） |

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
