# ClientSim 自動審判シミュレーション

Unity 2022.3.22f1、Worlds SDK 3.10.6 同梱 ClientSim、TsukimiSharp 0.10.2 用の Editor テスト。開発プロジェクトで [ClientSim Net の VPM リポジトリ](https://vpm.logiccuteguy.com/index.json) を登録し、ロックされた 0.1.3 を復元する。テストは Assets/VirtualVenueBaseballComponents/Simulation/Editor にあり、org.vvbc.core の利用者には導入されない。

## 実行

Unity の VVBC → Simulation で All またはカテゴリ別メニューを選ぶ。各ケースは独立した Play Mode で実行する。ClientSim と ClientSim Net を有効にし、Play Mode 開始時にドメインとシーンをリロードする。専用シーンは Match サンプルと HomePlate プレハブから Create Simulation Scene で再生成できる。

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

Library/VVBC/Simulation/run-*.json は Editor ランナーの最終判定を記録する。各ケースが実行中に最終検証を通過した場合に pass になる。各テスト名の JSON には確認時刻、期待値・観測値、取得できたクライアントの Ball 履歴、捕球者・所有者、塁・タッグの受信ログ、練習 Play の裁定、BSO・最終コール、ネットワークログを保存する。失敗時は run ファイルの error、ケースの timeline、diagnostics の順に確認する。履歴配列の列定義は BallBehaviour.PossessionHistory、MatchEventReceiverBehaviour.Log*、PlayEvents.Log* に対応する。

カウント列は Counts の引数（B、S、F）、守備プレーは Play 列挙と FieldPlay に追加する。IEnumerator を返すケースメソッドに Catch、PitchCount、Fielding、Network の Category 属性を指定する。シナリオが成功するには、入力の後に本番 Udon の状態を照合する必要がある。

## 次期計画

Phase 2 では現在の標準能力ケースを対照群にし、同じ入力と seed で実際の Perk 適用前後の走力・捕球範囲・球速、アウト率・進塁率を比較する。Phase 3 では投球・打撃の直接入力をコントローラー軌跡と VRCPickup 操作に差し替え、同じ捕球・審判・同期の観測を使う。
