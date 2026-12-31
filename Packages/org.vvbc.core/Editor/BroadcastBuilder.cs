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
    // ├── Logic            Controller, Director, Adapter, PitchAdapter, StatsAdapter (local only)
    // ├── Rig              inactive until START: the brain camera, the virtual cameras, the follow
    // │                    target group and its focus, the desktop key reader
    // ├── Graphics         the overlay's canvas (BroadcastGraphicsBuilder)
    // └── Room             the streaming room (during development the 1B dugout's back passage):
    //                      the fit volume, its marker, the desktop full-screen quad and the desk
    //
    // The desk is made of black.kit.vrcui parts (nested, never copied), laid out in design units of
    // a 2060 x 1143 canvas like the Main Menu (UnifiedMenuBuilder's helpers).
    internal static partial class BroadcastBuilder
    {
        internal const string BroadcastFolder = "Packages/org.vvbc.core/Runtime/Broadcast/";
        internal const string RootFolder = "Packages/org.vvbc.core/Runtime/";
        private const string VrcUi = "Packages/black.kit.vrcui/Runtime/Prefabs/";
        private const string FitMaterialPath = "Packages/org.vvbc.core/Runtime/Materials/MT_BroadcastFit.mat";
        private const string ScreenMaterialPath = "Packages/org.vvbc.core/Runtime/Materials/MT_BroadcastScreen.mat";
        private const string VolumeMaterialPath = "Packages/org.vvbc.core/Runtime/Materials/MT_BroadcastVolume.mat";
        private const string QuadPath = "Packages/org.vvbc.core/Runtime/Meshes/BroadcastFitQuad.asset";
        private const string BlendsPath = "Packages/org.vvbc.core/Runtime/Prefabs/BroadcastBlends.asset";
        internal const string RootName = "VVBCBroadcast";

        // The streaming room (R7, D4): a closed box 12 m under the mound, reached by teleport. The
        // desk stands on the wall toward home plate (+Z), the fit volume to its right (+X).
        private static readonly Vector3 RoomFloor = new Vector3(0f, -12f, -18.5f);
        private static readonly Vector3 RoomSize = new Vector3(8f, 3.2f, 6f);
        private static readonly Vector3 Along = Vector3.right;
        private static readonly Vector3 Across = Vector3.forward;
        private const float DeskDistance = 2.2f;
        private static readonly Vector3 VolumeSize = new Vector3(1.4f, 1.6f, 1.4f);
        // The entries: in both dugouts' back passages (floor y -0.45, 1.94 m wide), on the wall away from the
        // field. This is the 1B one; the 3B one is its mirror image in x. The exit stands on the room's back
        // wall. A player comes out in the middle of the passage, ArrivalDistance from the entry's wall.
        private static readonly Vector3 EntryPoint = new Vector3(-30.461f, -0.45f, 3.611f);
        private static readonly Vector3 EntryWallNormal = new Vector3(1f, 0f, -1f).normalized;
        private const float ArrivalDistance = 1.01f;
        private const string RoomMaterialPath = "Packages/org.vvbc.core/Runtime/Materials/MT_BroadcastRoom.mat";
        private const string LocomotionFolder = "Packages/org.vvbc.core/Runtime/Gameplay/Locomotion/";

        // Cameras (docs/development/broadcast-camera.md#cameras-v1-catalogue).
        private static readonly Vector3 C1Position = new Vector3(12.5f, 6f, -121f);
        private static readonly Vector3 C1Aim = new Vector3(0.22f, 1.43f, -9.01f);
        private const float C1Fov = 2.4f;
        private static readonly Vector3 C2Position = new Vector3(-45f, 17.5f, 24f);
        private static readonly Vector3 C2Aim = new Vector3(-6f, 0f, -16f);
        private const float C2Fov = 26f, C2WideFov = 35f;
        // The low cameras stand on the field, 3 m in front of the wall line of the camera wells and the
        // dugouts, so that no wall hides a player along it (2026-12-27, #106; docs/development/broadcast-camera.md,
        // Low cameras). They are on the line from home plate to the old place (±16.15, 1.6, 8.95), 14 % nearer:
        // the same side of the batter is seen, and the plate shots are that much wider.
        private static readonly Vector3 C3Position = new Vector3(-13.9f, 1.6f, 7.7f);
        private static readonly Vector3 C4Position = new Vector3(13.9f, 1.6f, 7.7f);
        private const float PlateMinFov = 7f, PlateMaxFov = 23f, PlateWideFov = 16f, HomeMinFov = 11.5f;
        private static readonly Vector3 C5Position = new Vector3(0f, 17f, 38f);
        private static readonly Vector3 C5Aim = new Vector3(0f, 0f, -35f);
        private static readonly Vector3 C6Position = new Vector3(45f, 17.5f, 24f);
        private static readonly Vector3 C7Position = new Vector3(62f, 14f, -112f);
        private static readonly Vector3 C8Position = new Vector3(-62f, 14f, -112f);
        private static readonly Vector3 C9Position = new Vector3(-21.5f, 2.2f, -2.5f);
        private static readonly Vector3 C10Position = new Vector3(21.5f, 2.2f, -2.5f);
        private static readonly Vector3 C11Position = new Vector3(0f, 40f, 58f);
        private static readonly Vector3 C12Position = new Vector3(0f, 0.12f, -2.3f);
        private static readonly Vector3 BatterAimRight = new Vector3(0.9f, 1.3f, -0.1f);
        private static readonly Vector3 BatterAimLeft = new Vector3(-0.9f, 1.3f, -0.1f);
        private static readonly Vector3 PitcherAim = new Vector3(0f, 1.6f, -18.7f);
        private static readonly Vector3 PlateAim = new Vector3(0f, 1f, -1f);
        // The sky cam's path over the infield, and the C14 home-run track: the base square scaled by
        // 0.6 toward the diamond's centre, lens 1.6 m high, run home -> 1B -> 2B -> 3B.
        private static readonly Vector3[] SkyPath = { new Vector3(0f, 28f, 12f), new Vector3(0f, 26f, -8f), new Vector3(0f, 24f, -28f) };
        private static readonly Vector3[] InfieldTrack =
        {
            new Vector3(0f, 1.6f, -7.8f), new Vector3(-11.4f, 1.6f, -19.4f), new Vector3(0f, 1.6f, -31.0f), new Vector3(11.4f, 1.6f, -19.4f),
        };
        private const float SkySpeed = 2.5f, DollyLead = 4f;
        // The graphics canvas: alone, far under the field, drawn only by the graphics camera.
        internal static readonly Vector3 GraphicsSpot = new Vector3(0f, -200f, 0f);
        internal const float GraphicsW = 1920f, GraphicsH = 1080f, GraphicsScale = 0.01f;
        internal const int UiLayer = 5;
        // Drawn by the player's own camera, not by the broadcast cameras.
        private const int PlayerLocalLayer = 10;
        private const float NearClip = 0.5f, FarClip = 2000f;
        // What the players see and the broadcast does not: the backstop net (Unity's Water layer).
        private const int UnseenLayer = 4;
        // Never drawn by the broadcast: the net, UI (aids), PlayerLocal, UiMenu, InternalUI.
        // MirrorReflection (18) stays in: it carries the local player's full avatar (PlayerLocal is headless).
        private const int CullingMask = ~((1 << UnseenLayer) | (1 << 5) | (1 << 10) | (1 << 12) | (1 << 19));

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

        // Desk camera buttons, cameras 1..15 (BroadcastDirectorBehaviour.Camera*); "K" = keypad.
        private static readonly string[] CameraKeys = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "K1", "K2", "K3", "K4", "K5", "K6" };
        private static readonly string[] CameraLabels =
        {
            "C1 CENTER", "C2 HIGH 1B", "C3 LOW 1B", "C4 LOW 3B", "C5 HIGH HOME", "C6 HIGH 3B", "C7 LF STAND", "C8 RF STAND",
            "C11 WIDE", "C1W WIDE", "C9 DUG 1B", "C10 DUG 3B", "C12 DIRT", "C13 SKY", "C14 DOLLY",
        };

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
            var pitchAdapter = AddUdon(Child(logic, BroadcastGraphicsBuilder.PitchAdapterName).gameObject, "BroadcastPitchAdapterBehaviour", RootFolder);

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
            // Renders only into the program RenderTexture, never to an eye.
            camera.stereoTargetEye = StereoTargetEyeMask.None;
            // Switched by the controller (ApplyOutputs), like the graphics camera.
            camera.enabled = false;
            var brain = brainObject.gameObject.AddComponent<CinemachineBrain>();
            brain.m_DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Style.Cut, 0f);
            brain.m_CustomBlends = Blends();
            brain.m_ShowDebugText = false;
            brain.m_ShowCameraFrustum = false;
            // Every camera is updated each frame. Smart Update leaves a camera that looks at the ball
            // (moved by physics) on its old direction for the first frame after a cut.
            brain.m_UpdateMethod = CinemachineBrain.UpdateMethod.LateUpdate;

            // Aim targets the director moves, and the target groups the group composers frame.
            var targets = Child(rig, "Targets");
            var focus = Child(targets, "Focus");
            focus.position = ball.transform.position;
            var focusOut = Child(targets, "FocusOut");
            focusOut.position = ball.transform.position;
            var ballLead = Child(targets, "BallLead");
            ballLead.position = ball.transform.position;
            var batterTarget = Child(targets, "Batter");
            batterTarget.position = BatterAimRight;
            var pitcherTarget = Child(targets, "Pitcher");
            pitcherTarget.position = PitcherAim;
            var fielderTarget = Child(targets, "Fielder");
            var runnerTarget = Child(targets, "Runner");
            runnerTarget.position = InfieldTrack[0];
            var platePoint = Child(targets, "Plate");
            platePoint.position = new Vector3(0f, 0.5f, 0f);
            var skyAim = Child(targets, "SkyAim");
            skyAim.position = C5Aim;
            // Equal weights: the director fades a fielder in and out by moving his point from the ball.
            var follow = TargetGroup(targets, "FollowGroup", (ball.transform, 1f, 1f), (focus, 1f, 0.5f), (focusOut, 1f, 0.5f), (ballLead, 1f, 0.5f));
            var batterGroup = TargetGroup(targets, "BatterGroup", (batterTarget, 1f, BroadcastRules.CloseUpFrame * 0.5f));
            var pitcherGroup = TargetGroup(targets, "PitcherGroup", (pitcherTarget, 1f, BroadcastRules.CloseUpFrame * 0.5f));
            var fielderGroup = TargetGroup(targets, "FielderGroup", (fielderTarget, 1f, 1f), (ball.transform, 1f, 1f));
            var plateGroup = TargetGroup(targets, "PlateGroup", (platePoint, 1f, 2f), (ball.transform, 0.7f, 1f));
            var runnerGroup = TargetGroup(targets, "RunnerGroup", (runnerTarget, 1f, 1.4f));

            // The shots, in the order of BroadcastDirectorBehaviour's Shot constants.
            var shotRoot = Child(rig, "Shots");
            var shots = new CinemachineVirtualCamera[BroadcastDirectorBehaviour.ShotCount];
            shots[0] = Vcam(shotRoot, "C1", C1Position, C1Aim, C1Fov);
            shots[1] = Vcam(shotRoot, "C2", C2Position, C2Aim, C2Fov);
            shots[2] = Aimed(Vcam(shotRoot, "C2Wide", C2Position, C2Aim, C2WideFov), ball.transform, false);
            shots[3] = Vcam(shotRoot, "C2Follow", C2Position, C2Aim, BroadcastDirectorBehaviour.C2FollowMaxFov);
            shots[4] = CloseUpOf(Vcam(shotRoot, "C1Tight", C1Position, BatterAimRight, 0.9f), batterGroup);
            shots[5] = Framed(Vcam(shotRoot, "C1W", C1Position, new Vector3(0f, 0.5f, -20f), 10f), follow, 0.6f, 6f, 14f, false);
            shots[6] = CloseUpOf(Vcam(shotRoot, "C3Batter", C3Position, BatterAimRight, 6f), batterGroup);
            shots[7] = CloseUpOf(Vcam(shotRoot, "C3Pitcher", C3Position, PitcherAim, 3.6f), pitcherGroup);
            shots[8] = Framed(Vcam(shotRoot, "C3Plate", C3Position, PlateAim, 11.5f), plateGroup, 0.7f, PlateMinFov, PlateMaxFov, false);
            shots[9] = Aimed(Vcam(shotRoot, "C3PlateWide", C3Position, PlateAim, PlateWideFov), platePoint, false);
            shots[10] = CloseUpOf(Vcam(shotRoot, "C4Pitcher", C4Position, PitcherAim, 3.6f), pitcherGroup);
            shots[11] = CloseUpOf(Vcam(shotRoot, "C4Batter", C4Position, BatterAimLeft, 6f), batterGroup);
            // A batter who walks off stays near the middle of these narrow close-ups.
            foreach (int batterShot in new[] { 6, 11 })
                shots[batterShot].GetCinemachineComponent<CinemachineGroupComposer>().m_SoftZoneWidth = 0.4f;
            shots[12] = Vcam(shotRoot, "C5", C5Position, C5Aim, 28f);
            shots[13] = Aimed(Vcam(shotRoot, "C5Wide", C5Position, C5Aim, 40f), ball.transform, false);
            shots[14] = Vcam(shotRoot, "C5Follow", C5Position, C5Aim, BroadcastDirectorBehaviour.C5FollowMaxFov);
            shots[15] = Framed(Vcam(shotRoot, "C6", C6Position, new Vector3(-6f, 1f, -24f), 6f), fielderGroup, 0.6f, 3f, 12f, true);
            shots[16] = Framed(Vcam(shotRoot, "C7", C7Position, new Vector3(-30f, 1f, -90f), 7f), fielderGroup, 0.6f, 3f, 12f, true);
            shots[17] = Framed(Vcam(shotRoot, "C8", C8Position, new Vector3(30f, 1f, -90f), 7f), fielderGroup, 0.6f, 3f, 12f, true);
            shots[18] = Vcam(shotRoot, "C9", C9Position, new Vector3(-28f, 0.4f, 2.5f), 35f);
            shots[19] = Vcam(shotRoot, "C10", C10Position, new Vector3(28f, 0.4f, 2.5f), 35f);
            shots[20] = Vcam(shotRoot, "C11", C11Position, new Vector3(0f, 0f, -45f), 45f);
            shots[21] = Vcam(shotRoot, "C12", C12Position, new Vector3(0.6f, 1f, 0.2f), 40f);
            var skyCart = SkyCam(shotRoot, skyAim, out shots[22]);
            shots[23] = InfieldDolly(shotRoot, runnerTarget, runnerGroup);
            shots[24] = Framed(Vcam(shotRoot, "C1Runner", C1Position, new Vector3(0f, 1.3f, 0f), 2f), runnerGroup, 0.65f, 1f, 6f, false);
            HoldFollowShots(targets, shots[3], shots[14], director);
            AddBaseShots(targets, shotRoot, shots, director);
            foreach (var shot in shots) shot.m_StandbyUpdate = CinemachineVirtualCameraBase.StandbyUpdateMode.Never;

            // Graphics: drawn over the program picture into the same RenderTexture.
            var graphicsCameraObject = Child(rig, "GraphicsCamera");
            graphicsCameraObject.SetPositionAndRotation(GraphicsSpot + Vector3.back * 1f, Quaternion.identity);
            var graphicsCamera = graphicsCameraObject.gameObject.AddComponent<Camera>();
            graphicsCamera.orthographic = true;
            graphicsCamera.orthographicSize = GraphicsH * GraphicsScale / 2f;
            graphicsCamera.nearClipPlane = 0.1f;
            graphicsCamera.farClipPlane = 2f;
            graphicsCamera.clearFlags = CameraClearFlags.Depth;
            graphicsCamera.cullingMask = 1 << UiLayer;
            graphicsCamera.depth = -9f;
            graphicsCamera.stereoTargetEye = StereoTargetEyeMask.None;
            graphicsCamera.allowMSAA = true;
            graphicsCamera.allowHDR = false;
            graphicsCamera.enabled = false;

            var keys = AddUdon(Child(rig, "Keys").gameObject, "BroadcastKeysBehaviour", BroadcastFolder);

            // ---- Room ----
            var room = Child(root.transform, "Room");
            room.position = RoomFloor;
            BuildRoomShell(room);
            var volume = Child(room, "FitVolume");
            volume.SetPositionAndRotation(RoomFloor + Along * 2.4f + Across * 1.6f + Vector3.up * (VolumeSize.y / 2f + 0.3f), Quaternion.LookRotation(Across));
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
            screenObject.gameObject.layer = PlayerLocalLayer;
            var screen = QuadRenderer(screenObject.gameObject, Material(ScreenMaterialPath, 1f));

            Set(adapter, "ball", ball);
            Set(adapter, "match", FindProgram("MatchControllerBehaviour"));
            Set(adapter, "roster", FindProgram("RosterManagerBehaviour"));
            Set(adapter, "teamNames", FindProgram("MatchTeamMetadataBehaviour"));
            var stats = EnsureStats(logic);
            var deskObject = BuildDesk(room, controller, director, out var desk);
            var graphics = BroadcastGraphicsBuilder.Build(root.transform, adapter, pitchAdapter, stats);
            BuildGates(root.transform, room);

            // ---- Wiring ----
            Set(pitchAdapter, "ball", ball);
            Set(director, "source", adapter);
            Set(director, "ball", ball.transform);
            Set(director, "shots", shots);
            Set(director, "focus", focus);
            Set(director, "focusOut", focusOut);
            Set(director, "ballLead", ballLead);
            Set(director, "batterTarget", batterTarget);
            Set(director, "pitcherTarget", pitcherTarget);
            Set(director, "fielderTarget", fielderTarget);
            Set(director, "runnerTarget", runnerTarget);
            Set(director, "skyCart", skyCart);
            Set(director, "aiFielders", AiActors());
            Set(director, "desk", desk);
            Set(director, "graphics", graphics);
            SetDugouts(director);
            EnsureZoneFrame(logic, director);
            Set(controller, "director", director);
            Set(controller, "desk", desk);
            Set(controller, "graphics", graphics);
            Set(controller, "rig", rig.gameObject);
            Set(controller, "keys", keys.gameObject);
            Set(controller, "programCamera", camera);
            Set(controller, "graphicsCamera", graphicsCamera);
            Set(controller, "fitRenderer", fit);
            Set(controller, "screenRenderer", screen);
            Set(keys, "director", director);
            AddHomeRunReceiver(director);

            fit.enabled = false;
            screen.enabled = false;
            rig.gameObject.SetActive(false);
            HideBackstopNet();
            UploadReadiness.ApplySuperSampledUi(root);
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

        private static CinemachineTargetGroup TargetGroup(Transform parent, string name, params (Transform target, float weight, float radius)[] members)
        {
            var group = Child(parent, name).gameObject.AddComponent<CinemachineTargetGroup>();
            group.m_PositionMode = CinemachineTargetGroup.PositionMode.GroupCenter;
            group.m_RotationMode = CinemachineTargetGroup.RotationMode.Manual;
            group.m_UpdateMethod = CinemachineTargetGroup.UpdateMethod.LateUpdate;
            var targets = new CinemachineTargetGroup.Target[members.Length];
            for (int i = 0; i < members.Length; i++)
                targets[i] = new CinemachineTargetGroup.Target { target = members[i].target, weight = members[i].weight, radius = members[i].radius };
            group.m_Targets = targets;
            return group;
        }

        // Pans after one target; a close-up keeps a wider dead zone and a slower pan.
        private static CinemachineVirtualCamera Aimed(CinemachineVirtualCamera vcam, Transform target, bool closeUp)
        {
            vcam.LookAt = target;
            var composer = vcam.AddCinemachineComponent<CinemachineComposer>();
            SetComposer(composer);
            if (closeUp) CloseUp(composer);
            return vcam;
        }

        // Pans and zooms (FOV only, the lens stays where it is) to keep a target group at `framing` of the frame.
        private static CinemachineVirtualCamera Framed(CinemachineVirtualCamera vcam, CinemachineTargetGroup group, float framing, float minFov,
            float maxFov, bool closeUp)
        {
            vcam.LookAt = group.transform;
            var composer = vcam.AddCinemachineComponent<CinemachineGroupComposer>();
            SetComposer(composer);
            if (closeUp) CloseUp(composer);
            composer.m_GroupFramingSize = framing;
            composer.m_FramingMode = CinemachineGroupComposer.FramingMode.HorizontalAndVertical;
            composer.m_AdjustmentMode = CinemachineGroupComposer.AdjustmentMode.ZoomOnly;
            composer.m_FrameDamping = closeUp ? 1f : 0.8f;
            composer.m_MinimumFOV = minFov;
            composer.m_MaximumFOV = maxFov;
            return vcam;
        }

        // The close-up of one player: his group (BroadcastRules.CloseUpFrame high) fills the frame at any
        // distance, from the center camera (about 122 m) to a batter who walks past the low ones.
        private static CinemachineVirtualCamera CloseUpOf(CinemachineVirtualCamera vcam, CinemachineTargetGroup group)
        {
            return Framed(vcam, group, 1f, 0.5f, 15f, true);
        }

        private static void CloseUp(CinemachineComposer composer)
        {
            composer.m_HorizontalDamping = 1f;
            composer.m_VerticalDamping = 1f;
            composer.m_DeadZoneWidth = 0.2f;
            composer.m_DeadZoneHeight = 0.2f;
            composer.m_SoftZoneWidth = 0.8f;
            composer.m_SoftZoneHeight = 0.8f;
            composer.m_LookaheadTime = 0f;
        }

        // C13: a cart running over the infield from behind home toward center field; the director
        // puts it back at the start whenever the shot goes on air.
        private static CinemachineDollyCart SkyCam(Transform parent, Transform aim, out CinemachineVirtualCamera vcam)
        {
            var path = Child(parent, "C13Path").gameObject.AddComponent<CinemachineSmoothPath>();
            path.m_Looped = false;
            path.m_Waypoints = Waypoints(SkyPath);
            var cart = Child(parent, "C13Cart").gameObject.AddComponent<CinemachineDollyCart>();
            cart.m_Path = path;
            cart.m_PositionUnits = CinemachinePathBase.PositionUnits.Distance;
            cart.m_Speed = SkySpeed;
            cart.m_Position = 0f;
            cart.m_UpdateMethod = CinemachineDollyCart.UpdateMethod.Update;
            cart.transform.position = SkyPath[0];
            vcam = Aimed(Vcam(cart.transform, "C13", SkyPath[0], aim.position, 50f), aim, false);
            return cart;
        }

        // C14: a lens 1.6 m high on a loop inside the base paths, kept a few metres ahead of the
        // runner (auto dolly) and turned toward him.
        private static CinemachineVirtualCamera InfieldDolly(Transform parent, Transform runner, CinemachineTargetGroup runnerGroup)
        {
            var path = Child(parent, "C14Track").gameObject.AddComponent<CinemachineSmoothPath>();
            path.m_Looped = true;
            path.m_Waypoints = Waypoints(InfieldTrack);
            var vcam = Framed(Vcam(parent, "C14", InfieldTrack[0], runner.position + Vector3.forward, 30f), runnerGroup, 0.65f, 8f, 30f, false);
            vcam.Follow = runner;
            var dolly = vcam.AddCinemachineComponent<CinemachineTrackedDolly>();
            dolly.m_Path = path;
            dolly.m_PositionUnits = CinemachinePathBase.PositionUnits.Distance;
            dolly.m_XDamping = dolly.m_YDamping = dolly.m_ZDamping = 0.5f;
            dolly.m_CameraUp = CinemachineTrackedDolly.CameraUpMode.Default;
            dolly.m_AutoDolly = new CinemachineTrackedDolly.AutoDolly(true, DollyLead, 2, 5);
            return vcam;
        }

        private static CinemachineSmoothPath.Waypoint[] Waypoints(Vector3[] points)
        {
            var waypoints = new CinemachineSmoothPath.Waypoint[points.Length];
            for (int i = 0; i < points.Length; i++) waypoints[i] = new CinemachineSmoothPath.Waypoint { position = points[i], roll = 0f };
            return waypoints;
        }

        // The brain cuts by default; the follow shots' zoom in is a 1.2 s ease from the wide shot.
        private static CinemachineBlenderSettings Blends()
        {
            var blends = AssetDatabase.LoadAssetAtPath<CinemachineBlenderSettings>(BlendsPath);
            if (blends == null)
            {
                blends = ScriptableObject.CreateInstance<CinemachineBlenderSettings>();
                AssetDatabase.CreateAsset(blends, BlendsPath);
            }
            blends.m_CustomBlends = new[] { Ease("C2Wide", "C2Follow"), Ease("C5Wide", "C5Follow"), Ease("C3PlateWide", "C3Plate"),
                Ease("StealC5Wide", "StealC5"), Ease("StealC2Wide", "StealC2") };
            EditorUtility.SetDirty(blends);
            AssetDatabase.SaveAssets();
            return blends;
        }

        private static CinemachineBlenderSettings.CustomBlend Ease(string from, string to)
        {
            return new CinemachineBlenderSettings.CustomBlend
            {
                m_From = from, m_To = to,
                m_Blend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Style.EaseInOut, 1.2f),
            };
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
            go.transform.SetPositionAndRotation(RoomFloor + Across * DeskDistance + Vector3.up * 1.15f,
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
            Text(rect, "Keys", Pad, belowY + 70f, MonitorW, 44f, "Keys:  0 AUTO  /  1-9 cameras  /  keypad 1-6 C1W C9 C10 C12 C13 C14", FontSmall, MutedText, TextAlignmentOptions.MidlineLeft);

            // Cameras.
            float y = HeaderH + 20f;
            Text(rect, "CameraLabel", RightX, y, 300f, 64f, "CAMERA", FontNormal, MutedText, TextAlignmentOptions.MidlineLeft);
            var cameraGroup = Group(rect, "CameraGroup");
            var auto = Select(rect, "Auto", RightX + RightW - 260f, y, 260f, 64f, "AUTO", cameraGroup, desk, "_AutoToggled", false);
            y += 80f;
            // BroadcastDirectorBehaviour.Camera1..15 in order, labelled with the desktop key (BroadcastKeysBehaviour).
            const float buttonGap = 12f, buttonH = 62f;
            float buttonW = (RightW - 2f * buttonGap) / 3f;
            var cameras = new Toggle[CameraKeys.Length];
            for (int i = 0; i < cameras.Length; i++)
            {
                float bx = RightX + (i % 3) * (buttonW + buttonGap);
                float by = y + (i / 3) * (buttonH + buttonGap);
                cameras[i] = Select(rect, "Camera" + (i + 1), bx, by, buttonW, buttonH, CameraKeys[i] + "  " + CameraLabels[i], cameraGroup, desk,
                    "_CameraToggled", false);
            }

            // Output.
            y += 5f * (buttonH + buttonGap) + 8f;
            UnifiedMenuBuilder.Part("Atoms/Panels/HorizontalLine", rect, "Line", RightX, y, RightW, 4f);
            y += 14f;
            Text(rect, "OutputLabel", RightX, y, 300f, 50f, "OUTPUT", FontNormal, MutedText, TextAlignmentOptions.MidlineLeft);
            y += 56f;
            Text(rect, "ResolutionLabel", RightX, y, 300f, 64f, "RESOLUTION", FontNormal, TextColor, TextAlignmentOptions.MidlineLeft);
            var resolutionGroup = Group(rect, "ResolutionGroup");
            float resW = 150f, resX = RightX + RightW - 3f * resW - 2f * 10f;
            var resolutions = new[]
            {
                Select(rect, "Res720", resX, y, resW, 64f, "720p", resolutionGroup, desk, "_ResolutionToggled", false),
                Select(rect, "Res1080", resX + resW + 10f, y, resW, 64f, "1080p", resolutionGroup, desk, "_ResolutionToggled", true),
                Select(rect, "Res4K", resX + 2f * (resW + 10f), y, resW, 64f, "4K", resolutionGroup, desk, "_ResolutionToggled", false),
            };
            y += 84f;
            Text(rect, "GraphicsLabel", RightX, y, 420f, 64f, "GRAPHICS", FontNormal, TextColor, TextAlignmentOptions.MidlineLeft);
            // The switch body lays out to the right of its rect: its right edge is set back by SwitchInset.
            var graphicsSwitch = Switch(rect, "Graphics", RightX + RightW - SwitchInset, y + 32f, "Off", "On", desk, "_GraphicsToggled");
            graphicsSwitch.SetIsOnWithoutNotify(true);
            y += 84f;
            Text(rect, "FullScreenHint", RightX, y, RightW, 64f, "DESKTOP: STEP INTO THE AREA FOR FULL SCREEN", FontSmall, MutedText, TextAlignmentOptions.MidlineLeft);

            var confirm = ConfirmModal(rect, desk, stop);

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
            Set(desk, "graphicsToggle", graphicsSwitch);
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
        private static GameObject ConfirmModal(RectTransform parent, UdonBehaviour desk, Button stop)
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
            FadeInOnClick(stop, rect);
            rect.gameObject.SetActive(false);
            return rect.gameObject;
        }

        // The vrcui modal starts in its Idle state (transparent, not interactable) and opens on its
        // FadeIn trigger: STOP activates it (_StopPressed, the first listener) and then fades it in.
        internal static void FadeInOnClick(Button button, RectTransform modal)
        {
            foreach (var animator in modal.GetComponentsInChildren<Animator>(true))
            {
                if (animator.name != "ModalBG" && animator.name != "ModalPane") continue;
                UnityEventTools.AddStringPersistentListener(button.onClick, new UnityEngine.Events.UnityAction<string>(animator.SetTrigger), "FadeIn");
            }
        }

        // ---- Room ----

        // Floor, ceiling and four walls (cubes with their colliders) around RoomFloor, inside faces lit
        // by a small emissive material (the room gets no baked light).
        private static void BuildRoomShell(Transform room)
        {
            var shell = Child(room, "Shell");
            var material = RoomMaterial();
            const float t = 0.2f;
            Vector3 s = RoomSize;
            Slab(shell, "Floor", new Vector3(0f, -t / 2f, 0f), new Vector3(s.x + 2f * t, t, s.z + 2f * t), material);
            Slab(shell, "Ceiling", new Vector3(0f, s.y + t / 2f, 0f), new Vector3(s.x + 2f * t, t, s.z + 2f * t), material);
            Slab(shell, "WallFront", new Vector3(0f, s.y / 2f, s.z / 2f + t / 2f), new Vector3(s.x, s.y, t), material);
            Slab(shell, "WallBack", new Vector3(0f, s.y / 2f, -s.z / 2f - t / 2f), new Vector3(s.x, s.y, t), material);
            Slab(shell, "WallRight", new Vector3(s.x / 2f + t / 2f, s.y / 2f, 0f), new Vector3(t, s.y, s.z), material);
            Slab(shell, "WallLeft", new Vector3(-s.x / 2f - t / 2f, s.y / 2f, 0f), new Vector3(t, s.y, s.z), material);
        }

        private static void Slab(Transform parent, string name, Vector3 localCentre, Vector3 size, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localCentre;
            go.transform.localScale = size;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            GameObjectUtility.SetStaticEditorFlags(go, 0);
        }

        private static Material RoomMaterial()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(RoomMaterialPath);
            if (material == null)
            {
                material = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(material, RoomMaterialPath);
            }
            material.SetColor("_Color", new Color(0.16f, 0.18f, 0.20f, 1f));
            material.SetFloat("_Glossiness", 0.1f);
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", new Color(0.22f, 0.24f, 0.27f, 1f));
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            EditorUtility.SetDirty(material);
            return material;
        }

        // Teleport gates (TeleportGateBehaviour, interact): an entry in each dugout's passage to the room's
        // centre facing the desk, the exit on the room's back wall back to the passage the player came from
        // (each entry sets the exit's destination; the 1B passage until one was used).
        private static void BuildGates(Transform root, Transform room)
        {
            var gates = Child(root, "Gates");
            var inRoom = Child(gates, "RoomArrival");
            inRoom.SetPositionAndRotation(RoomFloor + Across * 0.2f, Quaternion.LookRotation(Across));
            var inFirst = PassageArrival(gates, "PassageArrival", false);
            var exit = Gate(room, "Exit", RoomFloor - Across * (RoomSize.z / 2f - 0.06f) + Vector3.up * 1.3f, Across, "EXIT", "Leave the broadcast room",
                inFirst);
            BuildEntry(gates, "Entry", false, inRoom, exit, inFirst);
            BuildEntry(gates, "EntryThird", true, inRoom, exit, PassageArrival(gates, "PassageArrivalThird", true));
        }

        private static Vector3 OnSide(Vector3 firstBase, bool third) => third ? new Vector3(-firstBase.x, firstBase.y, firstBase.z) : firstBase;

        private static Transform PassageArrival(Transform gates, string name, bool third)
        {
            var normal = OnSide(EntryWallNormal, third);
            var arrival = Child(gates, name);
            arrival.SetPositionAndRotation(OnSide(EntryPoint, third) + normal * ArrivalDistance, Quaternion.LookRotation(-normal));
            return arrival;
        }

        private static void BuildEntry(Transform gates, string name, bool third, Transform inRoom, UdonBehaviour exit, Transform wayBack)
        {
            var normal = OnSide(EntryWallNormal, third);
            var entry = Gate(gates, name, OnSide(EntryPoint, third) + normal * 0.06f + Vector3.up * 1.3f, normal, "BROADCAST ROOM", "Broadcast room", inRoom);
            Set(entry, "returnGate", exit);
            Set(entry, "returnDestination", wayBack);
        }

        // A wall plate facing `normal` with a label; interacting moves the local player to `destination`.
        private static UdonBehaviour Gate(Transform parent, string name, Vector3 position, Vector3 normal, string label, string interactText,
            Transform destination)
        {
            var plate = GameObject.CreatePrimitive(PrimitiveType.Cube);
            plate.name = name;
            plate.layer = parent.gameObject.layer;
            plate.transform.SetParent(parent, false);
            plate.transform.SetPositionAndRotation(position, Quaternion.LookRotation(-normal));
            plate.transform.localScale = new Vector3(0.7f, 0.32f, 0.04f);
            var renderer = plate.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = VolumeMaterialOpaque();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var gate = AddUdon(plate, "TeleportGateBehaviour", LocomotionFolder);
            gate.interactText = interactText;
            Set(gate, "destination", destination);
            Set(gate, "teleportOnInteract", true);
            Set(gate, "teleportOnEnter", false);
            // The passages are in the dugouts' zones (docs/development/dugout-voice.md): every gate tells it.
            var voice = FindProgram("DugoutVoiceBehaviour");
            if (voice != null) Set(gate, "teleportListener", voice);

            var textObject = new GameObject("Label", typeof(RectTransform));
            textObject.layer = parent.gameObject.layer;
            textObject.transform.SetParent(parent, false);
            textObject.transform.SetPositionAndRotation(position + normal * 0.03f, Quaternion.LookRotation(-normal));
            var canvas = textObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var rect = (RectTransform)textObject.transform;
            rect.sizeDelta = new Vector2(700f, 320f);
            rect.localScale = Vector3.one * 0.001f;
            var text = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            text.layer = textObject.layer;
            text.transform.SetParent(rect, false);
            var tmp = text.GetComponent<TextMeshProUGUI>();
            if (_font != null) tmp.font = _font;
            tmp.text = label;
            tmp.fontSize = 60f; // "BROADCAST ROOM" is 0.58 m wide on the 0.70 m plate
            tmp.color = Color.white;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableWordWrapping = false;
            tmp.raycastTarget = false;
            var textRect = (RectTransform)text.transform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = textRect.offsetMax = Vector2.zero;
            return gate;
        }

        private static Material VolumeMaterialOpaque()
        {
            const string path = "Packages/org.vvbc.core/Runtime/Materials/MT_BroadcastGate.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(material, path);
            }
            material.SetColor("_Color", new Color(0.05f, 0.25f, 0.45f, 1f));
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", new Color(0.05f, 0.22f, 0.40f, 1f));
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            EditorUtility.SetDirty(material);
            return material;
        }

        // ---- Helpers ----

        private static UdonBehaviour FindProgram(string program)
        {
            foreach (var u in Object.FindObjectsOfType<UdonBehaviour>(true))
                if (u.programSource != null && u.programSource.name == program) return u;
            Debug.LogWarning("[VVBC] Broadcast: no " + program + " in the open scene; left unset");
            return null;
        }

        // The director hears the home-run effect (MatchPresentationBehaviour.homeRunReceivers); a
        // receiver left over from an earlier build (destroyed, so null) is dropped.
        private static void AddHomeRunReceiver(UdonBehaviour director)
        {
            var presentation = FindProgram("MatchPresentationBehaviour");
            if (presentation == null) return;
            var list = new System.Collections.Generic.List<UdonBehaviour>();
            // Read untyped: the table keeps the array as Component[], which a read as UdonBehaviour[] does not find.
            if (presentation.publicVariables.TryGetVariableValue("homeRunReceivers", out object value) && value is Component[] existing)
                foreach (var receiver in existing)
                    if (receiver is UdonBehaviour u && u != null && u != director) list.Add(u);
            list.Add(director);
            Undo.RecordObject(presentation, "Build VVBC broadcast");
            Set(presentation, "homeRunReceivers", list.ToArray());
            EditorUtility.SetDirty(presentation);
            if (PrefabUtility.IsPartOfPrefabInstance(presentation)) PrefabUtility.RecordPrefabInstancePropertyModifications(presentation);
        }

        internal static UdonBehaviour FindBall()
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

        internal static Transform Child(Transform parent, string name)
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

        internal static UdonBehaviour AddUdon(GameObject go, string className, string folder)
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

        internal static void Set(UdonBehaviour udon, string symbol, object value) => UmpireConsoleBuilder.Set(udon, symbol, value);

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
