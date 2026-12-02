# ClientSim 自動審判シミュレーション

Unity 2022.3.22f1、Worlds SDK 3.10.6 同梱 ClientSim、TsukimiSharp 0.10.2 用の Editor テスト。開発プロジェクトで [ClientSim Net の VPM リポジトリ](https://vpm.logiccuteguy.com/index.json) を登録し、ロックされた 0.1.3 を復元する。テストは Assets/VirtualVenueBaseballComponents/Simulation/Editor にあり、org.vvbc.core の利用者には導入されない。

## 実行

Unity の VVBC → Simulation でカテゴリを選ぶか、Window → General → Test Runner の EditMode から VVBC.Simulation.Tests を実行する。各ケースは Play Mode を起動する。ClientSim と ClientSim Net を有効にしておく。専用シーンは Match サンプルと HomePlate プレハブから Create Simulation Scene で再生成できる。

バッチ実行のエントリーポイントは Unity Test Framework の -runTests -testPlatform EditMode -assemblyNames VVBC.Simulation.Tests -testResults <絶対パス.xml>。Unity と ClientSim が Play Mode に入れる環境が必要になる。

## 入力と観測

- 投球は BallBehaviour.LaunchPitchLocal と QueuePitch に共通のリリース時刻・位置・速度・回転・機械投手の識別子を渡す。打撃は ApplyContactResult が飛翔履歴を検査してから、接触と Hit Snapshot を発行する。
- 打者は BatterBox に移動する。HomePlate の PitchCrossing と打者の UmpirePitchReporter が結果を処理する。練習打席では GetShownBalls、GetShownStrikes、GetShownOuts と UmpireCall の再生回数・種類を双方から取得する。O の期待値は 0。
- 標準グローブの装着と捕球は所有者が実行する。ScenarioPose は指定した PlayerId と Humanoid ボーンの座標・回転だけをテスト中に提供する。BaseTouchDetector は SDK から骨座標を取得し、実装自身の 0.05 m 球と塁の Box を評価する。
- Network のケースでは別 VM で SubmitClaim を実行する。所有者が受信して更新した審判 ID・revision とリモートの読み戻しを検証し、その後に所有権を移す。
- ClientSim Net は同一送信者・宛先間の Reliable の順序を保持する。Normal 条件そのものは、意図した順序逆転・重複の証明にはならない。リモートの Udon raycast はメインの物理シーンを参照する。[ClientSim Net](https://docs.logiccuteguy.com/unity-vrc/clientsimnet/intro)

## 結果と追加方法

Library/VVBC/Simulation/run-*.json は Unity Test Runner の最終判定を記録する。各テスト名の JSON には確認時刻、期待値・観測値、取得できたクライアントの Ball 履歴、捕球者・所有者、塁・タッグの受信ログ、練習 Play の裁定、BSO・最終コール、ネットワークログを保存する。失敗時は run ファイルの message と stackTrace、ケースの timeline、diagnostics の順に確認する。履歴配列の列定義は BallBehaviour.PossessionHistory、MatchEventReceiverBehaviour.Log*、PlayEvents.Log* に対応する。

カウント列は Counts の引数（B、S、F）、守備プレーは Play 列挙と FieldPlay に追加する。UnityTest に Catch、PitchCount、Fielding、Network のカテゴリを設定する。シナリオが成功するには、入力の後に本番 Udon の状態を照合する必要がある。

## 次期計画

Phase 2 では現在の標準能力ケースを対照群にし、同じ入力と seed で実際の Perk 適用前後の走力・捕球範囲・球速、アウト率・進塁率を比較する。Phase 3 では投球・打撃の直接入力をコントローラー軌跡と VRCPickup 操作に差し替え、同じ捕球・審判・同期の観測を使う。
