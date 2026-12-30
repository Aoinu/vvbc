using TMPro;
using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// The fielding place of the tutorial (docs/development/tutorial.md): opening the menu, fitting the
// glove, catching, throwing to a base and to a player. Reads the menu, the glove and the partner;
// writes no setting. Ticked by TutorialBehaviour while the local player is in the place.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class TutorialFieldingBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "TutorialFieldingBehaviour", "none" };
    private double[] _vvbcStats = new double[14];
    private int _vvbcDepth;
    private double _vvbcWeight;
    // Counts an outermost call; returns the start time when it is timed (sampled events: one call in 16), else -1.
    private double VvbcBegin(bool sampled)
    {
        _vvbcDepth++;
        if (_vvbcDepth > 1) return -1.0;
        _vvbcStats[8] += 1.0;
        _vvbcWeight = 1.0;
        if (sampled)
        {
            double count = _vvbcStats[13] + 1.0;
            _vvbcStats[13] = count;
            if (((int)count & 15) != 1) return -1.0;
            _vvbcWeight = 16.0;
        }
        return Time.realtimeSinceStartupAsDouble;
    }
    private void VvbcEnd(double start)
    {
        _vvbcDepth--;
        if (start < 0.0) return;
        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = now - start;
        _vvbcStats[9] += 1.0;
        _vvbcStats[10] += elapsed;
        _vvbcStats[11] += elapsed * _vvbcWeight;
        if (elapsed > _vvbcStats[12]) _vvbcStats[12] = elapsed;
        if (_vvbcStats[1] == 0.0)
        {
            // First period: spread the flushes of Behaviours that start in the same frame.
            _vvbcStats[0] = start;
            _vvbcStats[1] = now + 10.0 + (now * 100000.0) % 10.0;
        }
        else if (now >= _vvbcStats[1])
        {
            // Log one frame later, outside every measured interval.
            _vvbcStats[1] = now + 10.0;
            SendCustomEventDelayedFrames(nameof(_VvbcFlush), 1);
        }
    }
    // Writes one CPU line for the component (and one NET line), then starts the next period.
    public void _VvbcFlush()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        string head = " t0=" + VvbcFixed(_vvbcStats[0], 3) + " t1=" + VvbcFixed(now, 3) + " component=" + _vvbcNames[0]
            + " obj=" + gameObject.name.Replace(' ', '_') + " id=" + gameObject.GetInstanceID();
        double calls = _vvbcStats[8];
        if (calls > 0.0)
        {
            Debug.Log("[VVBC-PROF] type=CPU" + head + " calls=" + (int)calls + " samples=" + (int)_vvbcStats[9]
                + " total_ms=" + VvbcFixed(_vvbcStats[11] * 1000.0, 3)
                + " avg_us=" + VvbcFixed(_vvbcStats[11] / calls * 1000000.0, 1)
                + " max_us=" + VvbcFixed(_vvbcStats[12] * 1000000.0, 1));
            for (int k = 8; k < 13; k++) _vvbcStats[k] = 0.0;
        }
        _vvbcStats[0] = now;
        _vvbcStats[1] = now + 10.0;
    }
    // Culture-independent fixed-point text (a client locale may use a decimal comma).
    private static string VvbcFixed(double value, int digits)
    {
        long scale = digits >= 3 ? 1000L : digits == 2 ? 100L : 10L;
        bool negative = value < 0.0;
        long scaled = (long)((negative ? -value : value) * scale + 0.5);
        long whole = scaled / scale;
        string fraction = ((int)(scaled - whole * scale)).ToString();
        while (fraction.Length < digits) fraction = "0" + fraction;
        return (negative ? "-" : "") + ((int)whole).ToString() + "." + fraction;
    }
#endif
    public const int StepMenu = 0;
    public const int StepGlove = 1;
    public const int StepCatch = 2;
    public const int StepBase = 3;
    public const int StepPlayer = 4;

    public const int PageMenu = 0;
    public const int PageMenuDesktop = 1;
    public const int PageGlove = 2;
    public const int PageCatch = 3;
    public const int PageBase = 4;
    public const int PagePlayer = 5;
    // For a player whose grip works the other way round (the "Swap what the grip aims at" setting).
    public const int PageBaseHeld = 6;
    public const int PagePlayerFree = 7;
    public const int PageDone = 8;

    // As many failures in a row bring the reason up.
    public const int HintAfter = 3;

    public TutorialPanelBehaviour panel;
    public TextMeshProUGUI doneAsk;
    [Tooltip("The room: moves the player to the next place.")]
    public UdonBehaviour room;

    [Header("Scene (wired by the menu's Connect)")]
    public VVBC.Menu.UnifiedMenuNavigationBehaviour menu;
    public FieldingPlayerSettingsBehaviour settings;

    [Header("Partner (made when the player first comes in)")]
    public GameObject partsPrefab;
    [Tooltip("The partner's body: an AiActor prefab with an avatar.")]
    public GameObject bodyPrefab;
    public Transform throwSpot;
    public Transform baseSpot;
    public Transform nearSpot;

    [HideInInspector] public TutorialPartnerBehaviour partner;

    private GloveBehaviour _glove;
    private bool _here;
    private bool _opened;
    private bool _fitting;
    private int _caught;
    private int _failed;
    private int _fails;

#if VVBC_PROFILING
    private void Start()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Start()
#else
    private void Start()
#endif
    {
        // Desktop players cannot throw: letting go drops the ball.
        if (!TutorialPlayer.InVr()) panel.SetStepCount(StepBase);
    }

    // ---- The partner (this client only) ----

#if VVBC_PROFILING
    public void _EnsureParts()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_EnsureParts();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_EnsureParts()
#else
    public void _EnsureParts()
#endif
    {
        if (partner != null || partsPrefab == null || bodyPrefab == null) return;
        GameObject parts = Instantiate(partsPrefab);
        Place(parts.transform, transform);
        partner = parts.GetComponentInChildren<TutorialPartnerBehaviour>(true);
        GameObject body = Instantiate(bodyPrefab);
        Place(body.transform, parts.transform);
        partner.body = body.GetComponentInChildren<AiActorBehaviour>(true);
        partner.aim.partner = body.transform;
    }

    private void Place(Transform part, Transform parent)
    {
        part.SetParent(parent, false);
        part.localPosition = Vector3.zero;
        part.localRotation = Quaternion.identity;
    }

    // ---- From the room ----

#if VVBC_PROFILING
    public void _Enter()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Enter();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Enter()
#else
    public void _Enter()
#endif
    {
        _here = true;
        _OnStep();
    }

#if VVBC_PROFILING
    public void _Leave()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Leave();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Leave()
#else
    public void _Leave()
#endif
    {
        _here = false;
        if (partner != null) partner._Stop();
    }

#if VVBC_PROFILING
    public void _Tick()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Tick();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Tick()
#else
    public void _Tick()
#endif
    {
        if (partner != null)
        {
            CopyGripSettings();
            partner._Tick();
        }
        if (!panel.restored || panel.finished || panel.completing) return;
        if (panel.step == StepMenu) TickMenu();
        else if (panel.step == StepGlove) TickGlove();
        else if (panel.step == StepCatch) TickCatch();
        else TickThrow();
    }

    // The tutorial's ThrowAim follows the player's own settings, read from the field's.
    private void CopyGripSettings()
    {
        if (settings == null || settings.throwAim == null || partner.aim == null) return;
        bool inverted = settings.throwAim.invertTargetMode;
        partner.aim.triggerReleaseDisabled = settings.throwAim.triggerReleaseDisabled;
        if (partner.aim.invertTargetMode == inverted) return;
        partner.aim.invertTargetMode = inverted;
        if (!panel.finished) panel.ShowPage(PageOf(panel.step));
    }

    private bool Inverted()
    {
        return settings != null && settings.throwAim != null && settings.throwAim.invertTargetMode;
    }

    // ---- Steps ----

    public int PageOf(int step)
    {
        if (step == StepMenu) return TutorialPlayer.InVr() ? PageMenu : PageMenuDesktop;
        if (step == StepBase) return Inverted() ? PageBaseHeld : PageBase;
        if (step == StepPlayer) return Inverted() ? PagePlayerFree : PagePlayer;
        return step == StepGlove ? PageGlove : PageCatch;
    }

#if VVBC_PROFILING
    public void _OnStep()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnStep();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnStep()
#else
    public void _OnStep()
#endif
    {
        _opened = false;
        _fitting = false;
        _fails = 0;
        if (panel.finished) ShowDone();
        else panel.ShowPage(PageOf(panel.step));
        if (!_here || !panel.restored) return;
        if (panel.finished || panel.step < StepCatch)
        {
            if (partner != null) partner._Stop();
        }
        if (panel.finished || panel.step == StepMenu) return;
        WearGlove();
        if (panel.step == StepGlove)
        {
            // A player on a team has the glove the roster gives; it cannot always be fitted.
            if (_glove != null && !_glove.IsCalibrationAllowed()) panel.Next();
        }
        else StartPartner();
    }

    private void ShowDone()
    {
        doneAsk.text = texts[panel.IsDone(panel.stepCount - 1) ? panel.stepCount > StepBase ? TextDone : TextDoneCatch : TextNext];
        panel.ShowPage(PageDone);
    }

    public void WearGlove()
    {
        if (_glove == null) _glove = TutorialPlayer.Glove();
        if (_glove != null && !_glove.equipped && !_glove.IsAutomaticEquipment()) _glove.SetEquipped(true);
    }

    private void StartPartner()
    {
        if (partner == null) return;
        Remember();
        if (panel.step == StepCatch) partner._Begin(TutorialPartnerBehaviour.ModeThrow, throwSpot.position);
        else partner._Begin(TutorialPartnerBehaviour.ModeReceive, panel.step == StepBase ? baseSpot.position : nearSpot.position);
    }

    private void Remember()
    {
        bool catching = panel.step == StepCatch;
        _caught = catching ? partner.playerCaught : partner.partnerCaught;
        _failed = catching ? partner.playerMissed : partner.partnerMissed;
    }

    // Opened, then closed.
    private void TickMenu()
    {
        if (menu == null) return;
        bool shown = menu.MenuShown();
        if (shown) _opened = true;
        panel.SetTodo(_opened ? 1 : 0);
        if (_opened && !shown)
        {
            panel.SetTodo(2);
            panel.Complete();
        }
    }

    // Fitted, or left as it was: both end the fitting.
    private void TickGlove()
    {
        if (_glove == null)
        {
            WearGlove();
            if (_glove == null) return;
        }
        bool fitting = _glove.IsCalibrating();
        if (fitting) _fitting = true;
        if (_fitting && !fitting)
        {
            panel.SetTodo(4);
            panel.Complete();
            return;
        }
        panel.SetTodo(fitting ? 3 : MenuStep());
    }

    private int MenuStep()
    {
        if (menu == null || !menu.MenuShown()) return 0;
        return menu.CurrentPage() == VVBC.Menu.UnifiedMenuNavigationBehaviour.PageGlove ? 2 : 1;
    }

    private void TickCatch()
    {
        if (!Playing()) return;
        if (partner.playerCaught != _caught)
        {
            Remember();
            Good("");
        }
        else if (partner.playerMissed != _failed)
        {
            Remember();
            Bad(TextHintCatch);
        }
    }

    private void TickThrow()
    {
        if (!Playing()) return;
        bool toPlayer = panel.step == StepPlayer;
        if (partner.partnerCaught != _caught)
        {
            Remember();
            if (partner.aimedAtPlayer == toPlayer) Good(Mathf.RoundToInt(partner.throwKmh).ToString() + " km/h");
            else Bad(TextHintRelease);
        }
        else if (partner.partnerMissed != _failed)
        {
            Remember();
            Bad(partner.tooSlow || partner.aimedAtPlayer == toPlayer ? TextHintThrow : TextHintRelease);
        }
    }

    // The parts can come after the step (the first time in the room).
    private bool Playing()
    {
        if (partner == null) return false;
        if (partner.Mode() != TutorialPartnerBehaviour.ModeOff) return true;
        WearGlove();
        if (_glove != null && _glove.equipped) StartPartner();
        return false;
    }

    private void Good(string text)
    {
        _fails = 0;
        if (panel.Fill(text)) panel.Complete();
    }

    private void Bad(int hint)
    {
        _fails++;
        if (_fails < HintAfter) return;
        // The grip aims at the other kind: held for one of the two, let go for the other.
        if (hint == TextHintRelease && (panel.step == StepPlayer) != Inverted()) hint = TextHintHold;
        panel.SetHint(texts[hint]);
    }

#if VVBC_PROFILING
    public void _OnNext()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnNext();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnNext()
#else
    public void _OnNext()
#endif
    {
        if (room != null) room.SendCustomEvent(TutorialPlayer.InVr() ? "_ToBatting" : "_ToPerks");
    }

#if VVBC_PROFILING
    public void _OnTextsChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnTextsChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnTextsChanged()
#else
    public void _OnTextsChanged()
#endif
    {
        if (panel.finished) ShowDone();
    }
}
