# 審判権限（Ownership 方式）

**状態: 2026-12-09 承認（§7 の決定事項）。実装中。** 実装に合わせて、
[match-state.md の Umpire authority](match-state.md#umpire-authority)、
[umpire-console.md](umpire-console.md)、[roster.md の Match operator authority](roster.md#match-operator-authority)
をこの内容で改訂する。ログ出力は [診断ログ設計](diagnostic-logging.md) の「審判権限」分類に従う。

## 背景

2026-12-08 の複数人実機テストで、試合モードが「PLAY! はコールされたのに何も判定されない」状態になった。
現行仕様では次の理由で、審判権限の状態が利用者から分からず、普通の操作で試合が操作不能になりうる。

- RELEASE で「審判なし」にでき、その状態は退室・オーナー交代・復旧をまたいで保持される
  （`ApplyRelease`、`ReassignIfAbsent`、`FinishRecovery` の `released` 分岐）。審判なしの間は試合操作と
  審判限定のロスター操作が全員拒否され、拒否は表示もログもされない。
- その場にいる誰でもいつでも CLAIM でき、移動は表示もログもされない。
- 権限の状態（審判 ID と版）を独自の同期・復旧・退室チェックで維持しており、退室直後の約 1 秒
  （`leaveCheckSeconds`）は退室済みの審判が残る。

## 決定事項（2026-12-09）

| 項目 | 決定 |
|---|---|
| 不変条件 | **インスタンス内の誰かが常に審判権限を持つ。** 審判なしの状態は仕様バグとする |
| 管理方法 | 審判 = 専用オブジェクトの VRChat Ownership の所有者（結果整合で、誰かが持つことは VRChat が保証する） |
| 取得 | 要求・取得（CLAIM = 自分への `SetOwner`）のみ |
| 譲渡 | **廃止。** 他人を指定する `SetOwner(他人, obj)` は公式文書に例も説明もなく、動作の根拠がないため使わない |
| 手放す | **廃止**（RELEASE ボタンを削除） |
| 置き場所 | MatchManager とは別の専用オブジェクト。MatchManager の所有者は自動審判と試合状態の同期・復旧を担うので、審判交代のたびに動かさない |
| ライブ中の CLAIM | いつでも可（§3 の案 A）。2 段階の確認と全員への交代通知を付ける |
| 確認の取消時間 | 5 秒 |

根拠にした公式文書（https://creators.vrchat.com/worlds/udon/networking/ownership/ 、2025-04-28 更新）:

- 「所有者がインスタンスを退出すると、VRChat が自動的に新しい所有者を割り当てる」。誰になるかは書かれていない
  （マスターとは限らない）。
- 所有権を一度も設定・移動していないオブジェクトはインスタンスマスターが所有する。
- 自分への `Networking.SetOwner(Networking.LocalPlayer, obj)` は例として記載されている。
- `OnOwnershipRequest` は「移動の前に呼ばれ、承認・拒否できる」とあるが、どのクライアントで呼ばれるかは
  書かれていない。**本設計では使わない。**

## 1. 構成

| 要素 | 内容 |
|---|---|
| GameObject `UmpireAuthority` | MatchManager の子（所有権はオブジェクトごとなので、親とは独立）。`UmpireAuthorityTokenBehaviour` だけを載せる |
| `UmpireAuthorityTokenBehaviour` | 新規。Manual 同期。同期変数は世代 `_generation`（int）1 個だけ。所有者になったときに世代を進める |
| `ProductionMatchOperatorAuthorityBehaviour` | MatchManager に残す（シーン・プレハブ・メニューからの参照を張り替えないため）。同期変数を持たない窓口で、`UmpireAuthority` の所有者と世代を読んで答える |
| 基底 `MatchOperatorAuthorityBehaviour` | 変更なし（`IsMatchOperator(playerId)`、`GetAuthorityGeneration()`）。ロスターと試合は今まで通りこれに問い合わせる |

窓口を MatchManager に残すのは、UdonBehaviour を別のオブジェクトへ移すとコンポーネントの識別子が変わり、
コンソール、フィールドモード、ロスター、Ballpark とメニューシーンの Udon 上書きテーブルの参照がすべて外れるため。
窓口が同期変数を持たないので、MatchManager の同期量は減る。

削除するもの: 窓口の同期変数 `_umpireId` と `_revision`、`SubmitTransfer`/`RequestTransfer`、`SubmitRelease`/`RequestRelease`、
`RequestClaim`（Owner 宛てのネットワークイベント）、復旧（他プレイヤーからの状態収集）、退室チェックとマスターへの
再割り当て、`RosterTestOperatorAuthorityBehaviour` 以外での「審判なし」の扱い。

## 2. 審判の決まり方

- **審判 = `Networking.GetOwner(UmpireAuthority)`。** `IsMatchOperator(id)` は「その ID が、このクライアントから
  見た所有者であること」。
- **初期**: 所有権を一度も設定していないのでインスタンスマスター。
- **CLAIM**: 押したクライアントが `Networking.SetOwner(Networking.LocalPlayer, UmpireAuthority)` を呼ぶ。
  操作ミスによる取得を防ぐため、コンソールは 2 段階（「審判を引き継ぐ」→「確定」、数秒で取消）にする。
- **審判の退室**: VRChat が残った誰かに割り当てる（誰になるかは不定）。
- **所有者が一時的に無効**（退室処理中などで `Utilities.IsValid(owner)` が偽）: 表示は「確認中」とし、
  `IsMatchOperator` は全員に偽を返す。審判なしの状態として扱うのではなく、確定待ちとして扱い、
  その間に拒否した操作は理由付きでログに出す。

### 世代（`GetAuthorityGeneration`）

試合の編集（`MatchControllerBehaviour.Edit`）とチーム情報（`MatchTeamMetadataBehaviour`）は、送り手が見ていた
世代を載せて送り、受け手（MatchManager の所有者）は自分の世代と違えば `RejectedGeneration` で拒否する。
古い画面からの操作の取り違えを防ぐこの仕組みは残す。

- 新しい所有者は `OnOwnershipTransferred` で自分が所有者になったとき、
  `_generation = max(受信済みの世代, 自分の世代) + 1` として送信する。
- 受け手は、世代の一致と、送り手が自分から見た現在の所有者であることの両方を確認する。前の審判が交代直前に
  送った操作は、送り手の確認で拒否される。
- CLAIM の直後は、受け手に新しい世代が届くまで、新しい審判の操作が `RejectedGeneration` になりうる。
  コンソールはこの間「引き継ぎ中」と表示し、拒否はログに出す（黙って失われない）。

### 同時 CLAIM

`SetOwner` を呼んだ側は確定前から自分を所有者とみなすため、同時に CLAIM すると最終的に一人に収束するまで
両方が自分を審判と表示しうる（結果整合）。判定と受け付けは MatchManager の所有者から見た所有者だけで行うので、
受け付けは一貫する。負けた側の操作は拒否され、ログと表示に出る。

## 3. ライブ中の CLAIM

**いつでも CLAIM できる**（2026-12-09 決定、検討時の案 A）。審判が応答しなくなっても（AFK など）誰かが引き継いで
試合を進められる。ライブ中の意図しない交代は、2 段階の確認と全員への交代通知で抑える。
ライブ中だけ無効にする案（案 B）は、審判が AFK だとその人が退室するまでライブを終えられないため採らない。

`OnOwnershipRequest` による拒否は、呼ばれるクライアントが文書化されていないため使わない。

## 4. 表示

- 審判の名前を常に表示する（審判コンソール、フィールドモードメニュー）。所有者が無効な間は「確認中」。
- 審判が変わったら全員に短く通知する: 「審判: 旧 → 新（取得 / 退室）」。理由は、旧所有者がまだいれば取得、
  いなければ退室と判定する。
- 自分が審判のときは、コンソールに「あなたが審判です」と出す。RELEASE ボタンは削除する。

## 5. 影響範囲

| 対象 | 変更 |
|---|---|
| `ProductionMatchOperatorAuthorityBehaviour` | 上記のとおり作り直す（同期変数の削除、譲渡・解放・復旧・退室チェックの削除、所有者と世代の読み取り、ログ） |
| `UmpireAuthorityTokenBehaviour` | 新規（世代の同期と更新） |
| `UmpireConsoleBehaviour` | CLAIM の 2 段階化、RELEASE 削除、「引き継ぎ中」「確認中」、交代通知 |
| `FieldModeMenuBehaviour` | 審判名と状態の表示 |
| `MatchControllerBehaviour.Edit`、`MatchTeamMetadataBehaviour`、`MatchPresentationBehaviour` | 変更なし。送り手が審判であること（`IsMatchOperator(送り手)`、つまり受け手から見た所有者）と世代の照合を既に行っている |
| `RosterManagerBehaviour` | 問い合わせ方法は変更なし（`IsMatchOperator`） |
| プレハブ・シーン | MatchManager プレハブに子 `UmpireAuthority` を追加し、窓口の `token` に張る（`UmpireConsoleBuilder`）。`operatorAuthority` の参照は変わらない |
| テスト | 既存の譲渡・解放・復旧テストは削除し、CLAIM・世代・所有者確認のテストに置き換える |

## 6. 検証

- T# テスト: 所有者による `IsMatchOperator` の判定、世代の更新規則、受け手の確認
  （世代不一致、送り手が所有者でない）。
- ClientSim: CLAIM、審判の退室での自動割り当て、同時 CLAIM の収束、遅れて入室した人から見た所有者、
  交代直前に送られた操作の拒否。
- 実機（複数クライアント）: 同期変数 1 個の専用オブジェクトで所有権の移動と `OnOwnershipTransferred` が
  確実に動くこと、審判の退室で必ず誰かに移ること、同時 CLAIM、ライブ中の交代、全員への交代表示。

## 7. 決定事項（2026-12-09）

1. ライブ中の CLAIM: いつでも可（§3）。
2. CLAIM の 2 段階確認の取消時間: 5 秒（現行の `claimTimeoutSeconds` と同じ）。
3. 構成: 窓口は MatchManager に残し、所有権は子オブジェクト `UmpireAuthority` のトークンで持つ（§1）。

### 同期の注意

VRChat の所有権は一意性が保証されず、移動の途中で一時的に所有者が二重・不在に見えることがある。
本設計は所有権を排他制御（ロック）として使わない。受け付けの判断は MatchManager の所有者から見た所有者と世代で
一貫させ、見え方の違いで拒否された操作は理由付きでログと表示に出す（§2）。
