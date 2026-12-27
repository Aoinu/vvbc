# プレー記録の収集

**状態: 2026-12-27 承認、実装済み（段階 1〜3）。実機は未確認。** issue #101。#67（振ってもスイングなし）と #100（ほかの人に
自動ノックが見えない）を、本人のログをもらわずに調べられるようにする。

[診断ログ](diagnostic-logging.md) は各自の端末の `output_log` にだけ残る。本人がログを送れないと原因を
追えない。審判が訂正したとき、または手動で求めたときに、対象のプレー 1 回分の記録を本人の端末から審判の
端末へ送り、審判の `output_log` に書く。

## 1. 決定済みの条件（2026-12-27）

| 項目 | 決定 |
|---|---|
| 形式 | バイナリ |
| 範囲 | 直近プレーの 1 回分。複数球をまとめて送らない |
| 自動収集 | 審判の手動訂正時 |
| 手動収集 | メニューの Debug カテゴリ |
| 要求できる人 | 審判権限を持つ人だけ。受け取る側でも確認する |
| 告知 | 診断データを送る場合があることをメニューに常時表示 |
| プレイヤー名 | 送らない。番号（player ID）だけ |
| 生存確認 | `UmpirePitchReporterBehaviour` だけを投球ごと |

判定には使わない。記録や送信に失敗しても、判定、同期、演出は変わらない。

## 2. 構成

```text
VVBCPlayerObjectTemplate
└── PlayRecord (PlayRecordBehaviour)      1 人に 1 個、同期変数なし（NoVariableSync）
VVBC Main Menu … Debug / Record ページ     Logic/Record (RecordPageBehaviour)
```

| 要素 | 責務 |
|---|---|
| `PlayRecordBehaviour`（`Runtime/`） | 本体: 参照の解決、投球の候補、生存確認。`.Answer.cs`: 要求の受付、符号化と送信。`.Collect.cs`: 審判の端末での収集とログ出力 |
| `PlayRecordRules` | 形式の定数と計算（詰め込み、姿勢の符号化、対象の投球、送るフレームの範囲） |
| `UmpirePitchReporterBehaviour` | スイングのフレーム記録を 3 球 → 4 球（計測中 1 ＋確定済み 3）にし、配列を public で共有する。見出しは `.Record.cs` の `WriteHead` |
| Ball、AutomaticKnock | 自分の事象の輪を持ち、1 件ずつ書き込む（§3.2。種類は `PlayRecordEvents`） |
| `MatchControllerBehaviour` | 審判の端末で、訂正が反映されたことを知らせる（`correctionListener`、`correctionPressedAt`） |
| `Tools/VVBC.Toolchain/Diagnostics/play_record.py` | 審判の `output_log` から JSON Lines に戻す |

テンプレートへの子と Main Menu のページは、メニュー `VVBC/Menu/Add Play Record To Player Object Template` と
`VVBC/Menu/Add Record Page To Main Menu` で作る（どちらも、すでにあれば何もしない）。

**符号化をスイング判定から分ける理由**: #98 では `UmpirePitchReporterBehaviour` 自体が例外で止まった。止まった
Behaviour はイベントに応答しないが、public 変数は外から読める。別の Behaviour が配列を読んで送れば、止まった
直前の球の記録も集められる。

**宛先**: VRChat のイベントは特定の 1 人を指定できず、全員、自分以外、オブジェクトの所有者、自分のどれかに送る。
PlayerObject の所有者はその本人で変わらないので、相手の `PlayRecord` の所有者あてに送れば、要求も返信も
1 人だけに届く。ほかの参加者の受信量は増えない。

## 3. 記録する内容

### 3.1 スイング（打者の端末だけ）

いまの `swingTrace` と `pitch.swing` の値をそのまま使う。新しい計測はしない。

| 部分 | 1 件の大きさ | 内容 |
|---|---:|---|
| 見出し | 360 B（90 語） | `pitch.swing` の項目（投球の識別、各時刻、判定、理由、ゾーン、バット寸法、接触） |
| フレーム | 52 B（13 語） | 時刻、フレーム番号、状態・有効ビット・理由・握り、改訂番号・スイング番号、前方位置・角度・戻り、バットと両手の姿勢 3 × 12 B（位置 0.2 mm 単位 6 B、回転 smallest-three 6 B） |

int 単位（語）で詰める。値の並びの正は `UmpirePitchReporterBehaviour.Record.cs`（見出し）と
`PlayRecordBehaviour.Answer.cs`（フレーム、事象）で、復元ツールの `HEAD` はこれに合わせる。並びを変えたら
`PlayRecordRules.Format` を上げる。語数の食い違いは `test_play_record.py` が検出する。

位置はプレート中心からの差で、±6.5 m に収まらない姿勢は無効にする。90 fps の 1 秒で約 4.7 KB。1 球は最大
300 フレーム（約 16 KB）とし、超えた分は通過時刻から遠い順に捨てる。元の行数と先頭の行番号も送る。

符号化は要求されたときだけ、1 フレームに 4 行ずつ行う。要求がなければ、増えるのはリリース時と確定時に見出しの値を
配列へ写す処理だけになる。見出しはリリース時に分かる分を先に書くので、判定の途中で止まった球でも、確定前の
行（最大で直前のフレームまで）と投球の識別は残る。

### 3.2 事象（全員の端末）

端末ごとに見え方が違うこと自体が手がかりになるので、各自が見た事象を 64 件の輪に残す。輪は Ball、AutomaticKnock、
PlayRecord がそれぞれ自分の分を持つ（書き込みを自分の配列への代入だけにし、別の Behaviour のメソッドを呼ばないため。
[T# performance tips](tsharp-performance.md)）。送るときは 1 件 24 B（6 語）。

| 種類（復元後の `kind`） | 書く場所 | 付ける値 |
|---|---|---|
| `machinePitch` `handPitch` `hit` `throw` `possession` `stage` | Ball が確定した状態を採用したとき（送った本人も受け手も） | 行為者、連番、初速（0.1 m/s）または持ち方と捕球の種類、事象のサーバー時刻からの遅れ |
| `pitchShown` | その端末で投球が見え始めたとき | 投手、投球番号、球速 |
| `ground` | その打球・投球の最初の接地 | 位置 |
| `localHit` `lateHit` | 自分の打球を送ったとき、遅れて届いた打球を退けたとき | 打者、連番、初速 |
| `localCatch` `catchWithdrawn` | 自分（または自分が動かす AI）が捕ったとき、打球のために捕球を取り消したとき | 捕球者、連番、取り消した件数 |
| `knockState` `knockSwing` `knockLaunch` `knockDisplay` `knockSend` `knockOwner` | 自動ノックの状態の受信、スイング、打球、表示、送信の結果、所有者の交代 | 打席番号、状態のビット、結果（`played` / `late` / `inactive` / `refused`） |
| `clogged` `judgeStopped` | 送信の詰まり、判定役の停止 | 投球番号 |

共通の値は種類、サーバー時刻、位置（1 cm 単位）。事象の輪はローカル時刻で書き、送るときにサーバー時刻へ直す。
送信の詰まり（`IsClogged`）は常時は見ず、投球時と送信時だけ確かめる。

## 4. 収集の流れ

1. **対象を決める。** 審判の端末は、投球の候補（投手、番号、打者）を直近 4 球分持つ。訂正が反映されたら、
   ボタンを押した時刻より 1.5 秒以上前にリリースされた最新の投球を対象にする。次の投球の直後に訂正しても、
   前の球が選ばれる。同じ投球への訂正が続いても要求は 1 回だけ。
   引き金は、得点、安打・失策・四球、カウント、打順位置、走者、投球数の修正と、審判の裁定。試合のリセット、回の選択、
   モードの変更、AI の担当、PLAY / TIME では集めない（`MatchEditRules.CorrectsPlay`）。
2. **要求する。** 審判は 0.25 秒に 1 人ずつ、相手の `PlayRecord` に要求番号、投手、投球番号、事象の始まりの時刻を送る。
   収集中に来た次の訂正は 1 件だけ待ち、終わってから集める。

   | 相手 | 自動 | 手動 |
   |---|---|---|
   | その球の打者 | スイング＋事象 | スイング＋事象 |
   | 投手、捕手、MatchManager の所有者 | 事象 | 事象 |
   | ほかの全員 | — | 事象 |

   スイングを送るのは、その球の判定の記録を持っている端末（打者の端末だけが持つ）。事象は、自動ではその球の
   2 秒前から、手動では直近 60 秒（それより前の球なら、その球の 2 秒前）から送る。手動は、直近 3 分以内の投球が
   なければ事象だけを集める。
3. **受け付ける。** 受け手は、送り手が自分から見た現在の審判のときだけ応じる。1 人の要求は 5 秒に 1 回まで、
   送信中に届いた要求は断る。断ったことも返す。
4. **送る。** 900 B ずつ、0.5 秒ごとに送る（最大約 2 KB/s、最大 30 個）。`IsClogged` の間は待ち、要求から 55 秒で打ち切る。
   対象の球が残っていない場合は、スイングなしで事象だけを返す。
5. **書く。** 審判の端末は、自分が要求した番号で、相手本人から届いた分だけを受け取り、届くたびに 1 行書く。全部そろうか、
   最後の要求から 60 秒たったら終わりの行を書き、届かなかった相手と欠けを残す。

```text
[VVBC-REC] {"fmt":1,"ev":"request","obs":1,"req":12,"manual":0,"pitcher":3,"pitch":41,"fromMs":2067724960,"targets":[7,3,5,1]}
[VVBC-REC] {"fmt":1,"ev":"part","obs":1,"req":12,"from":7,"pitcher":3,"pitch":41,"part":0,"parts":6,"data":"<base64>"}
[VVBC-REC] {"fmt":1,"ev":"end","obs":1,"req":12,"targets":4,"complete":3,"missing":[[5,-1,0]]}
```

`missing` は `[player, 個数, 届いた個のビット]`。個数 −1 は返事なし、0 は断られた（3 番目は理由。1 送信中、2 前の要求から 5 秒以内）。
`data` は 32 bit 整数の並び（リトルエンディアン）。読むには次を使う。

```powershell
python Tools/VVBC.Toolchain/Diagnostics/play_record.py output_log.txt > records.jsonl
python Tools/VVBC.Toolchain/Diagnostics/play_record.py --frames output_log.txt > with-poses.jsonl
```

**通信量の見込み**: 自動収集 1 回で、打者が約 6 KB を約 3.5 秒、ほかの 3 人が各 1.6 KB 以下。実際の上限は約 8〜11 KB/s
（[帯域](udon-pitfall-hardening.md#b-m8-bandwidth-pass-line)）なので、打者は最大で約 2 割を使う。MatchManager の所有者は
もともと最大 10.7 KB/s を出すため、プレーが止まるまで（最大 30 秒）送信を待つ。

VRChat の制限（公式文書、2026-12-27 確認）: 1 イベントの引数は合計 16 KB、1,024 B を超えると内部で分割され、
その数だけ回数制限に数えられる。

## 5. 生存確認

`UmpirePitchReporterBehaviour` は、投球の通知を受けるたびにその番号を public 変数に書く。`PlayRecord` は投球の
0.5 秒後に番号を比べ、違えば止まったとみなす。毎フレームの処理はない。止まった球そのものではなく、次の投球で分かる。

- 本人の `output_log` に警告を 1 回書き、本人の Record ページにも出す。
- 審判の端末へ知らせ、Record ページに「SWING JUDGE STOPPED」と本人の表示名を出す（名前は審判の端末が ID から引く）。
- 自動では直さない。例外で止まった Behaviour は再開できないため、本人の入り直しが必要と表示する。

## 6. メニュー

Debug カテゴリに **Record** ページを FPS の隣に足す。だれでも開ける。

- 告知（常時）: `When an umpire corrects a call, recent swing and play data (player number, no name) may be sent to the umpire's log.`
- 審判だけ押せる **COLLECT LAST PLAY** ボタン。審判でない人には無効の表示と理由を出す。
- 直近の収集の状況（相手の人数、受信済み、欠け）と、生存確認の警告。

## 7. ほかの決まりとの関係

- [診断ログ](diagnostic-logging.md) の原則 5「ログはローカル出力のみで、同期量は増えない」の例外。
- 集めるのは上に挙げた項目だけ。任意のログ行、名前、アバター、音声は集めない。

## 8. 段階

| 段階 | 内容 | 対象の issue |
|---|---|---|
| 1 | `PlayRecord`、スイングの保持と送信、自動収集、生存確認、復元ツール | #67、#98 の再発 |
| 2 | 事象の輪（投球、捕球、接地、打球、競合） | #67、#69 |
| 3 | 自動ノックの事象、Record ページの手動収集 | #100 |

告知は段階 1 で入れる。送信が始まる前に表示されている必要があるため、Record ページの枠も段階 1 で作る。

## 9. 検証

- T# テスト: 符号化した値を復元した誤差（0.2 mm、0.01°以内）、対象の投球の選択、要求の拒否、欠けの報告、
  判定役が止まったときの検出、訂正の通知の条件、事象の輪。
- Python テスト: `Tools/VVBC.Toolchain/tests/test_play_record.py`（形式が T# 側と一致すること、復元、欠けと誤り）。
- ClientSim: `F10_S1/S2_PlayRecord_ByHand`、`F10_S1_PlayRecord_AfterACorrection`
  （[シミュレーション](clientsim-simulation.md)）。残った `[VVBC-REC]` 行を復元ツールで読む。
- 実機（未確認）: 訂正 1 回で記録が届くこと、送信中のボールの同期が遅れないこと。
