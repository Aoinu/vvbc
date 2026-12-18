using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Persistence;

// Glove types (docs/development/glove-variants.md). A type is one glove model, by id (0 = the base
// glove). The owner chooses the type: in a match from the list of its fielding role (its saved
// preference for the role, else the role's default), otherwise freely; the choice is synced as
// gloveType with the fine adjustment of that type (typeOffset*, relative to the base fitting).
// Every client shows the type's visual and moves BallSocket to the type's pocket; only the owner
// uses the type's catch shape (a capsule, or a sphere centred on the pocket).
public partial class GloveBehaviour
{
    public const int MaxTypes = 16;
    // Fielding roles in RosterRules order: P, C, 1B, 2B, 3B, SS, LF, CF, RF. DH wears no glove.
    public const int FieldingRoleCount = 9;
    public const int NoRole = -1;
    private const string KeyType = "vvbc.glove.type";
    private const string KeyRoleTypePrefix = "vvbc.glove.type.role.";
    private const string KeyTypeOffsetPrefix = "vvbc.glove.typeOffset.";

    [Header("Glove Types (index = type id; 0 = the base glove)")]
    [Tooltip("Visual root of each type worn on the left hand (a right-handed thrower's). Empty = Visual for type 0. Every model is built like type 0: the hand at Mount's origin, the fingertips along +X.")]
    [SerializeField] private GameObject[] typeVisuals = new GameObject[0];
    [Tooltip("Optional visual root of each type worn on the right hand (the mirror image). Empty = Right Hand Visual for type 0, else the left one.")]
    [SerializeField] private GameObject[] typeRightHandVisuals = new GameObject[0];
    [Tooltip("Name of each type shown in the menu.")]
    public string[] typeNames = new string[0];
    [Tooltip("BallSocket's local position under Mount for each type (the pocket). Missing = the socket's position in the prefab.")]
    public Vector3[] typePocketPositions = new Vector3[0];
    [Tooltip("BallSocket's local rotation under Mount for each type, in degrees. Missing = the socket's rotation in the prefab.")]
    public Vector3[] typePocketEulers = new Vector3[0];
    [Tooltip("Catch shape of each type: on = a sphere centred on the pocket (catcher's mitt), off or missing = the capsule.")]
    public bool[] typePocketSphere = new bool[0];
    [Tooltip("Radius of the pocket sphere of each type, in metres (before the Catch Radius perk). Missing or not positive = 0.30.")]
    public float[] typeSphereRadius = new float[0];
    [Tooltip("Types each fielding role may use in a match, by role (P, C, 1B, 2B, 3B, SS, LF, CF, RF): type ids separated by spaces or commas, the first being the role's default. Empty or missing = type 0.")]
    public string[] roleTypeLists = new string[0];

    [Header("Type Fine Adjustment Limits")]
    [Tooltip("Largest fine adjustment of a type from the base fitting, in metres. Default 0.10.")]
    public float maxTypeOffsetDistance = 0.10f;
    [Tooltip("Largest fine adjustment of a type from the base fitting, in degrees. Default 30.")]
    public float maxTypeOffsetAngle = 30f;

    // Synced with the fitting; written only by the owner.
    [UdonSynced, HideInInspector] public int gloveType;
    [UdonSynced, HideInInspector] public Vector3 typeOffsetPosition;
    [UdonSynced, HideInInspector] public Quaternion typeOffsetRotation = new Quaternion(0f, 0f, 0f, 1f);

    // What this client shows (read as fields by the appearance and the menu: no call per read).
    [HideInInspector] public GameObject shownVisual;
    [HideInInspector] public int shownType;
    // For the locker (fields, not calls: it reads them in one large refresh). typeCount: the
    // catalog size; wornType / wornTypeName: the type of the pose; pendingTypeName: the type that
    // waits for the ball to leave the glove or for adjusting to end ("" = none).
    [HideInInspector] public int typeCount = 1;
    [HideInInspector] public int wornType;
    [HideInInspector] public string wornTypeName = "";
    [HideInInspector] public string pendingTypeName = "";
    // The skin of this glove (set by the appearance when it binds).
    [HideInInspector] public GloveAppearanceBehaviour appearance;

    public const float DefaultSphereRadius = 0.30f;

    private int _typeCount = 1;
    private int[] _roleMasks = new int[FieldingRoleCount];
    private int[] _roleDefaults = new int[FieldingRoleCount];
    private int[] _rolePreferences = new int[FieldingRoleCount];
    private int _manualType;
    private int _autoRole = NoRole;
    private bool _dataRestored;
    // The type and fine adjustment used for the pose (the synced values, or the drafts while calibrating).
    private int _activeType;
    private Vector3 _activeTypePosition;
    private Quaternion _activeTypeRotation = new Quaternion(0f, 0f, 0f, 1f);
    // Base x fine adjustment, combined once per change: the per-frame pose reads only these.
    private Vector3 _mountPosition;
    private Quaternion _mountRotation = new Quaternion(0f, 0f, 0f, 1f);
    private int _appliedType = -1;
    private bool _socketRead;
    private Vector3 _authoredSocketPosition;
    private Quaternion _authoredSocketRotation = new Quaternion(0f, 0f, 0f, 1f);
    private bool _catchSphere;
    private bool _catchSphereShown;
    private Vector3 _lastBonePosition;
    private bool _boneKnown;
    private Animator _shownAnimator;

    private void InitializeTypes()
    {
        int count = typeVisuals.Length;
        if (typeNames.Length > count) count = typeNames.Length;
        if (count < 1) count = 1;
        if (count > MaxTypes) count = MaxTypes;
        _typeCount = count;
        typeCount = count;
        for (int r = 0; r < FieldingRoleCount; r++)
        {
            string list = r < roleTypeLists.Length ? roleTypeLists[r] : null;
            _roleMasks[r] = ParseTypeMask(list, count);
            _roleDefaults[r] = ParseFirstType(list, count);
            _rolePreferences[r] = -1;
        }
        if (socket != null)
        {
            _authoredSocketPosition = socket.localPosition;
            _authoredSocketRotation = socket.localRotation;
            _socketRead = true;
        }
    }

    // Types allowed by a list ("1", "0 3", "0,3"); ids outside the catalog are skipped; none = type 0.
    public static int ParseTypeMask(string list, int typeCount)
    {
        if (string.IsNullOrEmpty(list)) return 1;
        int mask = 0;
        int value = -1;
        for (int i = 0; i <= list.Length; i++)
        {
            char c = i < list.Length ? list[i] : ' ';
            if (c >= '0' && c <= '9')
            {
                value = (value < 0 ? 0 : value * 10) + (c - '0');
                if (value > 99) value = 99;
                continue;
            }
            if (value >= 0 && value < typeCount && value < MaxTypes) mask |= 1 << value;
            value = -1;
        }
        return mask == 0 ? 1 : mask;
    }

    // The first valid type of a list (the role's default), else 0.
    public static int ParseFirstType(string list, int typeCount)
    {
        if (string.IsNullOrEmpty(list)) return 0;
        int value = -1;
        for (int i = 0; i <= list.Length; i++)
        {
            char c = i < list.Length ? list[i] : ' ';
            if (c >= '0' && c <= '9')
            {
                value = (value < 0 ? 0 : value * 10) + (c - '0');
                if (value > 99) value = 99;
                continue;
            }
            if (value >= 0 && value < typeCount && value < MaxTypes) return value;
            value = -1;
        }
        return 0;
    }

    public int TypeCount() { return _typeCount; }
    public string TypeName(int type)
    {
        if (type < 0 || type >= _typeCount) return "";
        if (type < typeNames.Length && !string.IsNullOrEmpty(typeNames[type])) return typeNames[type];
        return "Glove " + type;
    }
    public int ClampType(int type) { return type >= 0 && type < _typeCount ? type : 0; }
    public static bool ValidFieldingRole(int role) { return role >= 0 && role < FieldingRoleCount; }
    public bool RoleAllows(int role, int type)
    {
        if (!ValidFieldingRole(role) || type < 0 || type >= _typeCount) return false;
        return ((_roleMasks[role] >> type) & 1) != 0;
    }
    public int RoleDefaultType(int role) { return ValidFieldingRole(role) ? _roleDefaults[role] : 0; }
    public int AutomaticRole() { return _autoActive ? _autoRole : NoRole; }
    public int ManualType() { return _manualType; }
    public int RolePreference(int role) { return ValidFieldingRole(role) ? _rolePreferences[role] : -1; }
    // The base glove is adjusted as the base fitting; any other type only as its fine adjustment.
    public bool AdjustsBase() { return _activeType == 0; }

    // The type the glove should be: a fielder of a match uses its role's list (the saved preference
    // for the role when the list has it, else the role's default); while the automatic control keeps
    // the glove off the type stays as it is; otherwise the player's own choice.
    public int ResolveType()
    {
        if (_autoActive)
        {
            if (!_autoEquip || !ValidFieldingRole(_autoRole)) return ClampType(gloveType);
            int preferred = _rolePreferences[_autoRole];
            return RoleAllows(_autoRole, preferred) ? preferred : RoleDefaultType(_autoRole);
        }
        return ClampType(_manualType);
    }

    // The type waits while the ball is in the glove or calibration is open.
    public bool IsTypePending() { return ResolveType() != gloveType; }

    // The menu may offer a type: in a match only from the role's list while the ball is dead
    // (when adjusting is allowed); otherwise any type.
    public bool TypeSelectable(int type)
    {
        if (type < 0 || type >= _typeCount) return false;
        if (!_autoActive) return true;
        return _autoEquip && _autoCalibrationAllowed && RoleAllows(_autoRole, type);
    }

    // The menu's choice: kept as the role's preference in a match, else as the free choice; saved.
    public bool SelectType(int type)
    {
        Initialize();
        if (!_isLocalOwner || !TypeSelectable(type)) return false;
        if (_autoActive)
        {
            _rolePreferences[_autoRole] = type;
            if (_dataRestored) PlayerData.SetInt(KeyRoleTypePrefix + _autoRole, type);
        }
        else
        {
            _manualType = type;
            if (_dataRestored) PlayerData.SetInt(KeyType, type);
        }
        ApplyResolvedType();
        NotifyListener();
        return true;
    }

    // Owner: wears the resolved type now, unless the ball is in the glove or calibration is open
    // (then _ReleaseBall or the end of calibration calls this again).
    private void ApplyResolvedType()
    {
        if (!_isLocalOwner) return;
        int desired = ResolveType();
        pendingTypeName = "";
        if (desired == gloveType) return;
        if (_ballMode != BallNone || _calibrating)
        {
            pendingTypeName = TypeName(desired);
            return;
        }
        gloveType = desired;
        LoadTypeOffset(desired);
        RequestSerialization();
        UseSyncedFitting();
        ApplyPresentation();
    }

    // The saved fine adjustment of a type (made for the current throwing hand), else none.
    private void LoadTypeOffset(int type)
    {
        typeOffsetPosition = Vector3.zero;
        typeOffsetRotation = Quaternion.identity;
        if (type == 0 || !_dataRestored) return;
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return;
        string key = KeyTypeOffsetPrefix + type;
        if (!PlayerData.TryGetInt(local, key + ".hand", out int hand) || hand != throwHand) return;
        if (!PlayerData.TryGetVector3(local, key + ".position", out Vector3 position)) return;
        if (!PlayerData.TryGetQuaternion(local, key + ".rotation", out Quaternion rotation)) return;
        if (!FieldingMath.ValidRotation(rotation)) return;
        rotation = Normalize(rotation);
        if (!TypeOffsetValid(position, rotation, maxTypeOffsetDistance, maxTypeOffsetAngle)) return;
        typeOffsetPosition = position;
        typeOffsetRotation = rotation;
    }

    private void SaveTypeOffset()
    {
        if (gloveType == 0 || !_dataRestored) return;
        string key = KeyTypeOffsetPrefix + gloveType;
        PlayerData.SetInt(key + ".hand", throwHand);
        PlayerData.SetVector3(key + ".position", typeOffsetPosition);
        PlayerData.SetQuaternion(key + ".rotation", typeOffsetRotation);
    }

    // Drops the fine adjustment of the worn type (back to the base fitting).
    public bool ResetTypeOffset()
    {
        Initialize();
        if (!_isLocalOwner || _calibrating || gloveType == 0) return false;
        typeOffsetPosition = Vector3.zero;
        typeOffsetRotation = Quaternion.identity;
        RequestSerialization();
        SaveTypeOffset();
        UseSyncedFitting();
        NotifyListener();
        return true;
    }

    public bool HasTypeOffset()
    {
        Quaternion r = typeOffsetRotation;
        return gloveType != 0 && (typeOffsetPosition != Vector3.zero || r.x != 0f || r.y != 0f || r.z != 0f);
    }

    public static bool TypeOffsetValid(Vector3 position, Quaternion rotation, float maxDistance, float maxAngle)
    {
        float distance = position.magnitude;
        if (!(distance <= maxDistance + 0.0001f)) return false;
        return OffsetAngle(rotation) <= maxAngle + 0.01f;
    }

    // Angle of a rotation, in degrees (0-180); 999 for an invalid one.
    public static float OffsetAngle(Quaternion rotation)
    {
        float length = Mathf.Sqrt(rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w);
        if (!(length > 0.000001f)) return 999f;
        float w = Mathf.Abs(rotation.w) / length;
        if (w > 1f) w = 1f;
        return 2f * Mathf.Acos(w) * Mathf.Rad2Deg;
    }

    // Base x fine adjustment; the fine adjustment is in the base glove's frame, so it scales with it.
    private void RecomputeMountOffset()
    {
        _mountRotation = _activeRotation * _activeTypeRotation;
        _mountPosition = _activePosition + _activeRotation * (_activeTypePosition * _activeScale);
    }

    // Applied when the presented type changes: the pocket (every client) and the catch shape.
    private void ApplyTypeShape()
    {
        if (_appliedType == _activeType) return;
        _appliedType = _activeType;
        int type = _activeType;
        if (socket != null && _socketRead)
        {
            socket.localPosition = type < typePocketPositions.Length ? typePocketPositions[type] : _authoredSocketPosition;
            socket.localRotation = type < typePocketEulers.Length ? Quaternion.Euler(typePocketEulers[type]) : _authoredSocketRotation;
        }
        ApplyCatchShape();
    }

    public bool TypeHasPocketSphere(int type) { return type >= 0 && type < typePocketSphere.Length && typePocketSphere[type]; }

    public float TypeSphereRadius(int type)
    {
        if (type >= 0 && type < typeSphereRadius.Length && typeSphereRadius[type] > 0f) return typeSphereRadius[type];
        return DefaultSphereRadius;
    }

    public bool CatchIsSphere() { return _catchSphere; }

    private GameObject LeftVisualOf(int type)
    {
        if (type < typeVisuals.Length && typeVisuals[type] != null) return typeVisuals[type];
        return type == 0 ? visual : null;
    }

    private GameObject RightVisualOf(int type)
    {
        if (type < typeRightHandVisuals.Length && typeRightHandVisuals[type] != null) return typeRightHandVisuals[type];
        return type == 0 ? rightHandVisual : null;
    }

    // Every visual starts hidden; ApplyPresentation shows the one of the type and hand. Holds only
    // its loop counter (SetActive).
    public void _HideAllVisuals()
    {
        for (int i = 0; i < typeVisuals.Length; i++) if (typeVisuals[i] != null) typeVisuals[i].SetActive(false);
        for (int i = 0; i < typeRightHandVisuals.Length; i++) if (typeRightHandVisuals[i] != null) typeRightHandVisuals[i].SetActive(false);
        if (visual != null) visual.SetActive(false);
        if (rightHandVisual != null) rightHandVisual.SetActive(false);
        shownVisual = null;
    }

    private void SwitchVisual(GameObject shown)
    {
        GameObject previous = shownVisual;
        shownVisual = shown;
        shownType = _activeType;
        if (previous != null && previous != shown) previous.SetActive(false);
        if (shown != null && !shown.activeSelf) shown.SetActive(true);
        Animator found = shown != null ? shown.GetComponentInChildren<Animator>(true) : null;
        _shownAnimator = found != null ? found : animator;
        ApplyClosed();
        if (appearance != null) appearance._OnGloveVisualChanged();
    }

    // ---- Viewer display settings (local; GloveDisplaySettingsBehaviour) ----

    // This client hides the glove: its own player's, or everyone else's.
    public bool ViewerHidden()
    {
        if (display == null) FindDisplay();
        if (display == null) return false;
        return _isLocalOwner ? display.hideOwn : display.hideOthers;
    }

    private void FindDisplay()
    {
        if (_displaySought) return;
        _displaySought = true;
        GameObject found = GameObject.Find(GloveDisplaySettingsBehaviour.SettingsName);
        if (found != null) display = found.GetComponent<GloveDisplaySettingsBehaviour>();
        if (display != null) display.RegisterGlove(this);
    }

    // The display settings changed (hide own / others' gloves, others' custom skins).
    public void _OnDisplayChanged()
    {
        Initialize();
        ApplyPresentation();
        if (appearance != null) appearance._OnGloveVisualChanged();
    }

    // ---- Restoring the choices (owner, OnPlayerRestored) ----

    private void RestoreTypeChoices(VRCPlayerApi player)
    {
        if (PlayerData.TryGetInt(player, KeyType, out int stored)) _manualType = ClampType(stored);
        for (int r = 0; r < FieldingRoleCount; r++)
        {
            if (PlayerData.TryGetInt(player, KeyRoleTypePrefix + r, out int role)) _rolePreferences[r] = role;
        }
        _dataRestored = true;
    }

    // After a restore: the type may change, and the worn type's saved fine adjustment may now be known.
    private void ReloadWornType()
    {
        if (!_isLocalOwner) return;
        if (IsTypePending())
        {
            ApplyResolvedType();
            return;
        }
        if (gloveType == 0 || _calibrating) return;
        Vector3 position = typeOffsetPosition;
        Quaternion rotation = typeOffsetRotation;
        LoadTypeOffset(gloveType);
        if (position == typeOffsetPosition && rotation == typeOffsetRotation) return;
        RequestSerialization();
        UseSyncedFitting();
    }
}
