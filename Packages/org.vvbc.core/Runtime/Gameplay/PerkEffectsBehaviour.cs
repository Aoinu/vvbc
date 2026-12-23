using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;
using VVBC.Locomotion;

// Applies the local player's perks to the game (docs/development/player-perks.md), on the
// `PerkEffects` child of VVBCPlayerObjectTemplate. It acts only on the client that owns the
// PlayerObject, so a remote player's perks are never applied a second time: their effects reach
// others through the existing synchronized results (batted ball, catch, ...).
//
// Runs only on _OnPerksChanged (and once at Start, which switches the perk-managed assists off
// for the empty selection); nothing runs per frame. Every value is computed from the selection
// and a base taken once before the first change, never from the previous value:
//   Bat Motion   Homing rate (0 / 25 / 50 / 75 %) and Bunt on/off; nothing else of the batting
//                settings is touched.
//   Glove        catch radius multiplier (on the authored trigger radius, before glove scale).
//   Locomotion   speed multiplier = base multiplier x Max Speed factor (Locomotion scales the
//                acceleration with it); acceleration multiplier = base x Acceleration factor;
//                initial speed = base x Initial Speed factor, capped by the Max Speed Debuff;
//                JumpImpulse = base impulse x sqrt(Jump Height factor), set through Locomotion
//                so the jump lockout and landing cooldown keep working.
// Pitch Fade and the Landing Indicator sit on every HomePlate and follow the local player's
// perks themselves. What was applied is reported back to PlayerPerkBehaviour for display.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class PerkEffectsBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "PerkEffectsBehaviour", "none" };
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
    [Header("References (inside the PlayerObject template)")]
    public PlayerPerkBehaviour perks;
    public BatMotionBehaviour batMotion;
    public GloveBehaviour glove;
    [Header("Scene")]
    [Tooltip("The scene's Locomotion. Set on the template instance in the scene; empty = running perks are not applied.")]
    public LocomotionBehaviour locomotion;

    private bool _battingApplied;
    private float _appliedHomingRate;
    private bool _appliedBunt;
    private float _appliedBattedTop = -1f, _appliedBattedCap = -1f, _appliedGamma = -1f, _appliedWidthOffset = -1f;
    private float _appliedEarlyYaw = -1f, _appliedLateYaw = -1f, _appliedTimingWindow = -1f;
    private float _appliedCatchMultiplier = 1f;
    private bool _speedBaseCaptured;
    private float _baseSpeedMultiplier = 1f;
    private float _baseAccelerationMultiplier = 1f;
    private float _baseInitialSpeed;
    private float _baseMaximumSpeed;
    private float _baseAcceleration;
    private float _baseEffectiveInitialSpeed;
    private float _appliedSpeedFactor = 1f;
    private float _appliedAccelerationFactor = 1f;
    private float _appliedInitialMultiplier = -1f;
    private float _appliedInitialCap = -1f;
    private float _baseJumpImpulse = -1f;
    private float _appliedJumpFactor = 1f;
    private float _appliedFenceImpulse;
    private int _locomotionWaits;

#if VVBC_PROFILING
    void Start()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Start()
#else
    void Start()
#endif
    {
        if (perks != null) perks.AddChangeListener(GetComponent<UdonBehaviour>());
        if (glove != null) glove.SetEquipListener(GetComponent<UdonBehaviour>());
        Apply();
        ApplyFielding();
        if (AppliesHere() && locomotion != null && !(locomotion.GetJumpImpulse() > 0f))
            SendCustomEventDelayedSeconds(nameof(_WaitForLocomotion), 1f);
    }

    // Locomotion activates the local player a frame after joining; until then it has no jump
    // impulse to report or scale. Applies again once it has (a few tries, then gives up).
#if VVBC_PROFILING
    public void _WaitForLocomotion()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_WaitForLocomotion();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_WaitForLocomotion()
#else
    public void _WaitForLocomotion()
#endif
    {
        if (locomotion == null) return;
        if (locomotion.GetJumpImpulse() > 0f) { Apply(); return; }
        if (_locomotionWaits++ < 10) SendCustomEventDelayedSeconds(nameof(_WaitForLocomotion), 1f);
    }

#if VVBC_PROFILING
    public void _OnPerksChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnPerksChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnPerksChanged()
#else
    public void _OnPerksChanged()
#endif
    {
        Apply();
    }

    // The glove's worn state decides whether the local player fields: Locomotion then runs on
    // its fielder profile (docs/development/locomotion.md#profiles). Not a perk, but this is the
    // root program that sees both the glove and Locomotion.
#if VVBC_PROFILING
    public void _OnGloveEquippedChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnGloveEquippedChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnGloveEquippedChanged()
#else
    public void _OnGloveEquippedChanged()
#endif
    {
        ApplyFielding();
    }

    public void ApplyFielding()
    {
        if (AppliesHere() && glove != null) ForwardFielding(glove.equipped);
    }

    private void ForwardFielding(bool gloveWorn)
    {
        if (locomotion != null) locomotion.SetFielding(gloveWorn);
    }

    public bool AppliesHere()
    {
        return perks != null && perks.CanEdit();
    }

    public void Apply()
    {
        if (!AppliesHere()) return;
        ApplyAt(JumpGravity());
    }

    // gravity (m/s²) is used only for the reported jump height.
    public void ApplyAt(float gravity)
    {
        if (!AppliesHere()) return;
        ApplyOwned(gravity);
    }

    // The application itself, for the owner's client (AppliesHere checked by the callers).
    private void ApplyOwned(float gravity)
    {
        if (perks == null) return;
        ApplyBatting(perks.GetHomingRate(), perks.IsFlagOn(PerkCatalog.AbilityBunt));
        ApplyCatch(perks.GetFactor(PerkCatalog.AbilityCatchRadius));
        ApplyRunning(gravity);
        perks._NotifyStatsChanged();
    }

    // ---- Batting ----

    private void ApplyBatting(float homingRate, bool bunt)
    {
        if (batMotion == null)
        {
            perks.ReportStat(PerkCatalog.AbilityHoming, 0f, 0f, PlayerPerkBehaviour.StatUnavailable);
            perks.ReportStat(PerkCatalog.AbilityBunt, 0f, 0f, PlayerPerkBehaviour.StatUnavailable);
            perks.ReportStat(PerkCatalog.AbilityBattedBallSpeed, 0f, 0f, PlayerPerkBehaviour.StatUnavailable);
            perks.ReportStat(PerkCatalog.AbilitySweetSpot, 0f, 0f, PlayerPerkBehaviour.StatUnavailable);
            perks.ReportStat(PerkCatalog.AbilityContactRange, 0f, 0f, PlayerPerkBehaviour.StatUnavailable);
            perks.ReportStat(PerkCatalog.AbilityTimingEarly, 0f, 0f, PlayerPerkBehaviour.StatUnavailable);
            return;
        }
        // The first apply always writes, so the assists' Inspector defaults never stay on.
        if (!_battingApplied || homingRate != _appliedHomingRate)
        {
            if (batMotion.SetHoming(homingRate > 0f, homingRate)) _appliedHomingRate = homingRate;
        }
        if (!_battingApplied || bunt != _appliedBunt)
        {
            batMotion.SetBuntEnabled(bunt);
            _appliedBunt = bunt;
        }
        ApplyBattingPerks();
        _battingApplied = true;
        perks.ReportStat(PerkCatalog.AbilityHoming, 0f, batMotion.EffectiveHomingRate(), PlayerPerkBehaviour.StatApplied);
        perks.ReportStat(PerkCatalog.AbilityBunt, 0f, batMotion.buntEnabled ? 1f : 0f, PlayerPerkBehaviour.StatApplied);
    }

    // Batted Ball Speed (a buff's top speed or the debuff's cap, km/h), Sweet Spot Tolerance
    // (gamma), Contact Range (cm -> m on the half width) and Timing Tolerance (early / late yaw;
    // 0 keeps the Bat's own symmetric yaw; and the timing window). The first apply writes the neutral values too.
    private void ApplyBattingPerks()
    {
        float standard = PerkCatalog.Standard(PerkCatalog.AbilityBattedBallSpeed);
        float batted = perks.GetValueOrStandard(PerkCatalog.AbilityBattedBallSpeed);
        float top = batted > standard ? batted : 0f;
        float cap = batted < standard ? batted : 0f;
        if ((!_battingApplied || top != _appliedBattedTop || cap != _appliedBattedCap) && batMotion.SetBattedBallSpeed(top, cap))
        {
            _appliedBattedTop = top;
            _appliedBattedCap = cap;
        }
        float gamma = perks.GetValueOrStandard(PerkCatalog.AbilitySweetSpot);
        if ((!_battingApplied || gamma != _appliedGamma) && batMotion.SetSpeedQualityGamma(gamma)) _appliedGamma = gamma;
        float offset = perks.GetValueOrStandard(PerkCatalog.AbilityContactRange) / 100f;
        if ((!_battingApplied || offset != _appliedWidthOffset) && batMotion.SetContactWidthOffset(offset)) _appliedWidthOffset = offset;
        float early = perks.HasEffect(PerkCatalog.AbilityTimingEarly) ? perks.GetEffectValue(PerkCatalog.AbilityTimingEarly) : 0f;
        float late = perks.HasEffect(PerkCatalog.AbilityTimingLate) ? perks.GetEffectValue(PerkCatalog.AbilityTimingLate) : 0f;
        if ((!_battingApplied || early != _appliedEarlyYaw || late != _appliedLateYaw) && batMotion.SetTimingTolerance(early, late))
        {
            _appliedEarlyYaw = early;
            _appliedLateYaw = late;
        }
        // Timing Tolerance's window: ms -> s; none without the perk.
        float window = perks.HasEffect(PerkCatalog.AbilityTimingWindow) ? perks.GetEffectValue(PerkCatalog.AbilityTimingWindow) / 1000f : 0f;
        if ((!_battingApplied || window != _appliedTimingWindow) && batMotion.SetTimingWindow(window)) _appliedTimingWindow = window;
        perks.ReportStat(PerkCatalog.AbilityBattedBallSpeed, standard, batted, PlayerPerkBehaviour.StatApplied);
        perks.ReportStat(PerkCatalog.AbilitySweetSpot, 1f, batMotion.speedQualityGamma, PlayerPerkBehaviour.StatApplied);
        perks.ReportStat(PerkCatalog.AbilityContactRange, 0f, batMotion.contactWidthOffset * 100f, PlayerPerkBehaviour.StatApplied);
        perks.ReportStat(PerkCatalog.AbilityTimingEarly, batMotion.timingYawDegrees, batMotion.NormalSwingEarlyYaw(), PlayerPerkBehaviour.StatApplied);
        perks.ReportStat(PerkCatalog.AbilityTimingLate, batMotion.timingYawDegrees, batMotion.NormalSwingLateYaw(), PlayerPerkBehaviour.StatApplied);
        perks.ReportStat(PerkCatalog.AbilityTimingWindow, 0f, batMotion.timingWindowSeconds * 1000f, PlayerPerkBehaviour.StatApplied);
    }

    // ---- Fielding ----

    private void ApplyCatch(float factor)
    {
        if (glove == null)
        {
            perks.ReportStat(PerkCatalog.AbilityCatchRadius, 0f, 0f, PlayerPerkBehaviour.StatUnavailable);
            return;
        }
        if (factor != _appliedCatchMultiplier && glove.SetCatchRadiusMultiplier(factor)) _appliedCatchMultiplier = factor;
        perks.ReportStat(PerkCatalog.AbilityCatchRadius, glove.CatchRadiusAt(1f),
            glove.CatchRadiusAt(glove.CatchRadiusMultiplier()), PlayerPerkBehaviour.StatApplied);
    }

    // ---- Running ----

    // Max Speed sets Speed Multiplier (Locomotion scales the acceleration with it, keeping the
    // curve's shape); Acceleration sets Acceleration Multiplier and Initial Speed Multiplier; the
    // Max Speed Debuff sets Initial Speed Cap, one absolute value for both of Locomotion's
    // profiles. All from the runner profile's bases taken before the first change, which are
    // also what the perk screen shows.
    private void ApplyRunning(float gravity)
    {
        if (locomotion == null)
        {
            perks.ReportStat(PerkCatalog.AbilityMaxSpeed, 0f, 0f, PlayerPerkBehaviour.StatUnavailable);
            perks.ReportStat(PerkCatalog.AbilityJumpHeight, 0f, 0f, PlayerPerkBehaviour.StatUnavailable);
            perks.ReportStat(PerkCatalog.AbilityAcceleration, 0f, 0f, PlayerPerkBehaviour.StatUnavailable);
            perks.ReportStat(PerkCatalog.AbilityInitialSpeed, 0f, 0f, PlayerPerkBehaviour.StatUnavailable);
            return;
        }
        if (!_speedBaseCaptured)
        {
            _speedBaseCaptured = true;
            _baseSpeedMultiplier = locomotion.speedMultiplier;
            _baseAccelerationMultiplier = locomotion.accelerationMultiplier;
            _baseInitialSpeed = locomotion.initialSpeed;
            _baseMaximumSpeed = locomotion.GetRunnerMaximumSpeed();
            _baseAcceleration = locomotion.GetRunnerAcceleration();
            _baseEffectiveInitialSpeed = locomotion.GetRunnerInitialSpeed();
        }
        float speedFactor = perks.GetFactor(PerkCatalog.AbilityMaxSpeed);
        if (speedFactor != _appliedSpeedFactor)
        {
            locomotion.SetSpeedMultiplier(_baseSpeedMultiplier * speedFactor);
            _appliedSpeedFactor = speedFactor;
        }
        float accelerationFactor = perks.GetFactor(PerkCatalog.AbilityAcceleration);
        if (accelerationFactor != _appliedAccelerationFactor)
        {
            locomotion.SetAccelerationMultiplier(_baseAccelerationMultiplier * accelerationFactor);
            _appliedAccelerationFactor = accelerationFactor;
        }
        float initialMultiplier = InitialSpeedMultiplierFor(perks.GetFactor(PerkCatalog.AbilityInitialSpeed));
        if (initialMultiplier != _appliedInitialMultiplier)
        {
            locomotion.SetInitialSpeedMultiplier(initialMultiplier);
            _appliedInitialMultiplier = initialMultiplier;
        }
        float initialCap = InitialSpeedCapFor(_baseInitialSpeed,
            perks.HasEffect(PerkCatalog.AbilityInitialSpeedCap), perks.GetEffectValue(PerkCatalog.AbilityInitialSpeedCap));
        if (initialCap != _appliedInitialCap)
        {
            locomotion.SetInitialSpeedCap(initialCap);
            _appliedInitialCap = initialCap;
        }
        // Locomotion keeps its own limits (12 m/s ceiling, initial speed under the maximum); the
        // reported final values are the runner profile's.
        perks.ReportStat(PerkCatalog.AbilityMaxSpeed, _baseMaximumSpeed, locomotion.GetRunnerMaximumSpeed(), PlayerPerkBehaviour.StatApplied);
        perks.ReportStat(PerkCatalog.AbilityAcceleration, _baseAcceleration, locomotion.GetRunnerAcceleration(), PlayerPerkBehaviour.StatApplied);
        perks.ReportStat(PerkCatalog.AbilityInitialSpeed, _baseEffectiveInitialSpeed, locomotion.GetRunnerInitialSpeed(), PlayerPerkBehaviour.StatApplied);
        ApplyJump(perks.GetFactor(PerkCatalog.AbilityJumpHeight), gravity);
    }

    // Impulse for the fence height from the base impulse (height factor 1.30 / 0.46, square
    // root); 0 without the perk or a base.
    public static float FenceJumpImpulse(float baseImpulse, bool jumpPerk)
    {
        if (!jumpPerk || !(baseImpulse > 0f)) return 0f;
        float standard = PerkCatalog.Standard(PerkCatalog.AbilityJumpHeight);
        return baseImpulse * PerkStats.JumpImpulseFactor(PerkCatalog.JumpFenceHeight / standard);
    }

    // The initial speed perk's factor as Locomotion's Initial Speed Multiplier; an invalid
    // result keeps 1.
    public static float InitialSpeedMultiplierFor(float factor)
    {
        float multiplier = PerkStats.ApplyFactor(1f, factor);
        return PerkStats.Finite(multiplier) && multiplier >= 0f ? multiplier : 1f;
    }

    // The cap on the runner's scale (cap / standard x the runner's Inspector initial speed) when
    // a cap effect is selected, as an absolute speed for both profiles; 0 = no cap, also for an
    // invalid value.
    public static float InitialSpeedCapFor(float baseSpeed, bool capped, float capValue)
    {
        if (!capped) return 0f;
        float standard = PerkCatalog.Standard(PerkCatalog.AbilityInitialSpeed);
        if (!(standard > 0f) || !PerkStats.Finite(capValue) || !PerkStats.Finite(baseSpeed)) return 0f;
        float cap = baseSpeed * capValue / standard;
        return cap > 0f ? cap : 0f;
    }

    private void ApplyJump(float factor, float gravity)
    {
        if (factor != _appliedJumpFactor)
        {
            // The base is the impulse Locomotion uses before the first jump perk; until the local
            // player is activated there is none, and the jump stays as it is.
            if (_baseJumpImpulse < 0f)
            {
                float current = locomotion.GetJumpImpulse();
                if (current > 0f) _baseJumpImpulse = current;
            }
            if (_baseJumpImpulse > 0f)
            {
                locomotion.SetJumpImpulse(_baseJumpImpulse * PerkStats.JumpImpulseFactor(factor));
                _appliedJumpFactor = factor;
            }
        }
        // Fence jump zones: with a Jump perk, the fence height's impulse from the same base;
        // without one, none (the normal impulse inside a zone too).
        float fence = FenceJumpImpulse(_baseJumpImpulse, perks.HasEffect(PerkCatalog.AbilityJumpHeight));
        if (fence != _appliedFenceImpulse)
        {
            locomotion.SetFenceJumpImpulse(fence);
            _appliedFenceImpulse = fence;
        }
        float baseImpulse = _baseJumpImpulse > 0f ? _baseJumpImpulse : locomotion.GetJumpImpulse();
        int state = factor == _appliedJumpFactor && baseImpulse > 0f ? PlayerPerkBehaviour.StatApplied : PlayerPerkBehaviour.StatUnavailable;
        perks.ReportStat(PerkCatalog.AbilityJumpHeight, PerkStats.JumpHeight(baseImpulse, gravity),
            PerkStats.JumpHeight(locomotion.GetJumpImpulse(), gravity), state);
    }

    // The local player's gravity, for the reported jump height only.
    private float JumpGravity()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        float strength = Utilities.IsValid(player) ? player.GetGravityStrength() : 1f;
        return Physics.gravity.magnitude * strength;
    }
}
