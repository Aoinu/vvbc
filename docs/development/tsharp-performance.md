# VVBC T# パフォーマンス改善コーディング Tips

対象: `org.vvbc.core` の T# Behaviour を実装・リファクタリングするとき（人・エージェント共通）
根拠: 2026-12-09 に VVBC 外の比較用ワークスペースで行った U# / T# / M# 比較計測（同じソースを 3 コンパイラでビルドし ClientSim で計測）と、VVBC の Program Asset（82 本）の読み取り集計
作業ルール: [AGENTS.md](../../AGENTS.md) と [toolchain](tsharp-toolchain.md)（設計どおりに実装する、T# コンパイル中に重いジョブを走らせない、変更は MCP `inspect` で詰めてから一括保存）が常に優先する。性能のための変更でも挙動は変えない。

---

## 0. まず押さえる事実（なぜこの Tips なのか）

| 事実 | 数値 | 出典 |
|---|---|---|
| VVBC の extern 呼び出しの約 44% が `__recStack` へのローカル変数の退避・復元 | 401,707 中 約 174,900（静的な出現数） | Program Asset 集計 |
| 重い Behaviour ほど退避の割合が高い | BattingFeedback 47%、BatContact 47%、PerkEffects 48%、UmpireConsole 47%、Ball 42%、ManualPitch 41% | 同上 |
| T# の最後の最適化段（UASM 最適化）はほぼ何も削っていない | 命令 -1.9%、extern -21 個（≒0%）。Ball / BattingFeedback / ManualPitch は変化 0 | 同上 |
| 重要プログラムではインライン展開も起きていない | BattingFeedback / Ball / BatContact / ManualPitch の展開箇所 0 | 同上 |
| VVBC の float / Vector3 計算は T# が U# より遅い | 送球ソルバー 1.18 倍、捕球判定つき追いつき計算 1.42 倍、腕の動きの推定 1.33 倍 | FieldingMath 等を移植した ClientSim 計測 |
| 他 Behaviour の getter 経由だとさらに遅い | ソルバー: getter 1.45 倍 → public フィールド 1.19 倍 | 同上 |
| 他 Behaviour のメソッドやプロパティを呼ぶと、フィールドを読む場合の約 10 倍のコストがかかる | 401 命令 vs 41 命令 | `inspect cost` 計測（2026-12-04） |
| 大きなメソッドの中で他 Behaviour を 1 回呼ぶだけで大きなコストになる | 約 10 万 Udon ステップ / 回（`ManualPitchBehaviour.ResolveReleaseCore`） | 実測（2026-11） |

**結論: VVBC で効く改善は「T# の最適化に期待する」ことではなく、「T# が入れる退避コードを減らす書き方」と「ホットループを自分で軽く書く」こと。**

---

## 1. 背景: 「再入しうる呼び出し」と退避コスト

Udon にはコールスタックがなく、各メソッドの引数とローカル変数はヒープ上に 1 組しかない。T# は、実行中のメソッドにもう一度入られる可能性（再入）がある呼び出しの前後で、**そのメソッドが持つ全ローカル変数と途中の計算値**を `__recStack` に退避・復元する。実際に呼び返されるかどうかは関係なく、可能性があれば毎回入る。

再入しうる呼び出し（T# ドキュメント before-writing.md §4）:

- 他 Behaviour のメソッド呼び出し・プロパティの get / set（getter 1 個でも対象）
- `SendCustomEvent`、`SetProgramVariable`
- `SetActive`、`enabled` への代入、`Destroy`、`Networking.SetOwner`
- `SetParent` / `parent =` / `SetSiblingIndex` / `DetachChildren` など親子順の変更
- `VRCObjectPool.TryToSpawn`、`Animator.Update`、`AnimationClip.SampleAnimation`、`PlayableDirector.Evaluate`
- `CharacterController.Move` / `SimpleMove`、カメラの手動 `Render` 系、UI の `Select`
- 自分自身の再帰

対象にならないもの（退避コスト 0）:

- **他 Behaviour のフィールドを読むこと**
- 遅延送信（`SendCustomEventDelayedFrames` / `...Seconds`）。ただし後のフレームで実行される別の処理になる
- `Instantiate`、3D Collider の `enabled`、`PlayableDirector.Play` / `Stop`

**退避コスト ≒ その呼び出しを含むメソッドの「生きているローカル変数と途中値の数」× 呼び出し回数。** 大きなメソッドの中、特にループ内に再入しうる呼び出しがあると最悪になる。

---

## 2. Tips（効果の大きい順）

### Tip 1. 他 Behaviour からの読み取りは public フィールドで（getter / プロパティをやめる）

```csharp
// NG: 呼ぶたびに呼び出し側メソッドの全ローカル変数が退避される
float drag = ball.GetDrag();
float speed = config.ReleaseSpeed;      // プロパティも同じ

// OK: フィールドを読むだけ。退避なし
float drag = ball.drag;
float speed = config.releaseSpeed;
```

- 計測: 401 命令 → 41 命令。ソルバー 8 回分の実行時間で、U# 比 1.45 倍 → 1.19 倍。
- VVBC には自明な public getter が約 235 個あり、約 120 か所から呼ばれている（2026-12-04 時点）。最大の改善余地。
- **注意（VVBC 固有）**:
  - フィールドの可視性や名前を変えると Udon の変数テーブルが変わる。シーンやプレハブのオーバーライド（Player テンプレート、メニューシーンの Connect）が古い表を持ち続ける問題が既知なので、変更後は該当シーンやプレハブの Udon 変数を確認する。
  - 権威を持つ Behaviour（同期変数の持ち主）の状態を public にする場合、書き込みは持ち主だけが行う規約をコメントで明記する。
  - 読み取り専用にしたい値は、**読み取り用 public フィールドに毎回書き写す**方式（持ち主が値の変化時に更新する）が安全。

### Tip 2. 大きなメソッドの中に再入しうる呼び出しを置かない（計算と副作用を分ける）

```csharp
// NG: 大きな計算の途中で他 Behaviour や SetActive を呼ぶ
public void ResolveRelease() {
    // ... 数十個のローカル変数を使う計算 ...
    umpire.ReportPitch(speed);          // ここで全ローカル変数が退避される
    // ... 計算の続き ...
    marker.SetActive(true);             // ここでも
}

// OK: 計算は再入しうる呼び出しを含まない部分に閉じ込め、結果をフィールドに置く。
//     副作用は計算が終わってから、ローカル変数の少ない場所でまとめて行う
public void ResolveRelease() {
    ComputeRelease();                   // 純粋な計算。結果は _releaseSpeed などのフィールドへ
    ApplyReleaseEffects();              // 副作用だけ（ローカル変数ほぼ 0）
}
public void ApplyReleaseEffects() {
    umpire.ReportPitch(_releaseSpeed);
    marker.SetActive(true);
}
```

- 計測: `ManualPitchBehaviour.ResolveReleaseCore` 内の他 Behaviour 呼び出しは 1 回で約 10 万ステップかかった。
- 通知や表示更新は、計算の最後か計算の外に寄せる。
- `ApplyXxx` は **public にする**（理由は Tip 3）。

### Tip 3. `SetActive` などの連続呼び出しは「ループ変数しか持たない public メソッド」にまとめる

```csharp
// NG: 外側にローカル変数が多い状態でループ内 SetActive
for (int s = 0; s < 7; s++) { /* 多くのローカル変数 */ SetMarks(marks[s], counts[s]); }

// OK: 表示更新だけの public メソッドに分ける（ローカル変数はループ変数だけ）
public void ApplyMarks() {
    for (int i = 0; i < _markObjects.Length; i++) _markObjects[i].SetActive(_markOn[i]);
}
```

- 計測（`SetActive` 200 回）: ローカル変数 4 個を抱えたループ 789 µs → public メソッドに分離 570 µs。ダーツの Monitor では処理全体が -47%。
- **private ヘルパーに切り出すと逆効果**: T# は小さい private メソッドをインライン展開するため、分けたつもりでも元の大きなメソッドに戻ってくる（計測では 1,108 µs と悪化した）。T# の public メソッドはイベント扱いでインライン展開されないので、独立した退避範囲になる。
- 同じ考え方は `enabled`、`SetParent`、`Animator` の手動更新、`VRCObjectPool` などにも当てはまる。

### Tip 4. 自分宛ての `SendCustomEvent` やループ内の他 Behaviour 呼び出しをやめる

- 同じ Behaviour 内の処理を `SendCustomEvent("X")` で呼んでいるなら、通常のメソッド呼び出しにする。
- 毎フレーム・毎ステップのループ内で他 Behaviour のメソッドを呼んでいるなら、ループの前にフィールドから必要な値を読み、ローカル変数にコピーしてから回す。
- 「その場で実行されなくてよい」通知は遅延送信に置き換えられる（退避コスト 0）。ただし、実行が後のフレームになるという意味の変化を伴うので、**仕様として問題ないか設計段階で確認**する（ネットワーク同期の順序に注意）。

### Tip 5. ホットループの小さなヘルパーは、必要なら手でインライン化する

- 小さなプログラムでは、T# が `Tap(i, dx, dy)` のようなヘルパーを展開し、定数を畳み込む（Ripple で U# の 7.4 倍速い）。
- しかし **VVBC の大きな Behaviour ではインライン展開が起きていない**（BattingFeedback / Ball / BatContact / ManualPitch で 0 箇所）。Ripple を他のコードと同居させた MicroBench でも展開が止まった。
- 1 フレームに何百回も回る内側ループ（ボールの軌道ステップ、接触判定の候補走査、BattingFeedback の Scan など）では、小さなヘルパー呼び出しを手で展開し、定数を事前計算する。
  - 計測: Ripple を手で展開すると U# 0.73 ms / T# 0.70 ms（展開前の U# は 5.1 ms）。
- 展開するときは、元のヘルパー（`FieldingMath` など）は残してテストで等価性を確認する。コメントに「hot path: FieldingMath.CatchFraction を展開」のように由来を書く。
- 1 回しか呼ばれない処理にはやらない（読みやすさを優先）。

### Tip 6. float / Vector3 計算は「extern の回数」を減らす

Udon では float や Vector3 の演算 1 つが extern 1 回で、T# の最適化でも減らない。減らせるのは書き方だけ。

- ループ内で不変な値（`drag * step`、`gravity * dt`、`Mathf.Deg2Rad * x`）はループの外で計算する。VVBC の `PredictThrowHeight` は既にこの形で、手本になる。
- `Vector3` の演算を何度も重ねるより、成分ごとの float 計算のほうが extern が少ない場合がある（例: 2 次元に落ちる計算は x/y の float で行う）。どちらが良いかは `inspect cost:true` で比較して決める。
- `.magnitude` より `.sqrMagnitude` で済む比較はそちらにする（`Sqrt` の extern 1 回減）。
- `Mathf.Clamp01` などの小さな関数も 1 回ずつ extern になる。ホットループでは不要な重複呼び出しを避ける。

### Tip 7. 2 次元配列を使わない

T# ドキュメント: 2 次元配列は読み書きのたびにボックス化が起きる。1 次元配列で `y * width + x` を使う。

### Tip 8. 巨大な Behaviour は分割を検討する（コンパイル時間と最適化の両面）

- VVBC の最大級プログラム: Ball 123k 命令、BattingFeedback 119k、PerkEffects 113k、ManualPitch 107k、BatContact 104k、UmpireConsole 103k。
- T# のコンパイル時間はプログラムの大きさと構造に強く依存する（ダーツの 66k 命令のプログラムで、UASM 最適化だけで約 8 秒かかり、しかも効果 0）。VVBC の全体コンパイル約 11 分の大半はここと推定。
- ただし分割すると Behaviour 間の呼び出しが増え、Tip 1〜2 の退避コストが発生する。**分割の境界は「フィールドの受け渡しだけで済む所」** に置く。分割は設計変更にあたるので、必ず設計承認を取る。

### Tip 9. ユーザー定義の構造体はホットパスで注意（未計測）

`BallFlightState` / `ArmMotion` などの構造体は T# の機能で、U# にはない。構造体を値で渡して返す処理が、ホットループでどれだけのコストになるかは未計測。ホットパスで新しく構造体を導入する場合は、`inspect cost:true` でフィールド直書きの版と比較してから決める。

---

## 3. やってはいけないこと

- **T# の最適化に期待して可読性を下げる書き方をする**: VVBC 規模では UASM 最適化はほぼ効いていない。
- **`SetActive` を含む処理を private ヘルパーに切り出して「軽くしたつもり」になる**: インライン展開で元のメソッドに戻り、悪化しうる（Tip 3）。
- **計測なしでのリファクタリング**: 必ず変更前後を数値で比べる（次節）。
- **性能のために同期の意味を変える**: 遅延送信への置き換え、所有権処理の移動などは仕様変更として扱う。
- **`#if VVBC_PROFILING` のラッパーを壊す**: イベントを分割・改名するときは、ラッパーと `VvbcBody_<名前>` の対応を保つ（[runtime-profiling.md](runtime-profiling.md)）。新しい public イベントを足す場合もラッパーを手で付ける。

---

## 4. 計測と検証の手順（VVBC のルールに沿って）

1. **設計**: 対象メソッド、変更方針、期待効果をまとめ、ユーザーの承認を得る。挙動・同期の意味・公開 API が変わる変更は設計変更として扱う。
2. **変更前の数値**: MCP `inspect` に `cost: true` を付けて、対象プログラムの命令数と extern 数を記録する。Bat 系なら Performance Budget の steps / externs も記録する。
3. **変更を詰める**: `inspect` の `sources` に未保存のテキストを渡し、数値が下がることを確認しながら書き方を決める（Unity にはまだ保存しない）。
4. **一括保存**: 全変更をまとめて保存し、Unity のコンパイルを 1 回で済ませる。コンパイル中は MCP の `inspect` / `test` や Performance Budget を走らせない。
5. **テスト**: 変更したプログラムだけを 1 本ずつテストする（fast を先に、その後で既定の経路）。
6. **変更後の数値**: 2 と同じ項目で比較する。Bat 系は Performance Budget を通す。下がった数値を報告に書く。
   実機での効果は [実機プロファイリング](runtime-profiling.md)（`VVBC_PROFILING`）の Behaviour ごとの処理時間で確認する。
7. **重いゲート**（validator、clean consumers など）はマイルストーン時のみ、ユーザーの承認後に実行する。

数値は「命令数」より **extern 数** と、Performance Budget の **steps** を重視する。実行時間の大半は extern 呼び出しが占める。

---

## 5. 優先して見る場所（候補）

退避の割合が高く、毎フレーム動く可能性が高い順（静的な集計に基づく。実際のホットパスかどうかは Performance Budget や実機で確認すること）:

1. **BattingFeedbackBehaviour**（extern の 47% が退避、Performance Budget の対象）
2. **BatContactBehaviour**（47%、Performance Budget の対象）
3. **BallBehaviour**（42%、ネットワーク追いつき計算や捕球判定のループを含む）
4. **ManualPitchBehaviour**（41%、`ResolveReleaseCore` の他 Behaviour 呼び出しが既知）
5. **PerkEffectsBehaviour** / **UmpireConsoleBehaviour**（48% / 47%、UI 更新が中心なら Tip 3 が効く）
6. VVBC 全体の自明な getter 約 235 個（Tip 1）

---

## 付録: 計測条件と限界

- 実行時間は Unity Editor 上の ClientSim（PC、Mono）での計測。VRChat クライアント（IL2CPP）や Quest の実機では倍率が変わる可能性がある（動くプログラムは同じなので、改善の向きは変わらない見込み）。
- VVBC の 44% や最適化の効果は Program Asset から数えた静的な出現数で、実行回数ではない。
- VVBC の計算コードの計測では、3 つのコンパイラで同じソースにするため、構造体をローカル変数とフィールドに置き換えている。
- 比較計測のハーネスと生データは VVBC リポジトリの外（比較用ワークスペース）にある。
