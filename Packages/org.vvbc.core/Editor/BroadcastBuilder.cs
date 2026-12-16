using System;
using Cinemachine;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // Builds the broadcast camera into the open scene (docs/development/broadcast-camera.md),
    // VVBC > Broadcast > Build In Open Scene; an existing VVBCBroadcast root is replaced.
    //
    // VVBCBroadcast
    // ├── Logic            Controller, Director, Adapter (local only)
    // ├── Rig              inactive until START: the brain camera, the virtual cameras, the follow
    // │                    target group and its focus, the desktop key reader
    // └── Room             the streaming room (during development the 1B dugout's back passage):
    //                      the fit volume, its marker, the desktop full-screen quad and the desk
    //
    // The desk is made of black.kit.vrcui parts (nested, never copied), laid out in design units of
    // a 2060 x 1143 canvas like the Main Menu (UnifiedMenuBuilder's helpers).
    internal static class BroadcastBuilder
    {
        private const string BroadcastFolder = "Packages/org.vvbc.core/Runtime/Broadcast/";
        private const string RootFolder = "Packages/org.vvbc.core/Runtime/";
        private const string VrcUi = "Packages/black.kit.vrcui/Runtime/Prefabs/";
        private const string FitMaterialPath = "Packages/org.vvbc.core/Runtime/Materials/MT_BroadcastFit.mat";
        private const string ScreenMaterialPath = "Packages/org.vvbc.core/Runtime/Materials/MT_BroadcastScreen.mat";
        private const string VolumeMaterialPath = "Packages/org.vvbc.core/Runtime/Materials/MT_BroadcastVolume.mat";
        private const string QuadPath = "Packages/org.vvbc.core/Runtime/Meshes/BroadcastFitQuad.asset";
        private const string BlendsPath = "Packages/org.vvbc.core/Runtime/Prefabs/BroadcastBlends.asset";
        internal const string RootName = "VVBCBroadcast";

        // Development streaming room: the 1B dugout's back passage, floor y -0.45, about 2 m wide,
        // running along (1, 0, 1). The desk stands on the north-west wall, the volume beside it.
        private static readonly Vector3 RoomFloor = new Vector3(-29.7f, -0.45f, 2.85f);
        private static readonly Vector3 Along = new Vector3(1f, 0f, 1f).normalized;
        private static readonly Vector3 Across = new Vector3(-1f, 0f, 1f).normalized;
        private static readonly Vector3 VolumeSize = new Vector3(1.4f, 1.6f, 1.4f);

        // Cameras (docs/development/broadcast-camera.md#cameras-v1-catalogue).
        private static readonly Vector3 C1Position = new Vector3(12.5f, 6f, -121f);
        private static readonly Vector3 C1Aim = new Vector3(0.22f, 1.43f, -9.01f);
        private const float C1Fov = 2.4f;
        private static readonly Vector3 C2Position = new Vector3(-45f, 17.5f, 24f);
        private static readonly Vector3 C2Aim = new Vector3(-6f, 0f, -16f);
        private const float C2Fov = 26f, C2WideFov = 35f, C2FollowMinFov = 8f, C2FollowMaxFov = 35f;
        private const float NearClip = 0.5f, FarClip = 2000f;
        // Never drawn by the broadcast: UI (aids), PlayerLocal, UiMenu, MirrorReflection, InternalUI.
        private const int CullingMask = ~((1 << 5) | (1 << 10) | (1 << 12) | (1 << 18) | (1 << 19));

        // Desk layout (design units).
        private const float W = 2060f, H = 1143f, DeskWidthMetres = 1.55f;
        private const float Pad = 40f, MonitorW = 1152f, MonitorH = 648f, HeaderH = 88f;
        private const float RightX = Pad + MonitorW + 40f, RightW = W - Pad - RightX;
        private const float FontSmall = 22f, FontNormal = 28f, FontLarge = 40f;
        private const float SwitchInset = 150f;
        private const float PartScale = UnifiedMenuBuilder.PartScale;
        private static readonly Color TextColor = new Color(0.93f, 0.95f, 0.96f, 1f);
        private static readonly Color MutedText = new Color(0.62f, 0.70f, 0.74f, 1f);
        private static readonly Color DotOff = new Color(0.40f, 0.45f, 0.48f, 1f);

        private static TMP_FontAsset _font;

        [MenuItem("VVBC/Broadcast/Build In Open Scene")]
        internal static void BuildInOpenScene()
        {
            var ball = FindBall();
            if (ball == null) throw new InvalidOperationException("No BallBehaviour in the open scene");
            _font = ReadVrcUiFont();
            var old = GameObject.Find(RootName);
            if (old != null) Undo.DestroyObjectImmediate(old);

            var root = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(root, "Build VVBC broadcast");
            var logic = Child(root.transform, "Logic");
            var controller = AddUdon(Child(logic, "Controller").gameObject, "BroadcastControllerBehaviour", BroadcastFolder);
            var director = AddUdon(Child(logic, "Director").gameObject, "BroadcastDirectorBehaviour", BroadcastFolder);
            var adapter = AddUdon(Child(logic, "Adapter").gameObject, "BroadcastAdapterBehaviour", RootFolder);

            // ---- Rig ----
            var rig = Child(root.transform, "Rig");
            var brainObject = Child(rig, "ProgramCamera");
            brainObject.SetPositionAndRotation(C1Position, Quaternion.LookRotation(C1Aim - C1Position));
            var camera = brainObject.gameObject.AddComponent<Camera>();
            camera.fieldOfView = C1Fov;
            camera.nearClipPlane = NearClip;
            camera.farClipPlane = FarClip;
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.cullingMask = CullingMask;
            camera.allowMSAA = true;
            camera.allowHDR = false;
            camera.depth = -10f;
            var brain = brainObject.gameObject.AddComponent<CinemachineBrain>();
            brain.m_DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Style.Cut, 0f);
            brain.m_CustomBlends = Blends();
            brain.m_ShowDebugText = false;
            brain.m_ShowCameraFrustum = false;

            var focus = Child(rig, "Focus");
            focus.position = ball.transform.position;
            var groupObject = Child(rig, "FollowGroup");
            var group = groupObject.gameObject.AddComponent<CinemachineTargetGroup>();
            group.m_Targets = new[]
            {
                new CinemachineTargetGroup.Target { target = ball.transform, weight = 1f, radius = 1f },
                new CinemachineTargetGroup.Target { target = focus, weight = 0.5f, radius = 1f },
            };

            var c1 = Vcam(rig, "C1", C1Position, C1Aim, C1Fov);
            var c2 = Vcam(rig, "C2", C2Position, C2Aim, C2Fov);
            var c2Wide = Vcam(rig, "C2Wide", C2Position, C2Aim, C2WideFov);
            c2Wide.LookAt = ball.transform;
            var composer = c2Wide.AddCinemachineComponent<CinemachineComposer>();
            SetComposer(composer);
            var c2Follow = Vcam(rig, "C2Follow", C2Position, C2Aim, C2FollowMaxFov);
            c2Follow.LookAt = group.transform;
            var groupComposer = c2Follow.AddCinemachineComponent<CinemachineGroupComposer>();
            SetComposer(groupComposer);
            groupComposer.m_GroupFramingSize = 0.45f;
            groupComposer.m_FramingMode = CinemachineGroupComposer.FramingMode.Vertical;
            groupComposer.m_AdjustmentMode = CinemachineGroupComposer.AdjustmentMode.ZoomOnly;
            groupComposer.m_MinimumFOV = C2FollowMinFov;
            groupComposer.m_MaximumFOV = C2FollowMaxFov;
            groupComposer.m_FrameDamping = 0.8f;

            var keys = AddUdon(Child(rig, "Keys").gameObject, "BroadcastKeysBehaviour", BroadcastFolder);

            // ---- Room ----
            var room = Child(root.transform, "Room");
            room.position = RoomFloor;
            var volume = Child(room, "FitVolume");
            volume.SetPositionAndRotation(RoomFloor + Along * 1.9f + Vector3.up * (VolumeSize.y / 2f + 0.3f), Quaternion.LookRotation(Along));
            volume.localScale = VolumeSize;
            var fit = QuadRenderer(volume.gameObject, Material(FitMaterialPath, 0f));
            var marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
            marker.name = "Marker";
            Object.DestroyImmediate(marker.GetComponent<Collider>());
            marker.transform.SetParent(volume, false);
            var markerRenderer = marker.GetComponent<MeshRenderer>();
            markerRenderer.sharedMaterial = VolumeMaterial();
            markerRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            markerRenderer.receiveShadows = false;
            var screenObject = Child(room, "DesktopFullScreen");
            var screen = QuadRenderer(screenObject.gameObject, Material(ScreenMaterialPath, 1f));

            var deskObject = BuildDesk(room, controller, director, out var desk);

            // ---- Wiring ----
            Set(adapter, "ball", ball);
            Set(director, "source", adapter);
            Set(director, "ball", ball.transform);
            Set(director, "shots", new[] { c1, c2, c2Wide, c2Follow });
            Set(director, "focus", focus);
            Set(director, "aiFielders", AiActors());
            Set(director, "desk", desk);
            Set(controller, "director", director);
            Set(controller, "desk", desk);
            Set(controller, "rig", rig.gameObject);
            Set(controller, "keys", keys.gameObject);
            Set(controller, "programCamera", camera);
            Set(controller, "fitRenderer", fit);
            Set(controller, "screenRenderer", screen);
            Set(keys, "controller", controller);
            Set(keys, "director", director);

            fit.enabled = false;
            screen.enabled = false;
            rig.gameObject.SetActive(false);
            Selection.activeGameObject = deskObject;
            EditorSceneManager.MarkSceneDirty(root.scene);
            Debug.Log("[VVBC] Broadcast built in " + root.scene.name + " (ball " + PathOf(ball.transform) + ")");
        }

        // ---- Rig ----

        private static CinemachineVirtualCamera Vcam(Transform parent, string name, Vector3 position, Vector3 aim, float fov)
        {
            var t = Child(parent, name);
            t.SetPositionAndRotation(position, Quaternion.LookRotation(aim - position));
            var vcam = t.gameObject.AddComponent<CinemachineVirtualCamera>();
            vcam.Priority = 0;
            var lens = vcam.m_Lens;
            lens.FieldOfView = fov;
            lens.NearClipPlane = NearClip;
            lens.FarClipPlane = FarClip;
            vcam.m_Lens = lens;
            return vcam;
        }

        private static void SetComposer(CinemachineComposer composer)
        {
            composer.m_HorizontalDamping = 0.3f;
            composer.m_VerticalDamping = 0.5f;
            composer.m_DeadZoneWidth = 0.1f;
            composer.m_DeadZoneHeight = 0.1f;
            composer.m_SoftZoneWidth = 0.6f;
            composer.m_SoftZoneHeight = 0.6f;
            composer.m_LookaheadTime = 0.25f;
            composer.m_LookaheadSmoothing = 5f;
        }

        // The brain cuts by default; the follow shot's zoom in is a 1.2 s ease from the wide shot.
        private static CinemachineBlenderSettings Blends()
        {
            var blends = AssetDatabase.LoadAssetAtPath<CinemachineBlenderSettings>(BlendsPath);
            if (blends == null)
            {
                blends = ScriptableObject.CreateInstance<CinemachineBlenderSettings>();
                AssetDatabase.CreateAsset(blends, BlendsPath);
            }
            blends.m_CustomBlends = new[]
            {
                new CinemachineBlenderSettings.CustomBlend
                {
                    m_From = "C2Wide", m_To = "C2Follow",
                    m_Blend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Style.EaseInOut, 1.2f),
                },
            };
            EditorUtility.SetDirty(blends);
            AssetDatabase.SaveAssets();
            return blends;
        }

        // ---- Output ----

        // The fit quad: UVs 0..1 (the shader places it over the frame), bounds large enough that no
        // camera ever culls it.
        private static Mesh Quad()
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(QuadPath);
            if (mesh != null) return mesh;
            mesh = new Mesh { name = "BroadcastFitQuad" };
            mesh.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f) };
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
            mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);
            AssetDatabase.CreateAsset(mesh, QuadPath);
            return mesh;
        }

        private static Material Material(string path, float mode)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(Shader.Find("VVBC/Broadcast Fit"));
                AssetDatabase.CreateAsset(material, path);
            }
            material.SetFloat("_Mode", mode);
            material.SetTexture("_MainTex", null);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material VolumeMaterial()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(VolumeMaterialPath);
            if (material == null)
            {
                material = new Material(Shader.Find("VVBC/Unlit Transparent"));
                AssetDatabase.CreateAsset(material, VolumeMaterialPath);
            }
            material.SetColor("_Color", new Color(0.35f, 0.75f, 1f, 0.06f));
            material.SetFloat("_Cull", 0f);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static MeshRenderer QuadRenderer(GameObject go, Material material)
        {
            go.AddComponent<MeshFilter>().sharedMesh = Quad();
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            return renderer;
        }

        // ---- Desk ----

        private static GameObject BuildDesk(Transform room, UdonBehaviour controller, UdonBehaviour director, out UdonBehaviour desk)
        {
            var go = new GameObject("Desk", typeof(RectTransform));
            go.transform.SetParent(room, false);
            go.transform.SetPositionAndRotation(RoomFloor + Across * 0.8f + Vector3.up * 1.15f,
                Quaternion.LookRotation(Across) * Quaternion.Euler(15f, 0f, 0f));
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            go.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 2f;
            go.AddComponent<GraphicRaycaster>();
            var rect = (RectTransform)go.transform;
            rect.sizeDelta = new Vector2(W, H);
            rect.localScale = Vector3.one * (DeskWidthMetres / W);
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(W, H, 1f);
            go.AddComponent<VRC.SDK3.Components.VRCUiShape>();
            desk = AddUdon(go, "BroadcastDeskBehaviour", BroadcastFolder);

            UnifiedMenuBuilder.Part("Atoms/Panels/PanelWithBorder", rect, "Background", 0f, 0f, W, H).GetComponent<Image>().raycastTarget = false;

            // Header.
            Text(rect, "Title", Pad, 14f, 360f, 60f, "BROADCAST", FontLarge, TextColor, TextAlignmentOptions.MidlineLeft);
            var onAirDot = Dot(rect, "OnAirDot", 420f, 32f, 26f);
            var status = Text(rect, "Status", 462f, 14f, 220f, 60f, "OFF", FontNormal, TextColor, TextAlignmentOptions.MidlineLeft);
            var summary = Text(rect, "Summary", 700f, 14f, 700f, 60f, "1080p", FontNormal, MutedText, TextAlignmentOptions.MidlineLeft);
            var start = Button(rect, "Start", W - Pad - 320f, 12f, 320f, 64f, "START", desk, "_StartPressed");
            var stop = Button(rect, "Stop", W - Pad - 320f, 12f, 320f, 64f, "STOP", desk, "_StopPressed");
            stop.gameObject.SetActive(false);

            // Program monitor.
            var monitorPanel = UnifiedMenuBuilder.Part("Atoms/Panels/Panel", rect, "Monitor", Pad, HeaderH + 20f, MonitorW, MonitorH);
            monitorPanel.GetComponent<Image>().raycastTarget = false;
            monitorPanel.GetComponent<Image>().color = Color.black;
            var monitor = new GameObject("Feed", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage)).GetComponent<RawImage>();
            monitor.transform.SetParent(rect, false);
            Place((RectTransform)monitor.transform, Pad + 8f, HeaderH + 28f, MonitorW - 16f, MonitorH - 16f);
            monitor.raycastTarget = false;
            monitor.enabled = false;
            var monitorOff = Text(rect, "MonitorOff", Pad, HeaderH + 20f, MonitorW, MonitorH, "OFF", 96f, MutedText, TextAlignmentOptions.Center);
            var shot = Text(rect, "Shot", Pad + 24f, HeaderH + 32f, 520f, 48f, "", FontNormal, TextColor, TextAlignmentOptions.MidlineLeft);
            var mode = Text(rect, "Mode", Pad + MonitorW - 324f, HeaderH + 32f, 300f, 48f, "", FontNormal, TextColor, TextAlignmentOptions.MidlineRight);

            float belowY = HeaderH + 20f + MonitorH + 24f;
            Text(rect, "InFrameLabel", Pad, belowY, 460f, 50f, "VRC CAMERA IN FRAME", FontNormal, TextColor, TextAlignmentOptions.MidlineLeft);
            var inFrameDot = Dot(rect, "InFrameDot", Pad + 470f, belowY + 12f, 26f);
            var inFrame = Text(rect, "InFrame", Pad + 510f, belowY, 200f, 50f, "NO", FontNormal, TextColor, TextAlignmentOptions.MidlineLeft);
            Text(rect, "Keys", Pad, belowY + 70f, MonitorW, 44f, "Keys:  1 C1  /  2 C2  /  0 AUTO  /  keypad . desktop full screen", FontSmall, MutedText, TextAlignmentOptions.MidlineLeft);

            // Cameras.
            float y = HeaderH + 20f;
            Text(rect, "CameraLabel", RightX, y, 300f, 64f, "CAMERA", FontNormal, MutedText, TextAlignmentOptions.MidlineLeft);
            var cameraGroup = Group(rect, "CameraGroup");
            var auto = Select(rect, "Auto", RightX + RightW - 260f, y, 260f, 64f, "AUTO", cameraGroup, desk, "_AutoToggled", false);
            y += 84f;
            float buttonW = (RightW - 2f * 16f) / 3f;
            var cameras = new[]
            {
                Select(rect, "Camera1", RightX, y, buttonW, 72f, "1  C1 CENTER", cameraGroup, desk, "_CameraToggled", false),
                Select(rect, "Camera2", RightX + buttonW + 16f, y, buttonW, 72f, "2  C2 HIGH 1B", cameraGroup, desk, "_CameraToggled", false),
            };

            // Output.
            y = 560f;
            UnifiedMenuBuilder.Part("Atoms/Panels/HorizontalLine", rect, "Line", RightX, y, RightW, 4f);
            y += 24f;
            Text(rect, "OutputLabel", RightX, y, 300f, 50f, "OUTPUT", FontNormal, MutedText, TextAlignmentOptions.MidlineLeft);
            y += 66f;
            Text(rect, "ResolutionLabel", RightX, y, 300f, 64f, "RESOLUTION", FontNormal, TextColor, TextAlignmentOptions.MidlineLeft);
            var resolutionGroup = Group(rect, "ResolutionGroup");
            float resW = 150f, resX = RightX + RightW - 3f * resW - 2f * 10f;
            var resolutions = new[]
            {
                Select(rect, "Res720", resX, y, resW, 64f, "720p", resolutionGroup, desk, "_ResolutionToggled", false),
                Select(rect, "Res1080", resX + resW + 10f, y, resW, 64f, "1080p", resolutionGroup, desk, "_ResolutionToggled", true),
                Select(rect, "Res4K", resX + 2f * (resW + 10f), y, resW, 64f, "4K", resolutionGroup, desk, "_ResolutionToggled", false),
            };
            y += 92f;
            Text(rect, "FullScreenLabel", RightX, y, 420f, 64f, "DESKTOP FULL SCREEN", FontNormal, TextColor, TextAlignmentOptions.MidlineLeft);
            // The switch body lays out to the right of its rect: its right edge is set back by SwitchInset.
            var fullScreen = Switch(rect, "FullScreen", RightX + RightW - SwitchInset, y + 32f, "Off", "On", desk, "_FullScreenToggled");

            var confirm = ConfirmModal(rect, desk);

            Set(desk, "controller", controller);
            Set(desk, "director", director);
            Set(desk, "statusText", status);
            Set(desk, "onAirDot", onAirDot);
            Set(desk, "summaryText", summary);
            Set(desk, "startButton", start.gameObject);
            Set(desk, "stopButton", stop.gameObject);
            Set(desk, "stopConfirm", confirm);
            Set(desk, "monitor", monitor);
            Set(desk, "monitorOff", monitorOff.gameObject);
            Set(desk, "shotText", shot);
            Set(desk, "modeText", mode);
            Set(desk, "autoToggle", auto);
            Set(desk, "cameraToggles", cameras);
            Set(desk, "resolutionToggles", resolutions);
            Set(desk, "fullScreenToggle", fullScreen);
            Set(desk, "cameraInFrameText", inFrame);
            Set(desk, "cameraInFrameDot", inFrameDot);
            MenuBuilder.TriggerUiShapeColliders(go);
            return go;
        }

        private static TextMeshProUGUI Text(Transform parent, string name, float x, float y, float w, float h, string text, float size, Color color,
            TextAlignmentOptions alignment)
        {
            var label = UnifiedMenuBuilder.Label(parent, name, x, y, w, h, text, size, color);
            if (_font != null) label.font = _font;
            label.alignment = alignment;
            return label;
        }

        private static Image Dot(Transform parent, string name, float x, float y, float side)
        {
            var image = UnifiedMenuBuilder.Part("Atoms/Panels/Panel", parent, name, x, y, side, side).GetComponent<Image>();
            image.raycastTarget = false;
            image.color = DotOff;
            return image;
        }

        private static Button Button(Transform parent, string name, float x, float y, float w, float h, string label, UdonBehaviour target, string eventName)
        {
            var rect = UnifiedMenuBuilder.Part("Atoms/Buttons/Button", parent, name, x, y, w, h);
            var button = rect.GetComponent<Button>();
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            var text = rect.GetComponentInChildren<TextMeshProUGUI>(true);
            if (_font != null && text.font == null) text.font = _font;
            text.text = label;
            text.enableAutoSizing = false;
            text.fontSize = FontNormal / PartScale;
            text.color = TextColor;
            UnifiedMenuBuilder.OnClick(button, target, eventName);
            return button;
        }

        private static ToggleGroup Group(Transform parent, string name)
        {
            var group = Child(parent, name).gameObject.AddComponent<ToggleGroup>();
            group.allowSwitchOff = false;
            return group;
        }

        private static Toggle Select(Transform parent, string name, float x, float y, float w, float h, string label, ToggleGroup group,
            UdonBehaviour target, string eventName, bool on)
        {
            var rect = UnifiedMenuBuilder.Part("Molecules/ButtonTab/SelectButton", parent, name, x, y, w, h);
            var toggle = rect.GetComponent<Toggle>();
            var text = rect.GetComponentInChildren<TextMeshProUGUI>(true);
            if (text != null)
            {
                text.text = label;
                text.enableAutoSizing = false;
                text.fontSize = FontSmall / PartScale;
                text.enableWordWrapping = false;
            }
            toggle.navigation = new Navigation { mode = Navigation.Mode.None };
            toggle.group = group;
            toggle.SetIsOnWithoutNotify(on);
            if (toggle.graphic != null) toggle.graphic.canvasRenderer.SetAlpha(on ? 1f : 0f);
            UnityEventTools.AddStringPersistentListener(toggle.onValueChanged, target.SendCustomEvent, eventName);
            return toggle;
        }

        // vrcui's TextLSlideSwitch at its own proportions, right edge at `right`, centred on `centreY`.
        private static Toggle Switch(RectTransform parent, string name, float right, float centreY, string offText, string onText,
            UdonBehaviour target, string eventName)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(VrcUi + "Molecules/Toggle/TextLSlideSwitch.prefab");
            if (asset == null) throw new InvalidOperationException("black.kit.vrcui part missing: TextLSlideSwitch");
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
            go.name = name;
            go.layer = parent.gameObject.layer;
            var rect = (RectTransform)go.transform;
            var size = rect.sizeDelta * PartScale;
            Place(rect, right - size.x, centreY - size.y / 2f, size.x, size.y);
            rect.localScale = Vector3.one * PartScale;
            rect.sizeDelta = size / PartScale;
            var toggle = rect.GetComponent<Toggle>();
            toggle.navigation = new Navigation { mode = Navigation.Mode.None };
            toggle.SetIsOnWithoutNotify(false);
            UnityEventTools.AddStringPersistentListener(toggle.onValueChanged, target.SendCustomEvent, eventName);
            var label = rect.Find("SlideBody/Label");
            if (label != null) label.GetComponent<TextMeshProUGUI>().text = "";
            var off = rect.Find("SlideBody/Body/SlideSwitchBody/Off");
            var on = rect.Find("SlideBody/Body/SlideSwitchBody/On");
            if (off != null) off.GetComponent<TextMeshProUGUI>().text = offText;
            if (on != null) on.GetComponent<TextMeshProUGUI>().text = onText;
            return toggle;
        }

        // STOP's confirmation over the whole desk, hidden.
        private static GameObject ConfirmModal(RectTransform parent, UdonBehaviour desk)
        {
            var rect = UnifiedMenuBuilder.Part("Organisms/Modal/ConfirmModal", parent, "StopConfirm", 0f, 0f, W, H);
            rect.SetAsLastSibling();
            foreach (var label in rect.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (label.name == "Label" && label.transform.parent.name == "TitlePane") label.text = "STOP BROADCAST";
                else if (label.name == "Details") label.text = "Stop the broadcast? The feed ends at once.";
                else if (label.name == "Label" && label.transform.parent.parent.name == "OK") label.text = "STOP";
                else if (label.name == "Label" && label.transform.parent.parent.name == "Cancel") label.text = "CANCEL";
            }
            foreach (var button in rect.GetComponentsInChildren<Button>(true))
            {
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                UnifiedMenuBuilder.OnClick(button, desk, button.name == "OK" ? "_StopConfirmed" : "_StopCancelled");
            }
            rect.gameObject.SetActive(false);
            return rect.gameObject;
        }

        // ---- Helpers ----

        private static UdonBehaviour FindBall()
        {
            UdonBehaviour first = null;
            foreach (var u in Object.FindObjectsOfType<UdonBehaviour>(true))
            {
                if (u.programSource == null || u.programSource.name != "BallBehaviour") continue;
                if (PathOf(u.transform) == "HomePlateSet/SharedRig/Ball") return u;
                if (first == null) first = u;
            }
            return first;
        }

        private static Transform[] AiActors()
        {
            var list = new System.Collections.Generic.List<Transform>();
            foreach (var u in Object.FindObjectsOfType<UdonBehaviour>(true))
                if (u.programSource != null && u.programSource.name == "AiActorBehaviour") list.Add(u.transform);
            list.Sort((a, b) => string.CompareOrdinal(PathOf(a), PathOf(b)));
            return list.ToArray();
        }

        private static Transform Child(Transform parent, string name)
        {
            var go = parent is RectTransform ? new GameObject(name, typeof(RectTransform)) : new GameObject(name);
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        private static void Place(RectTransform rect, float x, float y, float w, float h)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(w, h);
            rect.localScale = Vector3.one;
            rect.anchoredPosition = new Vector2(x + w / 2f, -(y + h / 2f));
        }

        private static UdonBehaviour AddUdon(GameObject go, string className, string folder)
        {
            var program = UmpireConsoleBuilder.EnsureProgram(className, folder);
            var udon = go.AddComponent<UdonBehaviour>();
            udon.programSource = program;
            var so = new SerializedObject(udon);
            so.FindProperty("serializedProgramAsset").objectReferenceValue = program.SerializedProgramAsset;
            so.ApplyModifiedPropertiesWithoutUndo();
            // Local only: the component's own default (Unknown) is run as Continuous.
            udon.SyncMethod = Networking.SyncType.None;
            return udon;
        }

        private static void Set(UdonBehaviour udon, string symbol, object value) => UmpireConsoleBuilder.Set(udon, symbol, value);

        private static string PathOf(Transform t)
        {
            string path = t.name;
            for (var p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
            return path;
        }

        private static TMP_FontAsset ReadVrcUiFont()
        {
            var button = AssetDatabase.LoadAssetAtPath<GameObject>(VrcUi + "Atoms/Buttons/Button.prefab");
            var label = button != null ? button.GetComponentInChildren<TextMeshProUGUI>(true) : null;
            return label != null && label.font != null ? label.font : VVBCFonts.Default;
        }
    }
}
