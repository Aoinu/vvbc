# 実機プロファイリング（`VVBC_PROFILING`）

VRChat 実機（PCVR）で VVBC の T# Behaviour ごと（コンポーネント単位）の処理時間・呼び出し回数、Manual Sync の
通信量、クライアントの実測 FPS を VRChat 標準ログ（`output_log_*.txt`）へ 1 行 1 レコードで
出力する。ClientSim では再現できない VR 操作（投球・送球・移動）中の負荷を、プレイ後に
ログから機械的に分析するための仕組みで、ゲーム内表示はない。

計測コードはすべて `#if VVBC_PROFILING` の中にある。シンボルを定義しないビルドでは、
計測用のフィールド・時刻取得・集計・ログ・同期コールバックは生成 Udon プログラムに一切
含まれない（[OFF 時の検証](#off-時に計測コードが残らないことの検証)）。

## 構成

| 要素 | 場所 | 役割 |
|---|---|---|
| 各 Behaviour の計測ブロック | 各 Behaviour のメインファイル冒頭の `#if VVBC_PROFILING` | `_vvbcNames`（コンポーネント名・同期方式）、`_vvbcStats`（集計配列）、`VvbcBegin` / `VvbcEnd`（時刻取得・集計）、`_VvbcFlush`（ログ出力）、`VvbcFixed`（数値整形）。Manual Sync では `VvbcSerialized`、NET 行、`RequestSerialization` の差し替えと（未実装なら）`OnPostSerialization` |
| イベントの計測ラッパー | 各イベントの宣言位置 | 下記のヘッダー差し替え |
| `FrameRateProfilerBehaviour` | `Runtime/Profiling/` | FPS 記録、起動時のタイマー較正、ネットワークのつまりの記録（[CLOG](#ネットワークのつまりclog)）。**開発用シーンにのみ置く**。GameObject 名は `VVBC Frame Rate Profiler`（送信側がこの名前で探す）。OFF ではイベントを持たない空プログラム |

### イベントの計測方法（ヘッダー差し替え）

T# は `try/finally` を持たないため、元のメソッド本体には手を入れず、宣言行だけを
プリプロセッサで差し替える。ON では元の名前・修飾子・属性のラッパーが `VvbcBody_<名前>`（`_` で始まる名前は
`VvbcBodyU<名前>`。T# は `__` を含む識別子を予約している）の本体を呼ぶので、本体内の早期 `return` を含むすべての終了経路が 1 回ずつ計測される。
OFF の行は元の宣言そのもので、ソースは導入前と同一になる。

```csharp
#if VVBC_PROFILING
    public override void OnDeserialization()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnDeserialization();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnDeserialization()
#else
    public override void OnDeserialization()
#endif
    {
        ...元の本体（変更なし）...
    }
```

1 行に書かれたメソッド（UI ボタン用の `_Row0()` など）は行ごと `#if / #else` で複製している
（ON 側にラッパーと本体、`#else` 側に元の行）。

- 集計はコンポーネント（Behaviour インスタンス）単位で、イベント別には分けない。イベントの
  ラッパーは計測の入口を示すだけで、どのイベントの時間もそのコンポーネントの 1 つの集計に入る。
- `VvbcBegin` は入れ子の深さを数え、最も外側の呼び出しだけを数えて、計測対象なら開始時刻を返す
  （対象外と内側の呼び出しは -1）。同じ Behaviour 内で計測中に別の計測入口を直接呼んだ時間は
  外側の呼び出しに含まれ、二重計上されない。
  毎フレーム系イベント（`Update`、`FixedUpdate`、`LateUpdate`、`PostLateUpdate`、`*Stay`、
  `InputMove*`、`InputLook*`）は 16 回に 1 回（専用の回数で数える）、それ以外は全件を計測する。
- `VvbcEnd` は経過時間を集計し（サンプリング分は 16 倍の重みで推定合計に加える）、10 秒周期の締めが来たら
  `SendCustomEventDelayedFrames(_VvbcFlush, 1)` で次フレームにフラッシュを予約するので、
  ログ出力と文字列生成はどのイベントの計測区間にも入らない。
- 最初の周期の長さは 10 秒 + 起動時刻のマイクロ秒桁から作る 0〜10 秒のずれとし、同じ
  フレームで始まった Behaviour のフラッシュが同じフレームに集中しないようにする。
- `OnPostSerialization` のラッパーは計測開始前に `SerializationResult` を集計する。
- Manual Sync の Behaviour では `private new void RequestSerialization()` が要求回数を数えてから
  `base.RequestSerialization()` を呼ぶ。呼び出し箇所は変更しない。

ヘルパーは共有クラスにせず、各 Behaviour のブロックに同じ内容を持たせている。T# のプログラムが
読む型は主ソースのフォルダーとその下（と `Assets/` 下の `TsukimiShared` フォルダー）に限られ、
パッケージ内にはすべてのモジュールから見える置き場所がないため。Udon では共有型も各プログラムに
複製して埋め込まれるので、生成物の大きさは共有クラスの場合と変わらない。ヘルパーを変えるときは
全コピーを同じ内容にそろえる（テストは `FrameRateProfilerBehaviour.Tests.cs` が同じブロックを対象にする）。

計測は Behaviour ごとのローカル配列だけで完結し、Behaviour 間通信・`UdonSynced` フィールド・
毎フレームのログ・計測ループ内の文字列生成はない。例外は次節の送信履歴だけで、Manual Sync の
Behaviour が `FrameRateProfilerBehaviour` の配列へ送信ごとに直接書き込む（呼び出しは行わない）。

### ネットワークのつまり（CLOG）

`Networking.IsClogged` になった時点の、このクライアントの直前 1 秒と直前 10 秒の送信量（合計と
GameObject 別の上位 3 つ）、つまりの始まり・終わり・続いた時間を記録する（Issue #39、2026-12-12）。
実機のつまりは 0.25〜0.77 秒で解消し、10 秒集計の NET 行では、その瞬間の量が分からなかったため。

- **送信履歴**: `FrameRateProfilerBehaviour` が直近 128 回の送信（時刻、`byteCount`、送信した GameObject）
  を `sendLog`、`sendObjects` に持つ。Manual Sync の各 Behaviour は、最初の `OnPostSerialization` で
  1 回だけ `GameObject.Find("VVBC Frame Rate Profiler")` と `GetProgramVariable` でこの 2 つの配列を
  受け取り（`VvbcFindSink`）、以後は送信のたびに配列へ 3 要素を書く（`VvbcLogSend`）。送信ごとの
  Behaviour 間の呼び出しはない。プロファイラーのないシーンでは、探すのは 1 回だけで何も書かない。
- **検出**: (1) 各 Behaviour が送信の直後に `IsClogged` を読み、真なら次フレームにプロファイラーの
  `_VvbcClogged` を遅延イベントで呼ぶ（`by=send`）。(2) プロファイラーが FPS 行を出す 1 秒ごとの
  タイミングで `IsClogged` を読む（`by=poll`）。送信と送信の間に始まるつまり（Udon 以外の通信との
  合計で起きるもの）を拾うため。毎フレームの処理は増やしていない。
- **終わり**: つまりの間だけ、0.1 秒ごとの遅延イベント（`_ClogPoll`）で `IsClogged` を読み、偽に
  なったら終わりの行を出して止まる。つまりのない間は動かない。
- 集計と文字列生成はつまりの始まりと終わりの 2 回だけ行う（1 回あたり約 1,000 extern）。
- `by=poll` の始まりは実際より最大 1 秒遅い。`duration` はその分短く出る。
- 送信側の計測ブロック（`VvbcSerialized`、`VvbcFindSink`、`VvbcLogSend`）は `FrameRateProfilerBehaviour` の
  ブロックと同じ内容で、Manual Sync の 19 Behaviour すべてに入れる。入っていない Behaviour の送信は
  CLOG 行の送信量に含まれない（つまりの始まりと終わりは `by=poll` で記録される）。
- 対象は `OnPostSerialization` が呼ばれる Manual Sync の Behaviour の送信だけで、ネットワークイベント、
  VRChat 標準の物体同期、アバター、音声は含まない（NET 行と同じ）。

## 計測対象

`Packages/org.vvbc.core/Runtime` の T# Behaviour（`*.Tests.cs`・Editor コードを除く）を
走査し、次をイベント入口として計測した。

| 区分 | 判定 | 件数 |
|---|---|---|
| Unity / VRChat コールバック | `Start`、`Update` 系、`OnTrigger*`、`OnPlayer*`、`OnPickup*`、`Interact`、`Input*`、`OnOwnership*`、`OnPreSerialization`、`OnDeserialization`、`OnPostSerialization` など | 180 |
| `[NetworkCallable]`（`SendCustomNetworkEvent` の受信） | 属性 | 39 |
| UI から呼ばれるイベント | Prefab / シーンの `m_StringArgument`、Editor ビルダーの `"_…"` | 176 |
| カスタムイベント | `SendCustomEvent*` / `SendCustomEventDelayed*` の `nameof`・文字列、`…EventName` 定数（リスナー通知） | 164 |
| **合計** | **65 Behaviour / 559 イベント**（うち 1/16 サンプリング 20） | 559 |

- Behaviour（Program Asset）は 78。イベント入口を持たない 10 個（`BallAimSolverBehaviour`、
  `FairFoulFieldGeometryBehaviour`、`KnockPresetTableBehaviour`、`MatchBallQueryAdapterBehaviour`、
  `PitchCrossingBehaviour`、`RosterTestOperatorAuthorityBehaviour`、`StrikeZoneFrameBehaviour`、
  `TagContactFeedbackBehaviour`、`TargetBehaviour`、`VVBCConfigRootBehaviour`）は他の Behaviour から
  直接呼ばれるだけなので、その時間は呼び出し元イベントの計測値に含まれる。抽象基底
  `MatchBallQueryBehaviour`、`MatchOperatorAuthorityBehaviour` は単独のプログラムを持たない。
- 別 Behaviour からの直接メソッド呼び出し（クエリ・コマンド）は初期段階では個別計測しない。
  呼び出し元イベントの時間に含まれる。同じ Behaviour 内で計測対象イベントを直接呼んだ場合
  （例: `Start` から `_OnMatchChanged()`）は、外側の呼び出しの時間に含まれる（入れ子は数えない）。
- 同期: Manual 19、NoVariableSync 1（`MatchPresentationBehaviour`、変数同期なしのため NET 行なし）、
  Continuous 0。同期方式を宣言しない 4 Behaviour は同期変数を持たない。
- 計測できないもの: 各イベントの Udon 外のコスト（VRChat のイベントディスパッチ、PhysX、
  描画、シリアライズ処理そのもの）、`OnPostSerialization` が呼ばれない送信、受信側のバイト数。

### Behaviour 別イベント一覧

| Behaviour | Sync | Events (sampled 1/16 marked *) |
|---|---|---|
| AutomaticKnockBehaviour | Manual | Start, _StartController, OnOwnershipTransferred, _OwnerSettled, OnPreSerialization, OnPostSerialization, _RetrySerialization, OnDeserialization, RequestEdit, _RetryStateRequest, ResendState, _CheckCycle, _TryReserve, _OnSwingDue, _OnLaunchDue, _OnBallPresentationChanged, _OnBallGroundContact |
| AutomaticKnockButtonBehaviour | None | _Press |
| AutomaticKnockPanelBehaviour | None | Start, _OnTextsChanged, _OnKnockStateChanged, _Fly, _Liner, _Grounder, _EnsurePreset, _ResetValues, _SliderChanged, _Commit, _Tick |
| AutomaticKnockSetBehaviour | Manual | Start, OnDeserialization, OnPostSerialization, _RetrySerialization |
| BallBehaviour | Manual | Start, OnTriggerEnter, _RetryHolderGlove, OnPlayerLeft, _CheckHolderPresent, OnPickup, _ResolvePickupHand, OnDrop, OnPickupUseDown, OnPickupUseUp, FixedUpdate*, OnCollisionEnter, _CheckPendingOwnership, OnOwnershipTransferred, _RecheckOwnership, _ResolveCandidates, OnPreSerialization, OnPostSerialization, RetrySerialization, OnDeserialization, _ResolveOwnershipConflict, _LaunchWaitingHandPitch |
| BallPhantomBehaviour | None (not declared) | Start |
| BaseHighlightBehaviour | None | Start |
| BaseRunnerDisplayBehaviour | None | Start, _OnMatchChanged |
| BaseTouchDetectorBehaviour | None | Start, OnPlayerRespawn, _Poll, PostLateUpdate* |
| BaseZoneBehaviour | None | OnPlayerTriggerEnter, OnPlayerTriggerStay*, OnPlayerTriggerExit |
| BatBehaviour | Manual | Start, InputUse, OnDeserialization, OnOwnershipTransferred, OnAvatarChanged, _MotionReleaseFinished, _RecoverPickups, _GripEventsSettled, _StowTimerElapsed, ReceiveImpact, PlayRemoteImpact |
| BatBodyOwnershipBehaviour | None | OnOwnershipTransferred |
| BatContactBehaviour | None | Start, IgnorePlayerBatCollisions, BindMotion, Shutdown, OnOccupancyChanged, OnBallPitchStarted, OnBallPitchStopped, OnBatContactPose |
| BatGripBehaviour | None | OnPickup, ResolvePickup, OnDrop |
| BatMotionBehaviour | None | Start, PostLateUpdate* |
| BatSpawnSwitchBehaviour | None | Interact |
| BatterBoxBehaviour | None | Start, OnPlayerTriggerEnter, OnPlayerTriggerExit |
| BattingFeedbackBehaviour | None | Start, OnBallReset, OnFlightStarted, OnContactAccessLost, OnContactAccessGained, OnBatContactPose, Update*, OnContactConfirmed, OnFeedbackBatPose, OnFeedbackPreContact |
| BattingInfoPageBehaviour | None | Start |
| BattingOrderBehaviour | None | Start, _OnTeamNamesChanged, _OnRosterChanged, OnPlayerJoined, _OnMatchChanged |
| BattingPitcherBehaviour | Manual | Start, _StartController, OnOwnershipTransferred, _OwnerSettled, _CheckCycle, _BeginPreparation, Update*, _TryReserve, OnPreSerialization, OnPostSerialization, _RetrySerialization, OnDeserialization, _OnMotionDue, _OnReleaseDue, _OnCycleReady, _OnBallPresentationChanged, _OnBallGroundContact, RequestEdit, _RetryStateRequest, ResendState |
| CatcherAdapterBehaviour | None | Start |
| CountDisplayBehaviour | None | Start, _OnMatchChanged |
| DeadBallZoneBehaviour | None | OnTriggerEnter |
| FeedbackImpactAudioBehaviour | None | PlayRemoteImpact, PlayRemoteContact, OnCollisionEnter |
| FenceJumpZoneBehaviour | None | OnPlayerTriggerEnter, OnPlayerTriggerExit, OnDisable |
| FieldingBoardBehaviour | None | Start, _OnTeamNamesChanged, _OnTeamColorsChanged, _OnRosterChanged, OnPlayerJoined |
| GloveBehaviour | Manual | Start, OnDeserialization, OnOwnershipTransferred, PostLateUpdate*, CancelCalibration, OnPlayerRestored |
| GloveLockerBehaviour | None | Start, ToggleEquip, _CatchVolumeToggled, BeginAdjust, SetLeftHand, SetRightHand, ScaleDown, ScaleUp, ConfirmAdjust, CancelAdjust, _AutosaveTick |
| HomePageBehaviour | None | _OnPageShown, _OnPageHidden, _OnTextsChanged, _OnMatchChanged, _OnRosterChanged, _OnAuthorityChanged, _OnPerksChanged, _DrawChanges |
| HomePlateSetBehaviour | Manual | Start, OnDeserialization, OnPostSerialization, _RetrySerialization |
| ImageQueueBehaviour | None | _Ask, _Leave, _Next, _CheckTurn |
| InningScoreboardBehaviour | None | Start, _OnTeamNamesChanged, _OnMatchChanged |
| LandingIndicatorBehaviour | None | Start, OnDisable, _OnPerksChanged, _OnBallBattedFlightStarted, _OnBallGroundContact, _OnBallPresentationChanged, _OnBallPitchReleased, Update* |
| LocomotionBehaviour | None | InputMoveHorizontal*, InputMoveVertical*, InputJump, OnPlayerJoined, ActivateLocalPlayer, OnPlayerRespawn, OnDisable, OnEnable, FixedUpdate* |
| MachineVisibilitySwitchBehaviour | None | Start, Interact |
| MainMenuBehaviour | None | Start, _Close, OnPickup, Update*, OnDrop, _FlightEnded, _Reappear, PlayEffect |
| MainMenuSummonBehaviour | None | Start, InputLookVertical*, Update* |
| ManualPitchBehaviour | None | _OnPlateGrabbed, _OnPlateDropped, _OnPlateUseDown, _OnPlateUseUp, ResetReleasePlate, OnPlayerRestored, Start, OnPlayerTriggerEnter, OnPlayerTriggerExit, PostLateUpdate*, _OnPerksChanged, InputUse, RecallBall, HideReleaseDebug, InputLookVertical*, _RecordIdealTwistNow |
| ManualPitchControlSettingsBehaviour | Manual | Start, _CapChanged, OnDeserialization |
| ManualPitchPanelBehaviour | None | Start, OnManualPitchChanged, _OnMenuClick, ResetReleasePlate, _RubberContactToggled |
| MatchControllerBehaviour | Manual | Start, RequestInitializeMatch, RequestStartMatch, RequestEndMatch, RequestStartLive, RequestTime, RequestForceTime, RequestCorrection, RequestRuling, CommandAnswer, RequestEdit, EditAnswered, BallToPitcher, _OnBallPitchReleased, _PrepareCheck, _OnRosterChanged, OnPreSerialization, OnPostSerialization, _RetrySerialization, OnDeserialization, _RecoveryCheck, RequestRecoveryReset, OwnerNeedsState, ProvideState, ReportNoState, OnOwnershipTransferred |
| BackScreenMovieBehaviour | None | Start, _OnMatchChanged, _OnRosterChanged, _OnHomeRun, _Advance, _CountUp |
| BackScreenMovieBallAdapterBehaviour | None | Start, _OnBallPitchReleased |
| BackScreenIntroBehaviour | None | Start, _OnPlayerPicturesChanged |
| CrowdBehaviour | None | Start, _OnMatchChanged, _FollowMatch, _PostGameDecay, _Fade, _FlushReactions, _ReactionDone, _PlayStrikeout, _OrganDone, _StartGameEndInterlude, _ProbeLater |
| CrowdBallAdapterBehaviour | None | Start, _OnBallBattedFlightStarted, _OnBallPresentationChanged |
| CrowdSoundSettingsBehaviour | None | OnPlayerRestored, _AmbientChanged, _ReactionsChanged, _OrganChanged |
| MenuLanguageBehaviour | None | Start, _Register, OnPlayerRestored, OnLanguageChanged, _ChoiceToggled |
| MenuTextsBehaviour | None | Start, _OnLanguageSet, _Step |
| PracticeStartBehaviour | None | _OnPageShown, _OnPageHidden, _OnTextsChanged, _OnPitcherStateChanged, _OnKnockStateChanged, _OnPracticeDisplayChanged, _PlaceBullpen, _PlaceField, _MainBatting, _MainPitching, _MainFielding, _SideBatting, _SidePitching, _SideFielding, _EndConfirm, _CallBall |
| StadiumSettingsBehaviour | None | Start, OnPlayerRestored, _ModelToggled, _CrowdToggled |
| MatchEventReceiverBehaviour | Manual | Start, _OnMatchChanged, OnOwnershipTransferred, OnPostSerialization, _RetrySerialization, OnDeserialization, TagContactConfirmed |
| MatchPresentationBehaviour | NoVariableSync | PlayEffect |
| MatchTeamMetadataBehaviour | Manual | Start, RequestName, RequestColors, RequestLogo, OnPreSerialization, OnPostSerialization, _RetrySerialization, OnDeserialization, OnOwnershipTransferred, _RecoveryCheck, OwnerNeedsState, ProvideState, ReportNoState |
| PerkEffectsBehaviour | None | Start, _WaitForLocomotion, _OnPerksChanged |
| PerkInstanceRulesBehaviour | Manual | OnDeserialization, OnOwnershipTransferred |
| PerkPageBehaviour | None | Start, FindPerks, _OnPageShown, _OnPerksChanged, _OnBuildToggle, _Clear, _OnStageToggle |
| PerkPlayersPageBehaviour | None | _OnPageShown, OnPlayerJoined, OnPlayerLeft, _OnPerksChanged, _FindMissing |
| PerkRulesPageBehaviour | None | Start, FindRules, _OnPerkRulesChanged, _OnStageToggle, _Reset |
| PitchFadeBehaviour | None | Start, OnDisable, _OnPerksChanged, _OnBallPitchReleased, _OnBallGroundContact, _OnBallPresentationChanged, Update* |
| PitchSettingsBehaviour | None (not declared) | Start, _OnPitcherStateChanged, Update*, _ToggleRunning, _SetRandom, _SetSequence, _ShowDetails, _ShowControls, _SpeedDown, _SpeedUp, _SetOnEvent, _SetOnTimer, _Commit, _Row0, _Row1, _Row2, _Row3, _Row4, _Row5, _Row6, _Row7, _Row8, _Row9, _Up0, _Up1, _Up2, _Up3, _Up4, _Up5, _Up6, _Up7, _Up8, _Down0, _Down1, _Down2, _Down3, _Down4, _Down5, _Down6, _Down7, _Down8, _Course0, _Course1, _Course2, _Course3, _Course4, _Course5, _Course6, _Course7, _Course8, _Course9, _Course10, _Course11, _Course12, _Course13, _Course14, _Course15, _Course16, _Course17, _Course18, _Course19, _Course20, _Course21, _Course22, _Course23, _Course24 |
| PlayEventLogSyncBehaviour | Manual | Start, OnDeserialization, _OnMatchChanged, _OnContactsChanged, _OnBallPresentationChanged, _Flush, OnOwnershipTransferred |
| PlayerEventCollectorBehaviour | Manual | Start, OnEnable, OnDisable, _OnMatchChanged, _UnassignedCheck, _ResendCheck, OnPostSerialization, OnDeserialization |
| PlayerPerkBehaviour | Manual | Start, _OnPerkRulesChanged, OnPlayerRestored, OnDeserialization |
| PlayerPictureBehaviour | Manual | Start, OnDeserialization, OnPlayerRestored |
| PlayerPicturesBehaviour | None | Start, _OnMatchChanged, _OnRosterChanged, _OnRetryTime, OnPlayerRestored, _ShownToggled, _OnImageTurn, OnImageLoadSuccess, OnImageLoadError |
| PracticeGameStateBehaviour | Manual | Start, _OnMatchChanged, _OnBallPitchReleased, _OnBallPresentationChanged, OnDeserialization, OnOwnershipTransferred |
| ProductionMatchOperatorAuthorityBehaviour | Manual | Start, RequestTransfer, RequestClaim, RequestRelease, OnPlayerLeft, _CheckUmpirePresent, OnPreSerialization, OnPostSerialization, _RetrySerialization, OnDeserialization, OnOwnershipTransferred, _RecoveryCheck, OwnerNeedsState, ProvideState, ReportNoState |
| ProfilePageBehaviour | None | Start, _OnPageShown, _OnPageHidden, _OnTextsChanged, _OnPlayerPicturesChanged, _UrlEdited, _Use, _Cancel, _Remove, _RemoveTimeout, _HowTo |
| RosterGloveEquipmentBehaviour | None | Start, _OnMatchChanged, _OnRosterChanged, _RetryGlove |
| RosterManagerBehaviour | Manual | Start, _RequestTimeout, RequestRejected, RequestRole, RequestOrder, RequestOrderMove, RequestLiveLock, RequestLiveUnlock, OnPreSerialization, OnPostSerialization, _RetrySerialization, _RecoveryCheck, OwnerNeedsState, ProvideState, ReportNoState, OnOwnershipTransferred, OnPlayerLeft, _SweepAbsentPlayers, OnDeserialization |
| RosterPanelBehaviour | None | Start, OnEnable, _OnTabToggle, _OnRosterChanged, _OnAuthorityChanged, _DrawChanges, _Role0, _Role1, _Role2, _Role3, _Role4, _Role5, _Role6, _Role7, _Role8, _Role9, _Role10, _Role11, _Role12, _Role13, _Role14, _Role15, _Role16, _Role17, _Role18, _Role19, _Tp0, _Tp1, _Tp2, _Tp3, _Tp4, _Tp5, _Tp6, _Tp7, _Tp8, _Tp9, _Tp10, _Tp11, _Tp12, _Tp13, _Tp14, _Tp15, _Tp16, _Tp17, _Tp18, _Tp19, _Order0, _Order1, _Order2, _Order3, _Order4, _Order5, _Order6, _Order7, _Order8, _Order9, _Order10, _Order11, _Order12, _Order13, _Order14, _Order15, _Order16, _Order17, _Up0, _Up1, _Up2, _Up3, _Up4, _Up5, _Up6, _Up7, _Up8, _Up9, _Up10, _Up11, _Up12, _Up13, _Up14, _Up15, _Up16, _Up17, _Down0, _Down1, _Down2, _Down3, _Down4, _Down5, _Down6, _Down7, _Down8, _Down9, _Down10, _Down11, _Down12, _Down13, _Down14, _Down15, _Down16, _Down17, OnPlayerRespawn, _RespawnToTeam |
| StrikeZoneBehaviour | Manual | Start, OnOwnershipRequest, OnOwnershipTransferred, _RepairOwnership, OnPlayerLeft, _RepairDepartedOccupant, OnDeserialization, OnAvatarChanged, OnAvatarEyeHeightChanged |
| TagContactDetectorBehaviour | None | Start, _OnMatchChanged, _Poll, PostLateUpdate* |
| TeamProfilePanelBehaviour | None | _OnPageShown, _OnPageHidden, _OnTeamNamesChanged, _OnMatchChanged, _OnTextsChanged, _NameEdited0, _NameEdited1, _LogoEdited0, _LogoEdited1, _OnImageTurn, OnImageLoadSuccess, OnImageLoadError |
| TeleportGateBehaviour | None | Start, Interact, OnPlayerTriggerEnter |
| ThrowAimBehaviour | None | PostLateUpdate*, EndReleaseFeedback, InputGrab |
| TodayRecordBehaviour | Manual | Start, OnOwnershipTransferred, _OnMatchChanged, _OnBallPitchReleased, _OnBallBattedFlightStarted, _SendWhenFree, OnDeserialization |
| UmpireCallBehaviour | None | Start, _OnMatchChanged, _PlayQueued, _ClearText |
| UmpireCallEffectBehaviour | None | _Follow* |
| UmpireConsoleBehaviour | None | _Redraw, Start, _OnMatchChanged, _OnAuthorityChanged, _OnRosterChanged, _OnTeamNamesChanged, _OnEventLogChanged, _ClaimTimeout, _NoticeEnd, _ResetDisarm, _AnswerForTest, _EditTimeout |
| UmpireConsoleButtonBehaviour | None | _Press, _Submit |
| UmpireEngineBehaviour | Manual | Start, _OnMatchChanged, _OnContactsChanged, _OnBallPresentationChanged, _OnBallPitchReleased, _OnBallBattedFlightStarted, _OnBallGroundContact, _Pass, _Track, OnOwnershipTransferred, RequestClearReviews, OnPostSerialization, _RetrySerialization, OnDeserialization, _OnDeadBallZoneEntered |
| UmpirePitchReporterBehaviour | None | Start, _OnPitchCrossingResult, _OnPitchPlateReached, _PlateTimeout, _Report |
| UnifiedMenuNavigationBehaviour | None | Start, _OnCategoryToggle, _OnPageToggle, _OnMenuSummoned, _OnMenuShown, _OnMenuHidden |
| WorldSettingsBehaviour | None | OnPlayerJoined |

## ログ形式

すべて `[VVBC-PROF]` で始まり、`key=value` を空白で区切る。時刻は `Time.realtimeSinceStartupAsDouble`
（秒）、数値は小数点 `.` 固定（クライアントのロケールに依存しない）。`obj` はスペースを `_` に
置換した GameObject 名、`id` はインスタンス ID（同名オブジェクトの区別用）。

```text
[VVBC-PROF] type=META rt=12.345 format=3 mode=profiling build=<buildLabel>
[VVBC-PROF] type=TIMER api=realtimeSinceStartupAsDouble rounds=1000 read_us=… min_step_us=… pair_us=… empty_event_us=…
[VVBC-PROF] type=FPS t=120.004 rt=132.349 dt=1.003 frames=90 fps=89.73 avg_frame_ms=11.14 max_frame_ms=14.20
[VVBC-PROF] type=CPU t0=110.001 t1=120.017 component=BallBehaviour obj=Ball id=-41234 calls=541 samples=73 total_ms=88.412 avg_us=163.4 max_us=601.4
[VVBC-PROF] type=HITCH frame=4212 start_ms=67310.844 end_ms=67376.771 frame_ms=65.927
[VVBC-PROF] type=NET t0=110.001 t1=120.017 component=BallBehaviour obj=Ball id=-41234 sync=manual requests=18 serializations=17 successes=17 failures=0 bytes=2592 avg_bytes=152.5 max_bytes=180
[VVBC-PROF] type=CLOG rt=4211.532 action=start by=send sources=9 sent_1s=8650 sends_1s=4 top_1s=MatchManager:3136,EventReceiver:2264,PracticeState:2112 sent_10s=21480 sends_10s=14 top_10s=MatchManager:9408,EventReceiver:6792,EventLog:2240
[VVBC-PROF] type=CLOG rt=4212.044 action=end duration=0.512 sent_clog=1120 sends_clog=1 top_clog=EventLog:1120
```

| type | 間隔 | 内容 |
|---|---|---|
| META | 起動時 1 回 | 形式バージョン（3 = CPU 行はコンポーネント単位、SPIKE なし。2 = イベント別・`kind`・SPIKE あり）、`buildLabel`（Inspector で入力。Git コミットなど） |
| TIMER | 起動時 1 回 | タイマー 1 回の読み取り時間、最小刻み、`VvbcBegin`/`VvbcEnd` 1 組のコスト、空イベントの計測値（計測バイアス） |
| FPS | 1 秒 | `t` 計測開始からの経過、`rt` 絶対時刻（CPU 行と突き合わせ用）、`dt` 実経過、フレーム数、平均 FPS、平均・最大フレーム時間 |
| CPU | 10 秒 | コンポーネント 1 行。周期 `t0`〜`t1` の最も外側の呼び出し回数 `calls`（非サンプリング分も含む）、計測サンプル数 `samples`、推定合計時間 `total_ms`（サンプリング分は 16 倍）、1 呼び出しあたりの平均 `avg_us`（`total_ms / calls`）、計測した呼び出しの最大 `max_us`。周期内に呼ばれなかった Behaviour は出力しない |
| NET | 10 秒 | 要求（`RequestSerialization` 呼び出し）回数、`OnPostSerialization` 回数、成功・失敗、`byteCount` の合計・平均・最大 |
| HITCH | 1 秒（FPS 行と同時） | 30 ms 以上かかったフレーム。`frame`、`start_ms`〜`end_ms`（前回と今回の `Update` の時刻）、`frame_ms` |
| CLOG | つまりの始まりと終わり | `action=start`: 検出の経路 `by`（`send` 送信の直後 / `poll` 1 秒ごとの確認）、送信履歴に登録済みの GameObject 数 `sources`、直前 1 秒・10 秒の送信 B（`sent_1s`、`sent_10s`）と回数（`sends_*`）、GameObject 別の上位 3 つ（`top_*=名前:B,...`、なければ `none`）。`action=end`: 続いた時間 `duration`（秒、0.1 秒刻みの確認）と、つまりの間の送信（`*_clog`）。窓が履歴の 128 回より長いときは `truncated_*=1` が付き、値は下限になる。上の例の数値は形式の例で実測値ではない |

CPU / NET 行は、その Behaviour のいずれかのイベントが計測された後にしか締められない。
イベントが止まった Behaviour の最後の周期は、次のイベントまで出力されない（`t1 - t0` が 10 秒より
長い行はその結果）。FPS は `Update` ごとの実時間差から計算するアプリケーションのフレームレートで、
HMD の再投影（モーションスムージング等）による表示フレームレートではない。

### 詳細計測（廃止）

2026-12-04 に負荷の大きい 11 Behaviour へ追加したメソッド単位のセクション計測と SPIKE 行は、
短時間で巨大なログになるため 2026-12-05 に廃止し、全 Behaviour をコンポーネント単位の 1 行にそろえた。
内訳が必要なときは、Unity / ClientSim のプロファイラや T# の命令数（`Tools/VVBC.Toolchain/perf`）で調べる。
HITCH（`FrameRateProfilerBehaviour`、30 ms 以上のフレーム）は残している。

## 切り替え方法

1. Unity: **Edit > Project Settings > Player > PC, Mac & Linux Standalone > Other Settings >
   Scripting Define Symbols** に `VVBC_PROFILING` を追加して Apply（外すと OFF）。
2. Unity が C# を再コンパイルした後、Tsukimi が define の変化を検知し、`#if` の枝が変わる
   プログラムを自動で再コンパイルする（`Library/TsukimiCode/defines.txt` に記録）。Console に
   `Compiled <N> Tsukimi program(s).` が出るまで待つ。出ない場合は **TsukimiCode > Compile All
   Tsukimi Programs**。
3. `FrameRateProfilerBehaviour` を置いた開発用シーンでビルド & テスト / アップロードする。

Tsukimi は `EditorUserBuildSettings.activeScriptCompilationDefines`（アクティブなビルドターゲットの
define）で `#if` を読む。Android など別ターゲットへ切り替えるときは、そのターゲットの define も
設定する。Tsukimi MCP の `inspect` / `test` はプロジェクトの define を読まず `VVBC_PROFILING` を
未定義として扱う（`TUKI0126` 警告が出るのは想定どおり）。

**現在の運用:** 開発プロジェクトは `VVBC_PROFILING` を定義した状態（Standalone / Android）で
開発・コミットする。`ProjectSettings/ProjectSettings.asset` と Program Asset は ON でコンパイルされた
ものになり、パッケージに含まれる Program Asset にも計測コードが入る。切り替えのたびの全プログラム
再コンパイル（20〜30 分）を避けるため。本番ワールドのアップロード手順を導入するときに、define を
外して Program Asset を作り直した OFF のブランチを用意する。

## OFF 時に計測コードが残らないことの検証

2026-12-04、Tsukimi 0.10.2 で Unity がコンパイルした Program Asset（`optInsnAfter` / `optExternAfter` /
`optBytesAfter`、最適化後）を比較した。A = 導入前（`HEAD` = `4d1fafa`）、B = 導入後・`VVBC_PROFILING` 未定義、
C = 導入後・定義あり。

| | 命令数 | Extern 数 | バイト数 |
|---|---:|---:|---:|
| A（導入前、74 プログラム） | 1,933,080 | 434,043 | 15,254,396 |
| B（OFF、74 プログラム） | 1,933,080 | 434,043 | 15,254,396 |
| C（ON、同じ 74 プログラム） | 1,884,231（−2.5%） | 415,542（−4.3%） | 14,833,556（−2.8%） |
| C の `FrameRateProfilerBehaviour`（追加分） | 1,228 | 242 | 9,524 |

- **A = B:** OFF でコンパイルした 74 個の Program Asset は、`sourceFingerprint` を除いて `HEAD` と
  バイト単位で同一（`udonAssembly`・命令数・Extern 数・同期設定を含む）。変更した 78 ファイルを
  `VVBC_PROFILING` 未定義でプリプロセスした結果も `HEAD` と一致する。`FrameRateProfilerBehaviour` は
  OFF ではイベントを持たない空プログラム（0 命令）。
- **C − A:** 計測ブロックを持つ 64 プログラムのうち 55 個は増加（中央値 +22%）。小さなプログラムほど
  比率が大きい（例: `BatBodyOwnershipBehaviour` 85 → 1,130、`AutomaticKnockButtonBehaviour` 107 → 1,133）。
  絶対数の最大は `GloveLockerBehaviour` +7,096（+14.8%）。イベント入口のない 10 プログラムは A と同じ。
- **ON で減るプログラムがある:** 9 個は ON のほうが命令数が少ない（`PerkPanelBehaviour` 115,829 → 47,481、
  `PerkEffectsBehaviour` 134,689 → 105,209、`RosterPanelBehaviour` 73,228 → 46,853、
  `UmpirePitchReporterBehaviour`、`InningScoreboardBehaviour`、`BatBehaviour`、`GloveBehaviour`、
  `PitchFadeBehaviour`、`LandingIndicatorBehaviour`）。最適化前の命令数から減っており、差のほとんどは
  呼び出し時の局所変数退避（`__recStack` / `__recSp`）である（`PerkPanelBehaviour` の `__recStack` 出現数
  13,291 → 4,618）。イベント本体を private メソッドへ移したことで T# が生成する退避コードが変わるため。
  **これらのプログラムでは ON の計測値が OFF の実行時間より小さく出る可能性がある**。合計で C が A より
  小さいのはこの 9 個による。
- **詳細計測（2026-12-04 追加、2026-12-05 廃止）:** 上の C は標準計測だけの値。[詳細計測](#詳細計測)の 11 プログラムは
  さらに増え、合計は 1,906,328 命令（A 比 −1.4%）。導入前比で `BatMotionBehaviour` +18%、
  `BattingPitcherBehaviour` +15%、`PracticeGameStateBehaviour` +14%、`MatchEventReceiverBehaviour` +13%、
  `BallBehaviour` +12%、`BaseTouchDetectorBehaviour` +12%、`UmpireEngineBehaviour` +7%、`BattingFeedbackBehaviour`
  +4%、`BatContactBehaviour` +3%、`TagContactDetectorBehaviour` −8%、`UmpirePitchReporterBehaviour` −36%。
  ほかの 64 プログラムは標準計測のときと同一。OFF のソースは導入前と同一のまま。
- MCP `inspect`（`#define VVBC_PROFILING` を付けたソース）では全 75 プログラムが警告・エラーなしで
  コンパイルできる。MCP は `VVBC_PROFILING` を未定義として扱うので、ON の検査にはソースの先頭に
  `#define` を付けて渡した。
- タイマー: `Time.realtimeSinceStartupAsDouble` は Udon で使える（`Stopwatch` の `Frequency` は Udon に
  公開されていない）。分解能と `VvbcBegin` / `VvbcEnd` 1 組のコストは機種と Udon VM に依存するので、
  実機の TIMER 行で確認する。Editor / MCP の値は実機の代わりにならない。

## 実機（PCVR）での計測手順

1. 開発用シーン（例: `Assets/VirtualVenueBaseballComponents/Scene/Ballpark.unity`）に `FrameRateProfilerBehaviour` を
   置いた GameObject を 1 つ用意し、`buildLabel` に `git rev-parse --short HEAD` の値と
   `on` などの識別を入れる。本番用シーン・`org.vvbc.core` の Prefab / Samples には置かない。
2. `VVBC_PROFILING` が定義されていること（現在の既定）と、T# の再コンパイルが完了していることを確認する。
3. VRChat の Debug ログを残すため、VRChat を `--enable-debug-gui --enable-sdk-log-levels
   --enable-udon-debug-logging` 付きで起動する（Steam の起動オプション、または Build & Test の
   VRChat Client 設定）。`Debug.Log` は既定でも `output_log` に書かれるが、Udon の例外も残すため
   推奨。
4. Build & Test（ローカル）またはテスト用ワールドとしてアップロードし、PCVR で参加する。
   計測したい操作（投球・送球・打撃・移動・試合進行）を行い、操作の時刻をメモする。
5. 同じ PC・同じ HMD 設定で、OFF のビルドでも同じ手順を行い FPS を比較する（ON/OFF の差が
   計測自体の負荷）。マルチプレイの通信量は複数クライアントで行う。
6. `%USERPROFILE%\AppData\LocalLow\VRChat\VRChat\output_log_YYYY-MM-DD_HH-MM-SS.txt` を回収する。

### 分析時の注意

- `grep "[VVBC-PROF]"` で抽出する。各行の前に VRChat のタイムスタンプとログレベルが付く。
  1 回の起動で 1 ファイル。ワールドを入り直すと META / TIMER が再度出る（`rt` は起動からの時刻）。
- `avg_us` / `max_us` は Udon 内の経過時間で、`VvbcBegin`/`VvbcEnd` の呼び出しオーバーヘッド
  （TIMER 行の `empty_event_us`）を含む。数 µs 以下の差は信頼できない。T# の命令数・Extern 数
  （本書の比較表、`Tools/VVBC.Toolchain/perf`）を補助指標にする。
- 計測 ON ではラッパー追加により T# の最適化（インライン化など）が変わり得る。関数別の値は
  元の処理の正確な実行時間と断定しない。FPS 差は ON/OFF の同条件比較で評価する。
- 入れ子: 同じ Behaviour 内から直接呼ばれた計測対象イベントの時間は、外側の呼び出しの時間にだけ
  含まれる（二重計上されない）。別の Behaviour を直接呼んだ時間は呼び出し元にも含まれるので、
  コンポーネントの行を単純に合計すると、その分は二重に数えられる。
- サンプリング（*）のイベントは 16 回に 1 回しか時間を測らないので、`total_ms` は推定値で、
  `max_us` は標本中の最大。取りこぼした最悪値はあり得る。
- 周期内に計測入口が呼ばれなかった Behaviour は CPU 行が出ない（欠損ではない）。
- CLOG 行は、そのクライアント自身の送信だけを数える。`sources=0` は、送信履歴に書く Behaviour が
  まだ 1 つも送信していないか、送信側の計測ブロックが送信履歴に対応していないことを示す。
  つまりを決めるのが短い窓か長い窓かは、`sent_1s` と `sent_10s` をつまりのない区間の NET 行と比べて判断する。
- NET の `bytes` は `OnPostSerialization` の `byteCount`（送信側 1 回分）で、受信側の通信量ではない。
  `requests` と `serializations` は別物で、要求がまとめられると `serializations` が少なくなる。
