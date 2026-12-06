# ClientSim 自動審判シミュレーション

Unity 2022.3.22f1、Worlds SDK 3.10.6 同梱 ClientSim、TsukimiSharp 0.10.2 用の Editor テスト。開発プロジェクトで [ClientSim Net の VPM リポジトリ](https://vpm.logiccuteguy.com/index.json) を登録し、ロックされた 0.1.3 を復元する。テストは Assets/VirtualVenueBaseballComponents/Simulation/Editor にあり、org.vvbc.core の利用者には導入されない。

## 実行

Unity の VVBC → Simulation で All またはカテゴリ別メニューを選ぶ。各ケースは独立した Play Mode で実行する。ClientSim と ClientSim Net を有効にし、Play Mode 開始時にドメインとシーンをリロードする。

- **Ballpark**（Run All とカテゴリ別）：本番の `Assets/VirtualVenueBaseballComponents/Scene/Ballpark.unity` をそのまま Play する。ケースは読み込んだ直後のシーンから始め、前提状態はケース内で作る。操作はメニューの Logic Behaviour がボタンから受ける公開イベントを優先し、メニューに入口がない操作だけ本番 API と ScenarioPose で補う。対象はメインフィールド（`HomePlateSet/SharedRig`）で、ブルペンは今後追加する。
- **Legacy (Simulation Scene)**：Match サンプルと HomePlate プレハブから作る専用シーンの既存ケース。Run All には含めない。専用シーンは Create Simulation Scene で再生成できる。

Ballpark は未保存の変更がある間は実行を拒否する。各ケースの前後で `.unity` のハッシュを比べ、変わっていれば run ファイルの warnings に記録する。自動保存・自動復元はしない。起動待ち 120 秒とケース本体のタイムアウトは別に数える。ケース本体は既定 150 秒で、所要時間が大きく違うケースはメソッドの `[ScenarioSeconds(n)]` 属性で個別に指定する。clone で参照が切れる外部アセット（Shinano、Sounds、グローブなど）にテストは依存しない。外部アセットが出す無害な起動ログは、理由を添えて `BallparkTests.KnownLogs` に登録したものだけ失敗から除く。

### Ballpark のケース

ケースは機能の流れ（F）と同期の観点（S）の組み合わせで、名前は `F<流れ>_S<観点>_<内容>` とする。

| 流れ | 内容 |
|---|---|
| F0 | ワールド起動・インベントリ |
| F1 | マシン投手の打撃練習 |
| F2 | 打撃・打球 |
| F3 | オートノック |
| F4 | 守備（グローブ、捕球、送球、触塁、タッグ） |
| F5 | 正式試合（フィールドモード、ロースター、審判、BSO、表示） |
| F6 | ローカル設定が他のクライアントに漏れないこと |

同期の観点は優先度順に S1 クライアント間の一致、S2 遅延 100〜500 ms（300 ± 200 ms、欠落なし）、同時操作、途中参加と所有者の退出、欠落とする。当面は S1 と S2 で正常系を網羅し、基本仕様の確認から少しずつ追加する。

#### F1 自動判定（Umpire、LateContact）

練習打席の自動判定は、カウントのリセット（アウト、四球、フェア打球）をまたいで 1 回の Play Mode で連続して確認する。

- **Umpire**（`F1_S{1,2}_PlateAppearance_{MasterBats|RemoteBats}_{OwnMachine|OtherMachine}`、8 ケース）：打者（マスター／リモート）× バッティングピッチャーの Owner（打者本人／相手）× S1/S2。26 球で、見逃しストライク・ボール・ファウル（一塁線を出るゴロ、一塁手前で止まるゴロ、外野のファウルフライ）・見逃し三振・四球・フェアゴロ・2 ストライクからのバントファウル・フライ捕球を順に行い、最後にカウントを 1 つ進めてからの本塁打 3 本（センターへノーバウンドで柵越え、左翼（3B 側）ポール直撃、右翼（1B 側）ポール直撃）で終える。ストライクはメインメニュー BP タブの START/STOP で 1 球ずつ投げるマシン投球、ボールは相手プレイヤーの手投げ（その人のリネージ）。守備は相手プレイヤーがグローブロッカーのグローブで行い、打球が飛んでから捕球位置へ移る。
- **LateContact**（`F1_S{1,2}_LateContact_{MasterBats|RemoteBats}`、4 ケース）：判定面の 50 ms 前・ちょうど・30 ms 後・60 ms 後に当てたフェアゴロ、外角球をちょうどで打ったフェアゴロ、一塁線外のライナー。打球が判定面付近で遅れて同期しても、ストライク・ボールはコールされず、FAIR／FOUL だけがコールされることを確認する。

各ステップは直前に全クライアントが示すカウントから期待値を決め、失敗してもそのステップの所見として記録して次へ進む（クライアント間でカウントが食い違ったときだけ中断する）。ステップごとに全クライアントで次を検査し、run ファイルとケース JSON の `steps` に 1 行ずつ残す。

- UmpireCall のコール列、練習カウント、両スクリーン（バックネット裏・外野）の CountDisplay のランプ色（毎フレーム追跡し、途中の誤表示も検出）。
- タイミング：決定的な事象（判定面通過、一塁通過、停止、着地、捕球など）より 0.05 s 以上早くない、クライアント間の差 S1 0.5 s／S2 1.0 s 以内、事象から S1 2 s／S2 3 s 以内。
- アウト時の UmpireCallEffect（OUT）が、アウトになったプレイヤーに 1 回だけ出ること（表示されたフレームで記録する）。
- 打者のバットの打球音（観測者側の再生経路）：打撃 1 回につき 1 回、音源がバント・クリティカル（打球速度）・通常の選択どおりであること、打撃のないステップでは鳴らないこと。打撃は `ApplyContactResult` で直接与えるため、BatContact を通る打者本人の打球音は対象外。
- UmpireEngine がそのステップで出したレビュー（`NoPitchResult` など）。自動判定ではレビューの発生自体を失敗とする。
- MatchPresentation の演出：本塁打では各クライアントが 1 回だけ本塁打演出（`EffectHomeRun`）を再生し、AudioSource が設定ルートの `crowdHomeRunClip` を鳴らし始めること（タイミングはコールと同じ許容）。本塁打以外のステップでは演出が出ないこと。
- 本塁打：コールは一切なし（FAIR も失敗）、OUT/SAFE エフェクトなし、カウントは 0-0-0 に戻る。決定事象は打球を追跡する UmpireEngine（Owner）が自分のサンプルから求めた退場時刻（`GetExitTime`）で、退場の種類がセンターは `HomeRunBoundary`、ポールは `FoulPole` であること、退場前に接地していないことを確認する。両スクリーンの BaseRunnerDisplay を毎フレーム追跡し、塁が一瞬でも点灯したら失敗とする。センターは 55 m/s・仰角 30°（Ballpark の中堅フェンス約 120 m を高さ約 12 m で越える）、ポールは 50 m/s でポール軸へ向け、ボールの抗力とスピンなし（Magnus なし）の固定ステップ軌道がフェンス上のポール中間の高さに当たる仰角をテスト内で求める。

打撃は打者のクライアントで、ボールの固定ステップ履歴を補間した判定面からの距離で当てる。リモート打者のバッターボックス進入は、パペットにコライダーがないため打者クライアントのコピーで `_onPlayerTriggerEnter` を実行して補う。

#### F4 練習モードの守備（Fielding）

`F4_S{1,2}_PracticeFielding_MasterBats`（2 ケース）：マスターが打者走者、リモート 3 名が P・1B・2B を守る。ロースターはメインメニューのロースターパネルで登録する（守備 Home に P・1B・2B、攻撃 Away に打者を P として。正式試合ケースの準備で、練習モードはロースターを使わない）。グローブは各守備者がグローブロッカーから装備する。各プレーは P の手投げ（マウンドの距離から 20 m/s、P のリネージ）を打者のクライアントで直ちに打ち返して始め、次の 7 手順を 1 回の Play Mode で連続して行う。

1. 二ゴロ → 2B 捕球 → 一塁ベース上の 1B へ送球、打者走者は一塁手前で停止：FAIR、OUT、打者走者に OUT エフェクト、一塁ランプは点灯しない。
2. 投ゴロ → P がグラブで捕球し、本塁と一塁の中間で止まった打者走者をグラブでタッグ：FAIR、OUT、OUT エフェクト、タッグ接触演出。
3. 2 と同じで、P がボールを素手に持ち替えてその手でタッグ。
4. 非常に高い二塁フライ。打者走者は捕球前に一塁へ到達して塁上で待つ → 2B が胸の高さで捕球：OUT、OUT エフェクト。進塁裁定は捕球の判定前に出てはならないため、一塁ランプは一瞬でも点灯すれば失敗。
5. 二ゴロ。打者走者が先に一塁へ到達してから 1B へ送球：FAIR、SAFE、SAFE エフェクト、一塁ランプ点灯（送球の保持より前の点灯は失敗）。
6. 同じプレーのまま、塁上の走者を 1B がタッグ：タッグ接触演出だけで、コール・エフェクトはなく、一塁は点灯したまま。
7. 走者が二塁方向へ離塁し、1B がタッグ：OUT、OUT エフェクト、タッグ接触演出、一塁ランプ消灯。

全クライアントで次を検査する。UmpireCall のコール列とタイミング（決定事象ごと）、UmpireCallEffect の種類・対象・距離、TagContactFeedback の回数とタイミング、両スクリーンの BaseRunnerDisplay のランプ（毎フレーム追跡し、途中の誤点灯も失敗）、練習カウントと CountDisplay が 0-0-0 のままであること、UmpireEngine のレビュー（自動判定ではレビューの発生自体を失敗とする）。決定事象は、FAIR が守備者のクライアントでの捕球、フォース／セーフが 1B の塁上での保持、タッグが守備者のクライアントでの接触検出、フライが捕球の時刻。タイミングの許容は F1 と同じ。前提（捕球、送球、触塁）が成立しないときだけ中断し、判定の失敗はステップの所見として記録して続ける。一塁駆け抜けは仕様が確定してから別ケースで追加する。

#### F5 捕手の捕球と打撃の競合（Catcher）

`F5_Catcher_Races`（1 ケース）：打者の打撃と、その直後の捕手の捕球（と持ち替え・送球）がクライアント間で競合しても、打撃が奪われないことを検査する。ケースごとの読み込みを避けるため、1 回の Play Mode で 4 区間（手投げ・マシン × 打者マスター・打者リモート の順、打者の交代は 1 回）を続けて行う。打者は BatterBoxLeft に立ち、捕手は常にパペットで、グローブロッカーのグローブを付けて（捕手以外は外して）ホーム後方に立つ。3 人目は投手（F1 と同じ投球 API で 18.44 m・30 m/s の手投げ、その人のリネージ）または BP マシンの Owner。打者がマスターの区間は捕手がリモート、3 人目が追加パペット。打者がリモートの区間は捕手が追加パペット、3 人目がマスター。

競合は一様なネットワーク条件ではなく、狙って作る（基本の遅延は 0）。

- 打者のクライアントの Udon が読むサーバー時刻（`Networking._GetServerTimeInSeconds`）を 150 ms 遅らせる。クライアントごとの共有時刻の推定のずれに相当する。テスト自身の時刻はずらさない。
- 打者から捕手へのメッセージをすべて 500 ms 遅らせる。捕手は打撃を知る前に、自分のクライアントで投球を捕る。
- 捕手から打者へのメッセージは、「捕球が打撃の直後に届く」競合では 300 ms、「捕球がゾーン到達前に届く」競合では 0。遅延は ClientSim Net が送信をキューに入れた直後（`Transport.Logged` の sent）に、その経路の配達時刻を書き換えて与える。

各区間で、競合 2 種 × 捕手の操作 2 種（捕球のみ、捕球 → 0.1 s で素手へ持ち替え → 0.1 s の腕振りで二塁へ送球）のそれぞれに、ファウルゴロ・空振り（打撃なしのゾーン内の投球）・フェアゴロ・フェアのバント（三塁線寄りに転がって止まる）の 4 球を投げる（区間 16 球、計 64 球）。打撃は打者のクライアントで `ApplyContactResult` を直接与える。

F1 と同じ検査（コール列とタイミング、カウント、CountDisplay、エフェクト、打球音、演出なし、塁ランプ不点灯、レビューなし）に加えて、次を検査する。打球音は、打撃が `maximumHitAudioAge` を過ぎて届いたクライアント（遅延させた捕手のリンク。打撃は打者の遅れた時計で刻まれる）では鳴らないのが仕様なので要求しない。各ステップは、そのクライアントがこのステップの投球（Pitch または HandPitch）を受理した後の表示だけを数える。捕手の手は、自分のクライアントでこの投球を本塁より前の空中に見た後でだけ追う（前のステップで放った球が本塁後ろに残るため）。

- 打撃の機会：打者のクライアントで投球がコンタクト位置に届き、打撃が受け付けられること。
- 打者のクライアントは、投球がコンタクトゾーン（打者の BatContact の `contactZone`・`zoneHalfSize`）を通り過ぎるまで捕手の捕球を適用しないこと。
- 打撃のある球では、捕手本人以外のクライアントが、打球を表示した後に捕手の捕球・保持・送球を表示しないこと。最後は全クライアントが打球（受理状態が Hit、保持者なし）で終わること。捕手のクライアントで打撃が届くまでの一時的な捕球（捕球音を含む）は許容する。
- 空振りでは、全クライアントが捕手の保持（送球する場合は捕手の送球）で終わり、STRIKE がコールされること。

守備の操作：捕球は ScenarioPose の両手（グラブ）を、ゴロは接地後の打球の進路、フライと送球は弾道から予測した通過点に置く。持ち替えは VRCPickup の Grab、送球は送球先へ腕を振る手の動き（ThrowAim は離す直前の手の速度と向きで狙う）の後の Drop。リモートの触塁は足のボーン、マスター走者はテレポートで移動し、プレイヤーカプセルと足で触塁する。ClientSim Net には次の制約があり、テスト側で補っている。

- パペットが素手で持つボールのパペット自身のコピーは手に追従しない（`NetSimPuppet` はマスター側のコピーだけを動かす）。テストが毎フレーム右手の位置へ運ぶ。
- Ball は ThrowAim を `GameObject.Find` で探すが、ClientSim Net はリモートのワールドに振り分けないため、全リモートがマスターの ThrowAim を使ってしまう。準備時に各リモートの Ball へそのワールドの ThrowAim を設定する。

Unity Test Framework 1.1.33 の EditMode 実行では Play Mode 遷移後に検証が省略される場合があったため、Editor メニューが実行を管理する。バッチ実行は未検証。

## 入力と観測

- 投球は BallBehaviour.LaunchPitchLocal と QueuePitch に共通のリリース時刻・位置・速度・回転・機械投手の識別子を渡す。打撃は ApplyContactResult が飛翔履歴を検査してから、接触と Hit Snapshot を発行する。
- 打者は BatterBox に移動する。HomePlate の PitchCrossing と打者の UmpirePitchReporter が結果を処理する。練習打席では GetShownBalls、GetShownStrikes、GetShownOuts と UmpireCall の再生回数・種類を双方から取得する。O の期待値は 0。
- 標準グローブの装着と捕球は所有者が実行する。ScenarioPose は指定した PlayerId と Humanoid ボーンの座標・回転をテスト中に提供し、手と頭は TrackingData にも反映する。GetPlayerObjects は実行中の VM が属するクライアントのコピーを返すよう補完する。BaseTouchDetector は SDK から骨座標を取得し、実装自身の 0.05 m 球と塁の Box を評価する。
- Network のケースでは別 VM で SubmitClaim を実行する。所有者が受信して更新した審判 ID・revision とリモートの読み戻しを検証し、その後に所有権を移す。正式試合ケースではロースター登録・開始・ロックを本番 API で実行し、投球後の BSO とプレー確定を確認する。
- ClientSim Net は同一送信者・宛先間の Reliable の順序を保持する。Normal 条件そのものは、意図した順序逆転・重複の証明にはならない。リモートの Udon raycast はメインの物理シーンを参照する。[ClientSim Net](https://docs.logiccuteguy.com/unity-vrc/clientsimnet/intro)
- 正式試合の通信ケースは、リモート審判から未着イベントより新しい記録を先に送信し、古い時刻の記録を後から送信する。再送時の重複判定、確定済み PlayId の遅延到着と次プレーの状態を本番 MatchController で観測する。
- SDK 3.10.6 が Play Mode 起動時に出す UdonManager の IsNetworkingSupported 例外はケースの diagnostics に保存する。ケース本体を進め、実際の本番 VM の検証結果を記録する。この例外による SDK の初期化順序の影響は引き続き調査対象とする。

## 本番処理との接続

| 観測対象 | 本番経路 | ClientSim の補完 |
|---|---|---|
| BallBehaviour | LaunchPitchLocal → QueuePitch、ApplyContactResult、VRCPickup Drop、Snapshot 経由の飛翔・保持 | 投球と打撃の入力、送球時の頭の向きと Drop 入力 |
| GloveBehaviour、BaseTouchDetector、TagContactDetector | グローブの掃引判定、本人の触塁、保持者側のタッグ、EventCollector で送信 | 姿勢サンプル、リモート VM からの PlayerObject 参照 |
| MatchEventReceiver、UmpireEngine | PlayId と保持履歴の照合、判定時刻と同期、裁定の適用 | 各クライアントを ClientSim Net で生成し、受信側の履歴を読む |
| PracticeGameState、MatchController、UmpireCall | 練習と正式試合の切り替え、PlayState と BSO、コール要求 | フォースケースでは正式試合の守備ロースターと別プレイヤーの次打者を登録し、初期ランナーを審判の編集コマンドで置く |

## 結果と追加方法

Library/VVBC/Simulation/Ballpark/run-*.json（Legacy は Legacy/）は Editor ランナーの最終判定を記録する。各ケースが実行中に最終検証を通過した場合に pass になる。各テスト名の JSON には確認時刻、期待値・観測値、クライアントごとの状態（Ballpark は BallparkTests.ClientView、Legacy は Ball 履歴、捕球者・所有者、塁・タッグの受信ログ、練習 Play の裁定、BSO・最終コール）とネットワークログを保存する。失敗時は run ファイルの error、ケースの timeline、diagnostics の順に確認する。履歴配列の列定義は BallBehaviour.PossessionHistory、MatchEventReceiverBehaviour.Log*、PlayEvents.Log* に対応する。

カウント列は Counts の引数（B、S、F）、守備プレーは Play 列挙と FieldPlay に追加する。IEnumerator を返すケースメソッドに Category 属性（Ballpark は Startup、Pitcher、Umpire、LateContact、Fielding、Catcher、Diagnostics、Legacy は Catch、PitchCount、Fielding、Network）を指定する。シナリオが成功するには、入力の後に本番 Udon の状態を照合する必要がある。

## 次期計画

Phase 2 では現在の標準能力ケースを対照群にし、同じ入力と seed で実際の Perk 適用前後の走力・捕球範囲・球速、アウト率・進塁率を比較する。Phase 3 では投球・打撃の直接入力をコントローラー軌跡と VRCPickup 操作に差し替え、同じ捕球・審判・同期の観測を使う。
