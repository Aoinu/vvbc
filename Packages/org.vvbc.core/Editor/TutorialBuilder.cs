using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // Builds the tutorial (docs/development/tutorial.md): Runtime/Prefabs/Tutorial.prefab (the room's
    // Behaviour, the four places with their panels, two practice lanes) and TutorialPartnerParts.prefab
    // (the partner with a ball and a ThrowAim of its own, made when a player first comes in), and
    // places it in the open scene's TutorialSpace. All positions are metres from that root.
    internal static class TutorialBuilder
    {
        internal const string PrefabPath = Prefabs + "Tutorial.prefab", PartsPath = Prefabs + "TutorialPartnerParts.prefab";
        internal const string SpaceName = "TutorialSpace", BallName = "TutorialBall", AimName = "TutorialThrowAim";
        private const string Prefabs = "Packages/org.vvbc.core/Runtime/Prefabs/", RuntimeFolder = "Packages/org.vvbc.core/Runtime/";
        private const string BaseModelGuid = "8044f62ec37cf9a46935cc32f2dd1ebc";
        private const int IgnoreRaycast = 2;

        private static readonly string[] Programs =
        {
            "TutorialPanelBehaviour", "TutorialPartnerBehaviour", "TutorialFieldingBehaviour", "TutorialBattingBehaviour",
            "TutorialPitchingBehaviour", "TutorialPerksBehaviour", "TutorialBehaviour",
        };

        private static readonly Vector3 BasePoint = new Vector3(-6f, 0f, 20f);

        [MenuItem("VVBC/Tutorial/Build Prefabs")]
        internal static void Build()
        {
            foreach (var name in Programs) UmpireConsoleBuilder.EnsureProgram(name, RuntimeFolder);
            BuildParts();
            BuildTutorial();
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
            Connect(scene);
            EditorSceneManager.MarkSceneDirty(scene);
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
                Link(Own("TutorialPerksBehaviour"), "menu", menu);

                // The scene's own look: the avatar of its AI bodies, the parts of its other lanes.
                var body = all.FirstOrDefault(u => HomePlateConnections.IsProgram(u, "AiActorBehaviour"));
                var bodyAsset = body != null ? PrefabUtility.GetCorrespondingObjectFromSource(body.gameObject) : null;
                if (bodyAsset != null) UnifiedMenuBuilder.SetInScene(fielding, "bodyPrefab", bodyAsset.transform.root.gameObject);
                var other = all.FirstOrDefault(u => HomePlateConnections.IsProgram(u, "LocalLaneBehaviour") && !u.transform.IsChildOf(tutorial));
                var lanePart = other != null ? UdonFields.Read<GameObject>(other, "partsPrefab") : null;
                foreach (var lane in parts.Where(u => HomePlateConnections.IsProgram(u, "LocalLaneBehaviour")))
                    if (lanePart != null) UnifiedMenuBuilder.SetInScene(lane, "partsPrefab", lanePart);
            }
        }

        private static void Link(UdonBehaviour target, string symbol, UdonBehaviour value)
        {
            if (value != null) UnifiedMenuBuilder.SetInScene(target, symbol, value);
            else Debug.LogWarning("[VVBC] tutorial: nothing in the scene for " + symbol);
        }
    }
}
