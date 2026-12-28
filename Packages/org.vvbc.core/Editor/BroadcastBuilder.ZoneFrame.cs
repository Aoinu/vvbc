using UnityEngine;
using UnityEngine.Rendering;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // The strike zone frame of the pitching shot (docs/development/broadcast-camera.md#strike-zone-frame).
    // The players' frame is an aid on the UI layer, which the broadcast never draws. This one is on
    // MirrorReflection, which the program camera draws and the players' own view does not. It
    // follows the main field's frame; the director turns its lines on with shot C1.
    internal static partial class BroadcastBuilder
    {
        private const string ZoneFrameName = "ZoneFrame";
        private const string BallFolder = "Packages/org.vvbc.core/Runtime/Gameplay/Ball/";
        private const int MirrorReflectionLayer = 18;
        // The line is about three pixels wide in C1 at 1080p (the players' 5 mm would be one).
        private const float ZoneLineWidth = 0.015f, ZoneBorderWidth = 0.010f;

        // Places the frame once; an existing one keeps its widths, colours and border setting.
        private static void EnsureZoneFrame(Transform logic, UdonBehaviour director)
        {
            UdonBehaviour zone = MainStrikeZone();
            UdonBehaviour mainFrame = zone != null ? UdonFields.ReadReference(zone, "frame") : null;
            LineRenderer model = mainFrame != null ? mainFrame.GetComponent<LineRenderer>() : null;
            if (model == null) { Debug.LogWarning("[VVBC] Broadcast: the main field has no strike zone frame; the picture shows none"); return; }
            Transform frame = logic.Find(ZoneFrameName);
            if (frame == null)
            {
                frame = Child(logic, ZoneFrameName);
                frame.gameObject.layer = MirrorReflectionLayer;
                var udon = AddUdon(frame.gameObject, "StrikeZoneFrameBehaviour", BallFolder);
                Set(udon, "zone", zone);
                Set(udon, "line", ZoneLine(frame, "Line", model, ZoneLineWidth, Color.white, 0));
                Set(udon, "border", ZoneLine(frame, "Border", model, ZoneBorderWidth, Color.black, -1));
                Set(udon, "showBorder", true);
                Set(udon, "fixedBorder", true);
            }
            Set(director, "zoneFrameLines", frame.GetComponentsInChildren<LineRenderer>(true));
        }

        private static LineRenderer ZoneLine(Transform parent, string name, LineRenderer model, float width, Color color, int order)
        {
            var line = Child(parent, name).gameObject.AddComponent<LineRenderer>();
            line.sharedMaterial = model.sharedMaterial;
            line.useWorldSpace = true;
            line.loop = true;
            line.positionCount = 0;
            line.widthMultiplier = width;
            line.startColor = color;
            line.endColor = color;
            line.sortingOrder = order;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.lightProbeUsage = LightProbeUsage.Off;
            line.reflectionProbeUsage = ReflectionProbeUsage.Off;
            line.enabled = false;
            return line;
        }

        // The zone of the plate whose UmpirePitchReporter is the practice field's (the main field).
        private static UdonBehaviour MainStrikeZone()
        {
            foreach (var u in Object.FindObjectsOfType<UdonBehaviour>(true))
                if (u.programSource != null && u.programSource.name == "UmpirePitchReporterBehaviour" && UdonFields.Read(u, "practiceField", false))
                    return UdonFields.ReadReference(u, "strikeZone");
            return null;
        }
    }
}
