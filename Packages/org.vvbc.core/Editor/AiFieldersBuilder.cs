using System;
using System.Collections.Generic;
using TMPro;
using TsukimiCode.UdonTools.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // AI fielders (docs/development/ai-fielders.md#scene): the program assets, AiActor.prefab (a
    // body with no renderer: the scene places its avatar as a prefab variant) and the placement
    // in the open scene: MatchManager/AiDirector, and the AiActors root with the stations, the
    // bag points, the twenty bodies and the adapter. Run the placement again to rewire a placed
    // set; stations and bodies that exist keep their place.
    internal static class AiFieldersBuilder
    {
        private const string PrefabFolder = "Packages/org.vvbc.core/Runtime/Prefabs/";
        internal const string ActorPath = PrefabFolder + "AiActor.prefab";
        private const string Label = "Place AI Fielders";
        // Selected in the Project window when placing: the body prefab to use (a variant of
        // AiActor.prefab with the scene's avatar); else AiActor.prefab itself.
        private static readonly string[] Programs = { "AiActorBehaviour", "AiDirectorBehaviour", "AiAdapterBehaviour" };
        internal static readonly string[] RoleNames = { "P", "C", "1B", "2B", "3B", "SS", "LF", "CF", "RF", "DH" };
        private static readonly string[] BaseNames = { "Home", "1B", "2B", "3B" };
        private static readonly string[] TeamNames = { "Away", "Home" };

        // ---- Program assets ----

        private static string ProgramFolder()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:TsukimiProgramAsset BallBehaviour"))
            {
                string found = AssetDatabase.GUIDToAssetPath(guid);
                if (found.EndsWith("/BallBehaviour.asset")) return found.Substring(0, found.LastIndexOf('/') + 1);
            }
            throw new InvalidOperationException("No BallBehaviour Program Asset found");
        }

        internal static TsukimiProgramAsset EnsureProgram(string className)
        {
            MonoScript script = null;
            foreach (string guid in AssetDatabase.FindAssets(className + " t:MonoScript", new[] { "Packages/org.vvbc.core/Runtime" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.EndsWith("/" + className + ".cs")) script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
            }
            if (script == null) throw new InvalidOperationException("No script " + className);
            foreach (string guid in AssetDatabase.FindAssets("t:TsukimiProgramAsset " + className))
            {
                var existing = AssetDatabase.LoadAssetAtPath<TsukimiProgramAsset>(AssetDatabase.GUIDToAssetPath(guid));
                if (existing != null && existing.sourceCsScript == script) return existing;
            }
            var asset = ScriptableObject.CreateInstance<TsukimiProgramAsset>();
            asset.sourceCsScript = script;
            AssetDatabase.CreateAsset(asset, ProgramFolder() + className + ".asset");
            asset.CompileFromSource();
            AssetDatabase.SaveAssets();
            return asset;
        }

        [MenuItem("Tools/VVBC/AI/Create Program Assets")]
        internal static void CreatePrograms()
        {
            foreach (string name in Programs) EnsureProgram(name);
        }

        private static UdonBehaviour AddUdon(GameObject go, string className, VRC.SDKBase.Networking.SyncType sync)
        {
            var program = EnsureProgram(className);
            var udon = go.AddComponent<UdonBehaviour>();
            udon.programSource = program;
            udon.SyncMethod = sync;
            var so = new SerializedObject(udon);
            so.FindProperty("serializedProgramAsset").objectReferenceValue = program.SerializedProgramAsset;
            so.ApplyModifiedPropertiesWithoutUndo();
            return udon;
        }

        private static UdonBehaviour Program(GameObject root, string program)
        {
            foreach (var u in root.GetComponentsInChildren<UdonBehaviour>(true))
                if (u.programSource != null && u.programSource.name == program) return u;
            return null;
        }

        private static UdonBehaviour FindProgram(Scene scene, string program)
        {
            foreach (var u in Object.FindObjectsOfType<UdonBehaviour>(true))
                if (u.gameObject.scene == scene && u.programSource != null && u.programSource.name == program) return u;
            return null;
        }

        private static void Set(UdonBehaviour udon, string symbol, object value)
        {
            Undo.RecordObject(udon, Label);
            UmpireConsoleBuilder.Set(udon, symbol, value);
            EditorUtility.SetDirty(udon);
            if (PrefabUtility.IsPartOfPrefabInstance(udon)) PrefabUtility.RecordPrefabInstancePropertyModifications(udon);
        }

        // ---- Prefab ----

        // AiActor.prefab: the body's behaviour and the socket a held ball is shown at. No renderer,
        // no collider, no Animator: those come with the avatar a prefab variant adds.
        [MenuItem("Tools/VVBC/AI/Build Prefab")]
        internal static void BuildPrefab()
        {
            CreatePrograms();
            var root = new GameObject("AiActor");
            try
            {
                var socket = new GameObject("BallSocket");
                socket.transform.SetParent(root.transform, false);
                socket.transform.localPosition = new Vector3(0.25f, 1.2f, 0.3f);
                var existing = AssetDatabase.LoadAssetAtPath<GameObject>(ActorPath);
                if (existing != null)
                {
                    // Keep the asset (and the variants made from it): only add what is missing.
                    var contents = PrefabUtility.LoadPrefabContents(ActorPath);
                    try
                    {
                        if (Program(contents, "AiActorBehaviour") == null)
                            AddUdon(contents, "AiActorBehaviour", VRC.SDKBase.Networking.SyncType.None);
                        if (contents.transform.Find("BallSocket") == null)
                        {
                            var added = new GameObject("BallSocket");
                            added.transform.SetParent(contents.transform, false);
                            added.transform.localPosition = socket.transform.localPosition;
                        }
                        PrefabUtility.SaveAsPrefabAsset(contents, ActorPath);
                    }
                    finally { PrefabUtility.UnloadPrefabContents(contents); }
                }
                else
                {
                    AddUdon(root, "AiActorBehaviour", VRC.SDKBase.Networking.SyncType.None);
                    PrefabUtility.SaveAsPrefabAsset(root, ActorPath);
                }
            }
            finally { Object.DestroyImmediate(root); }
            AssetDatabase.SaveAssets();
            Debug.Log("[VVBC] AiActor.prefab written");
        }

        // ---- Scene ----

        private static Transform Child(Transform parent, string name, out bool created)
        {
            Transform found = parent.Find(name);
            created = found == null;
            if (found != null) return found;
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, Label);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        // The overhead icon of a body (docs/development/ai-fielders.md#overhead-icons): a text
        // above the head that always faces the viewer, hidden until the body shows one. An icon
        // that exists keeps its place and look.
        private const string IconName = "Icon";
        private const float IconHeight = 2.4f;

        private static TextMeshPro Icon(Transform body)
        {
            Transform icon = Child(body, IconName, out bool created);
            var text = icon.GetComponent<TextMeshPro>();
            if (text == null) text = Undo.AddComponent<TextMeshPro>(icon.gameObject);
            icon = text.transform;      // adding the text replaced the Transform by a RectTransform
            if (created || icon.localPosition == Vector3.zero)
            {
                icon.localPosition = new Vector3(0f, IconHeight, 0f);
                text.font = VVBCFonts.Default;
                text.text = "";
                text.fontSize = 5f;
                text.fontStyle = FontStyles.Bold;
                text.color = Color.white;
                text.alignment = TextAlignmentOptions.Center;
                text.enableWordWrapping = false;
                text.rectTransform.sizeDelta = new Vector2(2f, 0.8f);
                var renderer = icon.GetComponent<MeshRenderer>();
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
            // VRCBillboard turns the icon to each viewer without a script of ours.
            Type billboard = null;
            foreach (Type type in TypeCache.GetTypesDerivedFrom<MonoBehaviour>())
                if (type.FullName == "VRC.SDK3.Components.VRCBillboard") billboard = type;
            if (billboard != null && icon.GetComponent(billboard) == null) Undo.AddComponent(icon.gameObject, billboard);
            else if (billboard == null) Debug.LogWarning("[VVBC] VRCBillboard was not found: the AI icons do not turn to the viewer");
            UploadReadiness.ApplySuperSampledUi(icon.gameObject);
            icon.gameObject.SetActive(false);
            return text;
        }

        private static Vector3 OnGround(Vector3 point, int layers, float fallback)
        {
            return Physics.Raycast(point + Vector3.up * 5f, Vector3.down, out RaycastHit hit, 20f, layers, QueryTriggerInteraction.Ignore)
                ? hit.point : new Vector3(point.x, fallback, point.z);
        }

        // The body prefab for the open scene: a selected variant of AiActor.prefab, else the prefab.
        private static GameObject BodyPrefab()
        {
            var core = AssetDatabase.LoadAssetAtPath<GameObject>(ActorPath);
            if (core == null) throw new InvalidOperationException("Build the prefab first");
            foreach (Object selected in Selection.objects)
            {
                var go = selected as GameObject;
                if (go == null || !EditorUtility.IsPersistent(go) || Program(go, "AiActorBehaviour") == null) continue;
                return go;
            }
            return core;
        }

        [MenuItem("Tools/VVBC/AI/Place In Open Scene")]
        internal static GameObject PlaceInScene()
        {
            return PlaceInScene(BodyPrefab());
        }

        internal static GameObject PlaceInScene(GameObject bodyPrefab)
        {
            CreatePrograms();
            Scene scene = SceneManager.GetActiveScene();
            UdonBehaviour match = FindProgram(scene, "MatchControllerBehaviour");
            if (match == null) throw new InvalidOperationException("No MatchManager (MatchControllerBehaviour) in the open scene");
            UdonBehaviour geometry = FindProgram(scene, "FairFoulFieldGeometryBehaviour");
            Transform home = UdonFields.Read<Transform>(geometry, "homePlate");
            Transform firstBase = UdonFields.Read<Transform>(geometry, "firstBase");
            Transform thirdBase = UdonFields.Read<Transform>(geometry, "thirdBase");
            if (home == null || firstBase == null || thirdBase == null)
                throw new InvalidOperationException("No FairFoulFieldGeometry with the home plate, first and third base in the open scene");
            UdonBehaviour engine = FindProgram(scene, "UmpireEngineBehaviour");
            UdonBehaviour roster = FindProgram(scene, "RosterBehaviour");
            UdonBehaviour ballQuery = FindProgram(scene, "MatchBallQueryAdapterBehaviour");
            UdonBehaviour ball = ballQuery != null ? UdonFields.ReadReference(ballQuery, "ball") : null;
            if (ball == null) ball = FindProgram(scene, "BallBehaviour");
            if (ball == null) Debug.LogWarning("[VVBC] no Ball found: the AI fielders see no ball");
            if (engine == null) Debug.LogWarning("[VVBC] no UmpireEngine found: AI force plays are not judged");

            // The field frame: toward centre field and toward the first base side.
            Vector3 origin = home.position;
            Vector3 toFirst = firstBase.position - origin;
            Vector3 toThird = thirdBase.position - origin;
            toFirst.y = 0f;
            toThird.y = 0f;
            Vector3 forward = (toFirst.normalized + toThird.normalized).normalized;
            Vector3 right = (toFirst.normalized - toThird.normalized).normalized;
            Physics.SyncTransforms();
            int groundLayers = 1;
            if (Physics.Raycast(origin + forward * 10f + Vector3.up * 5f, Vector3.down, out RaycastHit ground, 20f, ~0, QueryTriggerInteraction.Ignore))
                groundLayers = 1 << ground.collider.gameObject.layer;

            // MatchManager/AiDirector.
            GameObject matchRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(match.gameObject);
            if (matchRoot == null) matchRoot = match.gameObject;
            Transform directorObject = Child(matchRoot.transform, "AiDirector", out _);
            UdonBehaviour director = Program(directorObject.gameObject, "AiDirectorBehaviour");
            if (director == null) director = AddUdon(directorObject.gameObject, "AiDirectorBehaviour", VRC.SDKBase.Networking.SyncType.Manual);

            // The AiActors root.
            GameObject root = null;
            foreach (GameObject candidate in scene.GetRootGameObjects()) if (candidate.name == "AiActors") root = candidate;
            if (root == null)
            {
                root = new GameObject("AiActors");
                Undo.RegisterCreatedObjectUndo(root, Label);
            }
            Transform adapterObject = Child(root.transform, "AiAdapter", out _);
            UdonBehaviour adapter = Program(adapterObject.gameObject, "AiAdapterBehaviour");
            if (adapter == null) adapter = AddUdon(adapterObject.gameObject, "AiAdapterBehaviour", VRC.SDKBase.Networking.SyncType.None);

            // Bag points: the base zones' boxes when the scene has them, else the field geometry.
            var bagPoints = new Vector3[4];
            bagPoints[0] = origin;
            bagPoints[1] = firstBase.position;
            bagPoints[3] = thirdBase.position;
            bagPoints[2] = firstBase.position + thirdBase.position - origin;
            foreach (var u in Object.FindObjectsOfType<UdonBehaviour>(true))
            {
                if (u.gameObject.scene != scene || u.programSource == null || u.programSource.name != "BaseZoneBehaviour") continue;
                int index = UdonFields.Read(u, "baseIndex", -1);
                var box = u.GetComponent<BoxCollider>();
                if (index < 0 || index > 3 || box == null) continue;
                bagPoints[index] = box.transform.TransformPoint(box.center);
            }
            Transform basesRoot = Child(root.transform, "Bases", out _);
            var bases = new Transform[4];
            for (int i = 0; i < 4; i++)
            {
                bases[i] = Child(basesRoot, BaseNames[i], out _);
                Undo.RecordObject(bases[i], Label);
                bases[i].position = OnGround(bagPoints[i], groundLayers, origin.y);
            }

            // Stations: the fielding balance positions; an existing station keeps its place.
            Transform stationsRoot = Child(root.transform, "Stations", out _);
            var stations = new Transform[RoleNames.Length];
            for (int role = 0; role < RoleNames.Length; role++)
            {
                stations[role] = Child(stationsRoot, RoleNames[role], out bool created);
                if (!created) continue;
                Vector3 point = origin - forward * 6f;                                  // DH: never fields
                if (role == 0) point = origin + forward * 18.44f;                       // the pitcher's plate
                else if (role == 1) point = origin - forward * 2.44f;                   // the catcher's box (the director stands it by catcherStationDepth)
                else
                    foreach (var spot in FieldingCoverage.Positions)
                    {
                        if (spot.name != RoleNames[role]) continue;
                        float angle = spot.angle * Mathf.Deg2Rad;
                        point = origin + (forward * Mathf.Cos(angle) + right * Mathf.Sin(angle)) * (spot.depthFeet * FieldingCoverage.FeetToMetres);
                    }
                stations[role].position = OnGround(point, groundLayers, origin.y);
                stations[role].rotation = Quaternion.LookRotation(-forward, Vector3.up);
            }

            // Bodies: Away then Home, by role.
            var bodies = new UdonBehaviour[TeamNames.Length * RoleNames.Length];
            for (int team = 0; team < TeamNames.Length; team++)
            {
                Transform teamRoot = Child(root.transform, TeamNames[team], out _);
                for (int role = 0; role < RoleNames.Length; role++)
                {
                    Transform body = teamRoot.Find(RoleNames[role]);
                    if (body == null)
                    {
                        var instance = (GameObject)PrefabUtility.InstantiatePrefab(bodyPrefab, teamRoot);
                        Undo.RegisterCreatedObjectUndo(instance, Label);
                        instance.name = RoleNames[role];
                        body = instance.transform;
                        body.SetPositionAndRotation(stations[role].position, stations[role].rotation);
                    }
                    UdonBehaviour actor = Program(body.gameObject, "AiActorBehaviour");
                    if (actor == null) throw new InvalidOperationException(body.name + " has no AiActorBehaviour");
                    Set(actor, "groundLayers", (LayerMask)groundLayers);
                    Set(actor, "iconText", Icon(body));
                    bodies[team * RoleNames.Length + role] = actor;
                }
            }

            Set(director, "hostRoot", matchRoot);
            Set(director, "source", adapter);
            Set(director, "bodies", bodies);
            Set(director, "stations", stations);
            Set(director, "bases", bases);
            // Fences and walls stand on the Default layer in VVBC scenes (the ground has its own); a mask set by hand is kept.
            if (UdonFields.Read<LayerMask>(director, "fenceLayers").value == 0) Set(director, "fenceLayers", (LayerMask)1);
            Set(adapter, "match", match);
            if (roster != null) Set(adapter, "roster", roster);
            if (ball != null) Set(adapter, "ball", ball);
            Set(adapter, "director", director);
            if (engine != null) Set(adapter, "engine", engine);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[VVBC] AI fielders placed: " + bodies.Length + " bodies, ground layers " + groundLayers);
            return root;
        }
    }
}
