using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Editor
{
    // The parts the pitcher moves the release plate with
    // (docs/development/manual-pitching.md#moving-the-release-plate), put into ManualPitchMound.prefab:
    // - PlateGrip: a VRCPickup at the plate centre (ReleasePlateGripBehaviour hands its events to the
    //   mound), with its Visual on the UI layer like the mound's other aids;
    // - Feedback/ReleasePlate/Outline, GaugeTrack, Gauge (LineRenderers in the plate's own space) and
    //   Label (TextMeshPro above the plate);
    // - Feedback/ReleaseRange (LineRenderer, world space): the release range while the plate is held.
    // The mound finds them by these paths at Start, so scene instances need no new references.
    internal static class ReleasePlateGripBuilder
    {
        private const string MoundPrefabPath = "Packages/org.vvbc.core/Runtime/Prefabs/ManualPitchMound.prefab";
        private const string SwitchMaterialPath = "Packages/org.vvbc.core/Runtime/Materials/MT_InteractSwitch.mat";
        private const string GripProgram = "ReleasePlateGripBehaviour";
        private const string MoundProgram = "ManualPitchBehaviour";

        private const float GripDiameter = 0.06f;
        private const float GrabRadius = 0.09f;
        // How far a hand may be to grab it (VRCPickup proximity), in metres.
        private const float GrabDistance = 1f;
        // The label's rect: its bottom edge 0.03 m above a 0.5 m plate.
        private static readonly Vector2 LabelSize = new Vector2(1.2f, 0.2f);
        private const float LabelCentreY = 0.38f;
        private const float LabelFontSize = 0.5f;

        private static readonly Color TrackColor = new Color(1f, 1f, 1f, 0.25f);
        private static readonly Color GaugeColor = new Color(0.35f, 1f, 0.55f, 1f);
        private static readonly Color RangeColor = new Color(1f, 1f, 1f, 0.3f);

        [MenuItem("VVBC/Manual Pitch/Build Release Plate Grip")]
        internal static void Build()
        {
            var program = AiFieldersBuilder.EnsureProgram(GripProgram);
            var material = AssetDatabase.LoadAssetAtPath<Material>(SwitchMaterialPath);
            if (material == null) throw new System.InvalidOperationException("Missing " + SwitchMaterialPath);
            GameObject contents = PrefabUtility.LoadPrefabContents(MoundPrefabPath);
            try
            {
                Transform root = contents.transform;
                Transform feedback = root.Find("Feedback");
                Transform plate = root.Find("Feedback/ReleasePlate");
                Transform lineSource = root.Find("Feedback/IdealPalm");
                Transform labelSource = root.Find("Feedback/PoseLabel");
                if (feedback == null || plate == null || lineSource == null || labelSource == null)
                    throw new System.InvalidOperationException("ManualPitchMound lacks Feedback/ReleasePlate, IdealPalm or PoseLabel.");
                Remove(root, "PlateGrip");
                Remove(plate, "Outline");
                Remove(plate, "GaugeTrack");
                Remove(plate, "Gauge");
                Remove(plate, "Label");
                Remove(feedback, "ReleaseRange");

                // The former calibration's marker is never shown again (the mound no longer reads its field).
                Transform marker = root.Find("Feedback/IdealMarker");
                if (marker != null) marker.gameObject.SetActive(false);

                Line(lineSource, plate, "Outline", false, 0.006f, Color.white, 0);
                Line(lineSource, plate, "GaugeTrack", false, 0.006f, TrackColor, 1);
                Line(lineSource, plate, "Gauge", false, 0.014f, GaugeColor, 2);
                Line(lineSource, feedback, "ReleaseRange", true, 0.004f, RangeColor, 0);
                Label(labelSource, plate);
                Grip(root, program, material);

                UploadReadiness.ApplySuperSampledUi(contents);
                PrefabUtility.SaveAsPrefabAsset(contents, MoundPrefabPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(contents); }
            AssetDatabase.SaveAssets();
            Debug.Log("[VVBC] built the release plate grip in " + MoundPrefabPath);
        }

        private static void Remove(Transform parent, string name)
        {
            Transform old = parent.Find(name);
            if (old != null) Object.DestroyImmediate(old.gameObject);
        }

        // A copy of one of the mound's feedback lines (its material and look), empty until it is drawn.
        private static void Line(Transform source, Transform parent, string name, bool worldSpace, float width, Color color, int order)
        {
            GameObject go = Object.Instantiate(source.gameObject, parent, false);
            go.name = name;
            go.SetActive(true);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            var line = go.GetComponent<LineRenderer>();
            line.useWorldSpace = worldSpace;
            line.loop = false;
            line.positionCount = 0;
            line.widthMultiplier = width;
            line.startColor = color;
            line.endColor = color;
            line.numCornerVertices = 2;
            line.sortingOrder = order;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
        }

        // A copy of the pose label, centred above the plate and read from the pitcher's side.
        private static void Label(Transform source, Transform plate)
        {
            GameObject go = Object.Instantiate(source.gameObject, plate, false);
            go.name = "Label";
            var text = go.GetComponent<TextMeshPro>();
            text.text = "Grab to move";
            text.fontSize = LabelFontSize;
            text.alignment = TextAlignmentOptions.Bottom;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Overflow;
            text.richText = true;
            text.rectTransform.sizeDelta = LabelSize;
            text.rectTransform.localPosition = new Vector3(0f, LabelCentreY, 0f);
            text.rectTransform.localRotation = Quaternion.identity;
            text.rectTransform.localScale = Vector3.one;
            go.SetActive(false);
        }

        private static void Grip(Transform root, Object program, Material material)
        {
            int interactive = LayerMask.NameToLayer("Interactive");
            if (interactive < 0) throw new System.InvalidOperationException("No Interactive layer.");
            var grip = new GameObject("PlateGrip") { layer = interactive };
            grip.transform.SetParent(root, false);
            Transform anchor = root.Find("ReleaseAnchor");
            grip.transform.localPosition = anchor != null ? anchor.localPosition : new Vector3(0f, 1.8f, 1.5f);

            var body = grip.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            var collider = grip.AddComponent<SphereCollider>();
            collider.isTrigger = true;
            collider.radius = GrabRadius;

            var pickup = grip.AddComponent<VRCPickup>();
            pickup.AutoHold = VRC_Pickup.AutoHoldMode.No;
            pickup.orientation = VRC_Pickup.PickupOrientation.Any;
            pickup.InteractionText = "Move release plate";
            pickup.UseText = "Hold to set";
            pickup.proximity = GrabDistance;
            pickup.pickupable = true;
            pickup.allowManipulationWhenEquipped = false;
            pickup.DisallowTheft = true;
            // Adding a VRCPickup moves its object to the Pickup layer, which the Ball's physics and
            // queries use; the grip stays with the mound's other switch.
            grip.layer = interactive;

            var udon = grip.AddComponent<UdonBehaviour>();
            udon.programSource = (AbstractUdonProgramSource)program;
            udon.SyncMethod = Networking.SyncType.None;
            var serialized = new SerializedObject(udon);
            serialized.FindProperty("serializedProgramAsset").objectReferenceValue = ((AbstractUdonProgramSource)program).SerializedProgramAsset;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            // The mound is assigned, not left empty: an empty behaviour reference is not a dependable null in Udon.
            UdonBehaviour mound = null;
            foreach (var candidate in root.GetComponents<UdonBehaviour>())
                if (candidate.programSource != null && candidate.programSource.name == MoundProgram) mound = candidate;
            if (mound == null) throw new System.InvalidOperationException("ManualPitchMound's root lacks " + MoundProgram + ".");
            UmpireConsoleBuilder.Set(udon, "mound", mound);

            GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            visual.name = "Visual";
            visual.layer = LayerMask.NameToLayer("UI");
            Object.DestroyImmediate(visual.GetComponent<Collider>());
            visual.transform.SetParent(grip.transform, false);
            visual.transform.localScale = Vector3.one * GripDiameter;
            var renderer = visual.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

            // The mound shows it in pitcher mode only.
            grip.SetActive(false);
        }
    }
}
