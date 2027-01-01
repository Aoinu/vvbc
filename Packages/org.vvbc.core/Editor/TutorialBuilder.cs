using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // Builds the tutorial (docs/development/tutorial.md): Runtime/Prefabs/Tutorial.prefab (the room's
    // Behaviour, the four places with their panels, two practice lanes), TutorialPartnerParts.prefab
    // (the partner with a ball and a ThrowAim of its own, made when a player first comes in) and
    // TutorialGuide.prefab (the clubhouse's board and arrows), and places them in the open scene's
    // TutorialSpace and Clubhouse. All positions are metres from that root.
    internal static class TutorialBuilder
    {
        internal const string PrefabPath = Prefabs + "Tutorial.prefab", PartsPath = Prefabs + "TutorialPartnerParts.prefab";
        internal const string SpaceName = "TutorialSpace", BallName = "TutorialBall", AimName = "TutorialThrowAim";
        private const string Prefabs = "Packages/org.vvbc.core/Runtime/Prefabs/", RuntimeFolder = "Packages/org.vvbc.core/Runtime/";
        private const string BaseModelGuid = "8044f62ec37cf9a46935cc32f2dd1ebc";
        private const int IgnoreRaycast = 2;
        // The guide in the clubhouse (docs/development/clubhouse.md); metres from the clubhouse's origin.
        internal const string GuidePath = Prefabs + "TutorialGuide.prefab", ClubhouseName = "Clubhouse";
        private const string GuideMaterialPath = RuntimeFolder + "Materials/MT_TutorialGuide.mat";
        // The way to the field is 2.8 m wide and begins at z -5.2; the board stands just inside it.
        private const float GuideZ = -5.32f, GuideHeight = 2.3f, GuideCentre = 1.32f, GuideScale = 0.002f;
        // From the board, past the furniture, to the tutorial's door.
        private static readonly Vector2[] Route = { new Vector2(-0.9f, -4.0f), new Vector2(-5.0f, -4.0f), new Vector2(-6.15f, -0.9f) };
        private const float RouteStep = 0.72f, RouteSide = 0.46f, RouteY = 0.012f;

        private static readonly string[] Programs =
        {
            "TutorialPanelBehaviour", "TutorialPartnerBehaviour", "TutorialFieldingBehaviour", "TutorialBattingBehaviour",
            "TutorialPitchingBehaviour", "TutorialPerksBehaviour", "TutorialBehaviour", "TutorialGuideBehaviour",
        };

        // What points at the mound and at the release plate (tutorial.md, step 3-1).
        private const string MarkMotionPath = RuntimeFolder + "Animations/TutorialMark.controller";
        private const float MarkSeconds = 1.2f, MoundMarkScale = 0.002f, PlateMarkScale = 0.0007f;
        // On the mound's centre, read from the entrance.
        private static readonly Vector3 MoundPoint = new Vector3(2.05f, 0.3f, 7.76f);

        private static readonly Vector3 BasePoint = new Vector3(-6f, 0.003f, 20f);

        [MenuItem("VVBC/Tutorial/Build Prefabs")]
        internal static void Build()
        {
            foreach (var name in Programs) UmpireConsoleBuilder.EnsureProgram(name, RuntimeFolder);
            BuildParts();
            BuildTutorial();
            BuildGuide();
        }

        // ---- The guide in the clubhouse ----

        [MenuItem("VVBC/Tutorial/Build Guide")]
        internal static void BuildGuide()
        {
            UmpireConsoleBuilder.EnsureProgram("TutorialGuideBehaviour", RuntimeFolder);
            UnifiedMenuBuilder.UseVrcUiFont();
            var root = new GameObject("TutorialGuide");
            try
            {
                var udon = UnifiedMenuBuilder.AddUdon(root, "TutorialGuideBehaviour", RuntimeFolder);
                var shown = new GameObject("Shown");
                shown.transform.SetParent(root.transform, false);

                var board = GameObject.CreatePrimitive(PrimitiveType.Cube);
                board.name = "Board";
                board.transform.SetParent(shown.transform, false);
                board.transform.localPosition = new Vector3(0f, GuideHeight / 2f, GuideZ - 0.04f);
                board.transform.localScale = new Vector3(2.78f, GuideHeight, 0.06f);
                board.GetComponent<MeshRenderer>().sharedMaterial = GuideMaterial();
                // Behind the canvas, so that it does not take the pointer; as high as the way.
                Object.DestroyImmediate(board.GetComponent<Collider>());
                var stop = new GameObject("Stop");
                stop.transform.SetParent(shown.transform, false);
                var box = stop.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, 1.4f, GuideZ - 0.12f);
                box.size = new Vector3(2.9f, 2.8f, 0.2f);

                var screen = MenuBuilder.MakeCanvas(shown.transform, "Screen", UnifiedMenuBuilder.GuideW, UnifiedMenuBuilder.GuideH, GuideScale, 0);
                // A canvas is read from behind its forward; the reader looks towards -Z.
                screen.localPosition = new Vector3(0f, GuideCentre, GuideZ);
                screen.localRotation = Quaternion.Euler(0f, 180f, 0f);
                UnifiedMenuBuilder.BuildTutorialGuideBoard(screen, udon);

                BuildRoute(shown.transform);
                UnifiedMenuBuilder.Set(udon, "guide", shown);

                var logic = new GameObject("Logic");
                logic.transform.SetParent(root.transform, false);
                MenuTextTable.Apply(root, logic.transform);
                MenuBuilder.TriggerUiShapeColliders(root);
                UploadReadiness.ApplySuperSampledUi(root);
                // Closed only once the saved data is read.
                shown.SetActive(false);
                PrefabUtility.SaveAsPrefabAsset(root, GuidePath);
            }
            finally { Object.DestroyImmediate(root); }
            Debug.Log("[VVBC] built " + GuidePath);
        }

        private static Material GuideMaterial()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(GuideMaterialPath);
            if (material == null)
            {
                material = new Material(Shader.Find("Unlit/Color"));
                AssetDatabase.CreateAsset(material, GuideMaterialPath);
            }
            material.color = UnifiedMenuBuilder.Ground;
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
            return material;
        }

        private static void BuildRoute(Transform parent)
        {
            var go = new GameObject("Route", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            go.AddComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            var rect = (RectTransform)go.transform;
            const float unit = 0.002f;
            rect.sizeDelta = Vector2.zero;
            rect.localScale = Vector3.one * unit;
            rect.localPosition = new Vector3(0f, RouteY, 0f);
            // Read from above: its right is +X, its up +Z.
            rect.localRotation = Quaternion.Euler(90f, 0f, 0f);
            int index = 1;
            float left = 0f;
            for (int i = 0; i + 1 < Route.Length; i++)
            {
                Vector2 way = Route[i + 1] - Route[i];
                float length = way.magnitude, degrees = Mathf.Atan2(way.y, way.x) * Mathf.Rad2Deg, at = left;
                for (; at <= length; at += RouteStep)
                    UnifiedMenuBuilder.RouteMark(rect, index++, (Route[i] + way / length * at) / unit, degrees, RouteSide / unit);
                left = at - length;
            }
        }

        // ---- The partner's parts ----

        private static void BuildParts()
        {
            var root = new GameObject("TutorialPartnerParts");
            try
            {
                var partner = UnifiedMenuBuilder.AddUdon(root, "TutorialPartnerBehaviour", RuntimeFolder);
                var ball = Program(Nested("Ball", root.transform, BallName), "BallBehaviour");
                var aimRoot = Nested("ThrowAim", root.transform, AimName);
                var aim = Program(aimRoot, "ThrowAimBehaviour");

                // The one base of the room is the only one aimed at.
                var targets = aimRoot.transform.Find("Targets");
                foreach (Transform other in targets) other.gameObject.SetActive(other.name == "FirstBase");
                var target = targets.Find("FirstBase");
                target.localPosition = new Vector3(BasePoint.x, target.localPosition.y, BasePoint.z);
                Write(aim, "targets", new[] { Program(target.gameObject, "TargetBehaviour") });
                foreach (var marker in new[] { "Marker2B", "Marker3B", "MarkerHome" })
                    aimRoot.transform.Find("Tracker/" + marker).gameObject.SetActive(false);

                Write(ball, "localOnly", true);
                Write(ball, "throwAim", aim);
                UnifiedMenuBuilder.Set(partner, "ball", ball);
                UnifiedMenuBuilder.Set(partner, "aim", aim);
                PrefabUtility.SaveAsPrefabAsset(root, PartsPath);
            }
            finally { Object.DestroyImmediate(root); }
            Debug.Log("[VVBC] built " + PartsPath);
        }

        // ---- The places ----

        private static void BuildTutorial()
        {
            UnifiedMenuBuilder.UseVrcUiFont();
            var root = new GameObject("Tutorial") { layer = IgnoreRaycast };
            try
            {
                // Beside the lanes, not over them: batting feedback does not move its 3D parts under a collider.
                var space = new GameObject("Room") { layer = IgnoreRaycast };
                space.transform.SetParent(root.transform, false);
                var room = UnifiedMenuBuilder.AddUdon(space, "TutorialBehaviour", RuntimeFolder);
                var min = UdonFields.Read(room, "roomMin", Vector3.zero);
                var max = UdonFields.Read(room, "roomMax", Vector3.zero);
                var box = space.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.center = (min + max) / 2f;
                box.size = max - min;

                var fielding = Place(root.transform, "Fielding", "TutorialFieldingBehaviour", room);
                var batting = Place(root.transform, "Batting", "TutorialBattingBehaviour", room);
                var pitching = Place(root.transform, "Pitching", "TutorialPitchingBehaviour", room);
                var perks = Place(root.transform, "Perks", "TutorialPerksBehaviour", null);

                UnifiedMenuBuilder.Set(fielding, "partsPrefab", AssetDatabase.LoadAssetAtPath<GameObject>(PartsPath));
                UnifiedMenuBuilder.Set(fielding, "bodyPrefab", AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs + "AiActor.prefab"));
                UnifiedMenuBuilder.Set(fielding, "throwSpot", Point(fielding.transform, "ThrowSpot", new Vector3(-6.95f, 0f, 16.5f), 180f));
                UnifiedMenuBuilder.Set(fielding, "baseSpot", Point(fielding.transform, "BaseSpot", BasePoint + new Vector3(0f, 0f, 0.3f), 180f));
                UnifiedMenuBuilder.Set(fielding, "nearSpot", Point(fielding.transform, "NearSpot", new Vector3(-7.9f, 0f, 16.5f), 180f));

                UnifiedMenuBuilder.BuildTutorialFielding(Panel(fielding, "@tut.fielding", 5, 1, TutorialFieldingBehaviour.StepBase,
                    new Vector3(-5.35f, 1.55f, 8.3f), new Vector3(-6.95f, 1.6f, 6.5f), 1.4f, out var done));
                done();
                UnifiedMenuBuilder.BuildTutorialBatting(Panel(batting, "@tut.batting", 3, 2, TutorialBattingBehaviour.StepHit,
                    new Vector3(-0.85f, 1.55f, 9.2f), new Vector3(-3.3f, 1.6f, 7.1f), 1.4f, out done));
                done();
                UnifiedMenuBuilder.BuildTutorialPitching(Panel(pitching, "@tut.pitching", 5, 3, TutorialPitchingBehaviour.StepBreaking,
                    new Vector3(3.6f, 1.75f, 9.4f), new Vector3(2.05f, 1.9f, 7.7f), 1.4f, out done));
                done();
                UnifiedMenuBuilder.BuildPitchVerdict(pitching.transform, pitching);
                var motion = MarkMotion();
                var moundMark = UnifiedMenuBuilder.BuildMark(pitching.transform, "MoundMark", "@tut.markMound", MoundMarkScale, false, motion);
                moundMark.transform.localPosition = MoundPoint;
                UnifiedMenuBuilder.Set(pitching, "moundMark", moundMark);
                UnifiedMenuBuilder.Set(pitching, "plateMark", UnifiedMenuBuilder.BuildMark(pitching.transform, "PlateMark", "@tut.markPlate", PlateMarkScale, true, motion));
                UnifiedMenuBuilder.BuildTutorialPerks(Panel(perks, "@tut.perks", 3, 4, TutorialPerksBehaviour.StepHow,
                    new Vector3(6.75f, 1.79f, 8.92f), new Vector3(6.75f, 1.79f, 5f), 2.88f, out done));
                done();

                UnifiedMenuBuilder.Set(room, "fielding", fielding);
                UnifiedMenuBuilder.Set(room, "batting", batting);
                UnifiedMenuBuilder.Set(room, "pitching", pitching);
                UnifiedMenuBuilder.Set(room, "perks", perks);
                float[] centres = { -6.95f, -2.45f, 2.05f, 6.75f };
                UnifiedMenuBuilder.Set(room, "entrances", centres.Select((x, i) =>
                    Point(root.transform, "Entrance" + (i + 1), new Vector3(x, 0f, 5.6f), 0f)).ToArray());

                var logic = new GameObject("Logic");
                logic.transform.SetParent(root.transform, false);
                MenuTextTable.Apply(root, logic.transform);
                MenuBuilder.TriggerUiShapeColliders(root);
                UploadReadiness.ApplySuperSampledUi(root);

                // After the texts: the lanes have their own, in their prefab.
                var battingLane = Lane(root.transform, "BattingLane", new Vector3(-2.45f, 0f, 7.4f), 0f, true);
                var pitchingLane = Lane(root.transform, "PitchingLane", new Vector3(2.05f, 0f, 26.2f), 180f, false);

                UnifiedMenuBuilder.Set(batting, "lane", battingLane);
                UnifiedMenuBuilder.Set(pitching, "lane", pitchingLane);
                UnifiedMenuBuilder.Set(room, "battingLane", battingLane);
                UnifiedMenuBuilder.Set(room, "pitchingLane", pitchingLane);
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally { Object.DestroyImmediate(root); }
            Debug.Log("[VVBC] built " + PrefabPath);
        }

        // The marks' one motion, over and over: the arrow bobs, the ring spreads and fades. The assets are kept over a rebuild.
        private static AnimatorController MarkMotion()
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(MarkMotionPath);
            if (controller == null) controller = AnimatorController.CreateAnimatorControllerAtPath(MarkMotionPath);
            var machine = controller.layers[0].stateMachine;
            var state = machine.states.Select(s => s.state).FirstOrDefault(s => s.name == "Point");
            if (state == null) state = machine.AddState("Point");
            machine.defaultState = state;
            var clip = state.motion as AnimationClip;
            if (clip == null)
            {
                clip = new AnimationClip { name = "Point" };
                AssetDatabase.AddObjectToAsset(clip, controller);
                state.motion = clip;
            }
            clip.ClearCurves();
            clip.frameRate = 60f;
            void Curve(string path, Type type, string property, AnimationCurve curve) =>
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, type, property), curve);
            const float low = -UnifiedMenuBuilder.MarkArrowTop - UnifiedMenuBuilder.MarkArrowBob, high = -UnifiedMenuBuilder.MarkArrowTop + UnifiedMenuBuilder.MarkArrowBob;
            Curve("Arrow", typeof(RectTransform), "m_AnchoredPosition.y",
                new AnimationCurve(new Keyframe(0f, high, 0f, 0f), new Keyframe(MarkSeconds / 2f, low, 0f, 0f), new Keyframe(MarkSeconds, high, 0f, 0f)));
            var spread = AnimationCurve.Linear(0f, 0.65f, MarkSeconds, 1.1f);
            Curve("Ring", typeof(RectTransform), "m_LocalScale.x", spread);
            Curve("Ring", typeof(RectTransform), "m_LocalScale.y", spread);
            Curve("Ring", typeof(Image), "m_Color.a", new AnimationCurve(new Keyframe(0f, 1f, 0f, 0f), new Keyframe(MarkSeconds, 0f, -2f / MarkSeconds, 0f)));
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            EditorUtility.SetDirty(clip);
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssetIfDirty(controller);
            return controller;
        }

        private static UnifiedMenuBuilder.TutorialPanel Panel(UdonBehaviour station, string title, int steps, int number, int againStep,
            Vector3 at, Vector3 from, float metres, out Action finish)
        {
            var go = new GameObject("Panel");
            go.transform.SetParent(station.transform, false);
            // A canvas is read from behind its forward.
            go.transform.localPosition = at;
            go.transform.localRotation = Quaternion.LookRotation(at - from);
            var udon = UnifiedMenuBuilder.AddUdon(go, "TutorialPanelBehaviour", RuntimeFolder);
            var screen = MenuBuilder.MakeCanvas(go.transform, "Screen", UnifiedMenuBuilder.TutorialW, UnifiedMenuBuilder.TutorialH,
                metres / UnifiedMenuBuilder.TutorialW, 0);
            var panel = new UnifiedMenuBuilder.TutorialPanel(screen, udon, station, title, steps, "vvbc.tutorial.done" + number, againStep);
            finish = panel.Finish;
            return panel;
        }

        // A practice lane made on request; the steps switch it, not its own switches and page.
        private static UdonBehaviour Lane(Transform root, string name, Vector3 at, float yaw, bool bats)
        {
            var go = Nested("LocalPracticeLane", root, name);
            go.transform.localPosition = at;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            var lane = Program(go, "LocalLaneBehaviour");
            Write(lane, "createOnRequest", true);
            foreach (var u in go.GetComponentsInChildren<UdonBehaviour>(true))
                if (HomePlateConnections.IsProgram(u, "LocalLaneSwitchBehaviour") || !bats && HomePlateConnections.IsProgram(u, "BatSpawnSwitchBehaviour")) u.gameObject.SetActive(false);
            UdonFields.Read<Canvas>(lane, "settingsCanvas").gameObject.SetActive(false);
            // The room has its own mound.
            go.transform.Find("Visual/Mound").gameObject.SetActive(false);
            return lane;
        }

        private static UdonBehaviour Place(Transform root, string name, string program, UdonBehaviour room)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            var place = UnifiedMenuBuilder.AddUdon(go, program, RuntimeFolder);
            if (room != null) UnifiedMenuBuilder.Set(place, "room", room);
            return place;
        }

        private static Transform Point(Transform parent, string name, Vector3 at, float yaw)
        {
            var point = new GameObject(name).transform;
            point.SetParent(parent, false);
            point.localPosition = at;
            point.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return point;
        }

        private static GameObject Nested(string prefab, Transform parent, string name)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs + prefab + ".prefab");
            if (asset == null) throw new InvalidOperationException("No " + prefab + ".prefab");
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
            go.name = name;
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            return go;
        }

        private static UdonBehaviour Program(GameObject root, string program)
        {
            var found = root.GetComponentsInChildren<UdonBehaviour>(true).FirstOrDefault(u => HomePlateConnections.IsProgram(u, program));
            if (found == null) throw new InvalidOperationException(root.name + " has no " + program);
            return found;
        }

        // A variable of a nested prefab: an override of the new prefab.
        private static void Write(UdonBehaviour udon, string symbol, object value)
        {
            UnifiedMenuBuilder.Set(udon, symbol, value);
            UdonFields.MarkChanged(udon);
        }

        // ---- Scene ----

        [MenuItem("VVBC/Tutorial/Place In Open Scene")]
        internal static void PlaceInOpenScene()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var space = scene.GetRootGameObjects().FirstOrDefault(r => r.name == SpaceName);
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (space == null || asset == null) { Debug.LogWarning("[VVBC] the tutorial needs " + SpaceName + " in the scene and " + PrefabPath); return; }
            if (space.transform.Find(asset.name) == null)
            {
                var placed = (GameObject)PrefabUtility.InstantiatePrefab(asset, space.transform);
                Undo.RegisterCreatedObjectUndo(placed, "Place tutorial");
            }
            // The core has no model of a base: the field's own, where the assets package is there.
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(BaseModelGuid));
            if (model != null && space.transform.Find("Base") == null)
            {
                var bag = (GameObject)PrefabUtility.InstantiatePrefab(model, space.transform);
                bag.name = "Base";
                bag.transform.localPosition = BasePoint;
                Undo.RegisterCreatedObjectUndo(bag, "Place tutorial");
            }
            PlaceGuide(scene);
            Connect(scene);
            EditorSceneManager.MarkSceneDirty(scene);
        }

        private static void PlaceGuide(Scene scene)
        {
            var house = scene.GetRootGameObjects().FirstOrDefault(r => r.name == ClubhouseName);
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(GuidePath);
            if (house == null || asset == null) { Debug.LogWarning("[VVBC] the guide needs " + ClubhouseName + " in the scene and " + GuidePath); return; }
            if (house.transform.Find(asset.name) != null) return;
            Undo.RegisterCreatedObjectUndo(PrefabUtility.InstantiatePrefab(asset, house.transform), "Place tutorial guide");
        }

        // The scene's references of every tutorial; also from the menu's Connect.
        internal static void Connect(Scene scene)
        {
            var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<UdonBehaviour>(true)).ToArray();
            UdonBehaviour First(string program) => all.FirstOrDefault(u => HomePlateConnections.IsProgram(u, program));
            foreach (var room in all.Where(u => HomePlateConnections.IsProgram(u, "TutorialBehaviour")))
            {
                // Each keeps its whole variable table as one override: start again from the prefab.
                var tutorial = room.transform.parent;
                var parts = tutorial.GetComponentsInChildren<UdonBehaviour>(true);
                UdonBehaviour Own(string program)
                {
                    var found = parts.First(u => HomePlateConnections.IsProgram(u, program));
                    if (PrefabUtility.IsPartOfPrefabInstance(found)) PrefabUtility.RevertObjectOverride(found, InteractionMode.UserAction);
                    return found;
                }
                Link(Own("TutorialBehaviour"), "roster", First("RosterManagerBehaviour"));
                var menu = First("UnifiedMenuNavigationBehaviour");
                var fielding = Own("TutorialFieldingBehaviour");
                Link(fielding, "menu", menu);
                Link(fielding, "settings", First("FieldingPlayerSettingsBehaviour"));
                Link(Own("TutorialPitchingBehaviour"), "menu", menu);
                var perks = Own("TutorialPerksBehaviour");
                Link(perks, "menu", menu);
                var last = UdonFields.ReadReference(perks, "panel");
                if (PrefabUtility.IsPartOfPrefabInstance(last)) PrefabUtility.RevertObjectOverride(last, InteractionMode.UserAction);
                Link(last, "finishListener", First("TutorialGuideBehaviour"));

                // The scene's own look: the avatar of its AI bodies, the parts of its other lanes.
                var body = all.FirstOrDefault(u => HomePlateConnections.IsProgram(u, "AiActorBehaviour"));
                var bodyAsset = body != null ? PrefabUtility.GetCorrespondingObjectFromSource(body.gameObject) : null;
                if (bodyAsset != null) UnifiedMenuBuilder.SetInScene(fielding, "bodyPrefab", bodyAsset.transform.root.gameObject);
                var other = all.FirstOrDefault(u => HomePlateConnections.IsProgram(u, "LocalLaneBehaviour") && !u.transform.IsChildOf(tutorial));
                var lanePart = other != null ? UdonFields.Read<GameObject>(other, "partsPrefab") : null;
                foreach (var lane in parts.Where(u => HomePlateConnections.IsProgram(u, "LocalLaneBehaviour")))
                {
                    // Also from the prefab: the scene keeps only the entries of the object list that differed, so after
                    // the tutorial was built anew an old table names other objects (the bat switches became the parts
                    // prefab, which the home plate then hid, and the next lane's mound with it).
                    if (PrefabUtility.IsPartOfPrefabInstance(lane)) PrefabUtility.RevertObjectOverride(lane, InteractionMode.UserAction);
                    foreach (var (symbol, program) in HomePlateConnections.LaneMenuLinks) Link(lane, symbol, First(program));
                    if (lanePart != null) UnifiedMenuBuilder.SetInScene(lane, "partsPrefab", lanePart);
                }
            }
        }

        private static void Link(UdonBehaviour target, string symbol, UdonBehaviour value)
        {
            if (value != null) UnifiedMenuBuilder.SetInScene(target, symbol, value);
            else Debug.LogWarning("[VVBC] tutorial: nothing in the scene for " + symbol);
        }
    }
}
