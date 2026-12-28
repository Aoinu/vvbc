using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Draws the current strike zone outline on the plate's front-edge plane, the plane pitches are
// judged on (PitchCrossingBehaviour). Display only. The player's own frame (every HomePlate) takes
// its black border from the player's setting (BallVisibilitySettingsBehaviour); the broadcast's
// frame (fixedBorder) follows the main field's frame with a border of its own.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class StrikeZoneFrameBehaviour : TsukimiBehaviour
{
    public StrikeZoneBehaviour zone;
    [Tooltip("World-space LineRenderer along the zone's edges; width, colour and material are set on it.")]
    public LineRenderer line;
    [Tooltip("World-space LineRenderer of the black border, drawn just outside the line; width, colour and material are set on it.")]
    public LineRenderer border;
    [Tooltip("The border is drawn. On the player's own frame the player's setting replaces this.")]
    public bool showBorder;
    [Tooltip("The broadcast's frame: showBorder stays as set here, and this frame is redrawn with the frame of its zone.")]
    public bool fixedBorder;
    [Tooltip("Offset toward the pitcher from the plate's front-edge plane, in metres. 0 = on the judgment plane.")]
    public float frontOffset = 0f;

    // Told "_OnZoneFrameChanged" after every redraw (the main field's TIME cross sets it at runtime).
    [HideInInspector] public UdonBehaviour shapeListener;
    // The broadcast's frame of the same zone; it sets itself here.
    [HideInInspector] public StrikeZoneFrameBehaviour follower;
    // The frame as last drawn: the middle of its top edge, the direction to the pitcher, its size.
    [HideInInspector] public Vector3 topCenter;
    [HideInInspector] public Vector3 facing;
    [HideInInspector] public float frameWidth;
    [HideInInspector] public float frameHeight;

    private void Start()
    {
        if (fixedBorder)
        {
            if (zone != null && zone.frame != null && zone.frame != this) zone.frame.follower = this;
            Refresh();
            return;
        }
        GameObject settingsObject = GameObject.Find(BallBehaviour.VisibilitySettingsName);
        if (settingsObject == null) return;
        BallVisibilitySettingsBehaviour settings = settingsObject.GetComponent<BallVisibilitySettingsBehaviour>();
        if (settings != null) settings.RegisterZoneFrame(this);
    }

    // The player's setting.
    public void ApplyBorder(bool shown)
    {
        if (fixedBorder || shown == showBorder) return;
        showBorder = shown;
        Refresh();
    }

    public void Refresh()
    {
        if (zone == null || line == null) return;
        Transform plate = zone.PlateTransform();
        Vector3 forward = StrikeZoneGeometry.Forward(plate.forward);
        Vector3 origin = plate.position + forward * (zone.plateDepth + frontOffset);
        float bottom = zone.EffectiveBottom();
        float top = zone.EffectiveTop();
        float width = zone.width;
        Vector2 offset = zone.zoneCenterOffset;
        Draw(line, origin, forward, width, bottom, top, offset);
        if (border != null)
        {
            // The border's middle runs half of both widths outside the line's.
            float outside = BorderOffset(line.widthMultiplier, border.widthMultiplier);
            if (showBorder) Draw(border, origin, forward, width + outside * 2f, bottom - outside, top + outside, offset);
            else border.positionCount = 0;
        }
        topCenter = (StrikeZoneGeometry.FramePoint(origin, forward, width, bottom, top, offset, 1)
            + StrikeZoneGeometry.FramePoint(origin, forward, width, bottom, top, offset, 2)) * 0.5f;
        facing = forward;
        frameWidth = width;
        frameHeight = top - bottom;
        if (follower != null) follower.Refresh();
        if (shapeListener != null) shapeListener.SendCustomEvent("_OnZoneFrameChanged");
    }

    private static float BorderOffset(float lineWidth, float borderWidth)
    {
        return (lineWidth + borderWidth) * 0.5f;
    }

    private static void Draw(LineRenderer target, Vector3 origin, Vector3 forward, float width, float bottom, float top, Vector2 offset)
    {
        target.loop = true;
        target.positionCount = 4;
        for (int i = 0; i < 4; i++)
            target.SetPosition(i, StrikeZoneGeometry.FramePoint(origin, forward, width, bottom, top, offset, i));
    }
}
