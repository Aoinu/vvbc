using System;
using TsukimiCode.UdonTools.Editor;
using UnityEditor;
using UnityEngine;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // Program Assets and the MatchManager additions of the match UI (the umpire console in the
    // VVBC Main Menu, docs/development/umpire-console.md), plus the helpers other builders use to
    // create Program Assets and write Udon variables.
    internal static class UmpireConsoleBuilder
    {
        private const string MatchManagerPath = "Packages/org.vvbc.core/Runtime/Prefabs/MatchManager.prefab";
        private const string MatchFolder = "Packages/org.vvbc.core/Runtime/Match/";
        private const string RuntimeFolder = "Packages/org.vvbc.core/Runtime/";

        // ---- Program assets ----

        // The package's Program Asset folder: where the controller's Program Asset is.
        private static string ProgramFolder()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:TsukimiProgramAsset MatchControllerBehaviour"))
            {
                string found = AssetDatabase.GUIDToAssetPath(guid);
                if (found.EndsWith("/MatchControllerBehaviour.asset")) return found.Substring(0, found.LastIndexOf('/') + 1);
            }
            throw new InvalidOperationException("No MatchControllerBehaviour Program Asset found");
        }

        internal static TsukimiProgramAsset EnsureProgram(string className)
        {
            return EnsureProgram(className, MatchFolder);
        }

        // The Program Asset of the T# class in `sourceFolder`, created and compiled when missing.
        internal static TsukimiProgramAsset EnsureProgram(string className, string sourceFolder)
        {
            var script = AssetDatabase.LoadAssetAtPath<MonoScript>(sourceFolder + className + ".cs");
            if (script == null) throw new InvalidOperationException("No script " + className);
            foreach (string guid in AssetDatabase.FindAssets("t:TsukimiProgramAsset " + className))
            {
                var existing = AssetDatabase.LoadAssetAtPath<TsukimiProgramAsset>(AssetDatabase.GUIDToAssetPath(guid));
                if (existing != null && existing.sourceCsScript == script) return existing;
            }
            string path = ProgramFolder() + className + ".asset";
            TsukimiProgramAsset asset;
            asset = ScriptableObject.CreateInstance<TsukimiProgramAsset>();
            asset.sourceCsScript = script;
            AssetDatabase.CreateAsset(asset, path);
            asset.CompileFromSource();
            AssetDatabase.SaveAssets();
            return asset;
        }

        [MenuItem("VVBC/Match/Create Umpire Console Program Assets")]
        internal static void CreatePrograms()
        {
            foreach (var name in new[] { "UmpireConsoleBehaviour", "UmpireConsoleButtonBehaviour", "PlayEventLogSyncBehaviour",
                "MatchPresentationBehaviour", "MatchTeamMetadataBehaviour", "PracticeGameStateBehaviour" })
                EnsureProgram(name);
        }

        private static UdonBehaviour AddUdon(GameObject go, string className)
        {
            var program = EnsureProgram(className);
            var udon = go.AddComponent<UdonBehaviour>();
            udon.programSource = program;
            var so = new SerializedObject(udon);
            so.FindProperty("serializedProgramAsset").objectReferenceValue = program.SerializedProgramAsset;
            so.ApplyModifiedPropertiesWithoutUndo();
            return udon;
        }

        // Writes a public variable with the type the compiled program declares for it.
        internal static void Set(UdonBehaviour udon, string symbol, object value)
        {
            var asset = (TsukimiProgramAsset)udon.programSource;
            var program = asset.SerializedProgramAsset.RetrieveProgram();
            if (program == null || !program.SymbolTable.HasAddressForSymbol(symbol))
                throw new InvalidOperationException(asset.name + " has no variable " + symbol);
            Type type = program.SymbolTable.GetSymbolType(symbol);
            object stored = Convert(value, type);
            var table = udon.publicVariables;
            if (!table.TrySetVariableValue(symbol, stored))
            {
                var variable = (VRC.Udon.Common.Interfaces.IUdonVariable)Activator.CreateInstance(
                    typeof(VRC.Udon.Common.UdonVariable<>).MakeGenericType(type), symbol, stored);
                if (!table.TryAddVariable(variable)) throw new InvalidOperationException("Cannot set " + symbol);
            }
        }

        private static object Convert(object value, Type type)
        {
            if (value == null) return null;
            if (type.IsArray && value is Array source)
            {
                Type element = type.GetElementType();
                Array target = Array.CreateInstance(element, source.Length);
                for (int i = 0; i < source.Length; i++) target.SetValue(Convert(source.GetValue(i), element), i);
                return target;
            }
            if (value is Component c && !type.IsInstanceOfType(c))
            {
                if (type == typeof(UdonBehaviour) || type == typeof(Component) || type == typeof(Object))
                    return c.GetComponent<UdonBehaviour>();
                return c.GetComponent(type);
            }
            return value;
        }

        // ---- MatchManager additions ----

        [MenuItem("VVBC/Match/Add Umpire Console Components To MatchManager")]
        internal static void AddToMatchManager()
        {
            CreatePrograms();
            var root = PrefabUtility.LoadPrefabContents(MatchManagerPath);
            try
            {
                UdonBehaviour Find(string program)
                {
                    foreach (var u in root.GetComponentsInChildren<UdonBehaviour>(true))
                        if (u.programSource != null && u.programSource.name == program) return u;
                    return null;
                }
                var controller = Find("MatchControllerBehaviour");
                var authority = Find("ProductionMatchOperatorAuthorityBehaviour");
                var receiver = Find("MatchEventReceiverBehaviour");
                var ballQuery = Find("MatchBallQueryAdapterBehaviour");
                if (controller == null || authority == null || receiver == null)
                    throw new InvalidOperationException("MatchManager.prefab lacks the controller, authority or receiver");
                var names = Find("MatchTeamMetadataBehaviour") ?? AddUdon(root, "MatchTeamMetadataBehaviour");
                names.SyncMethod = VRC.SDKBase.Networking.SyncType.Manual;
                Set(names, "operatorAuthority", authority);
                // The receiver, the event log and the practice state sync on their own children
                // (MatchManagerSyncGroups); an older prefab with them on the root is migrated there.
                foreach (var u in root.GetComponents<UdonBehaviour>())
                    if (u.programSource != null && (u.programSource.name == "MatchEventReceiverBehaviour" || u.programSource.name == "PlayEventLogSyncBehaviour"
                        || u.programSource.name == "PracticeGameStateBehaviour"))
                        throw new InvalidOperationException("run VVBC/Match/Split MatchManager Sync Groups (Prefab And Scenes) first");
                var log = Find("PlayEventLogSyncBehaviour") ?? AddUdon(MatchManagerSyncGroups.Child(root, "EventLog"), "PlayEventLogSyncBehaviour");
                log.SyncMethod = VRC.SDKBase.Networking.SyncType.Manual;
                Set(log, "match", controller);
                Set(log, "receiver", receiver);
                if (ballQuery != null) Set(log, "ballQuery", ballQuery);
                var practice = Find("PracticeGameStateBehaviour") ?? AddUdon(MatchManagerSyncGroups.Child(root, "PracticeState"), "PracticeGameStateBehaviour");
                practice.SyncMethod = VRC.SDKBase.Networking.SyncType.Manual;
                Set(practice, "match", controller);
                if (ballQuery != null) Set(practice, "ballQuery", ballQuery);
                Set(controller, "practice", practice);
                var presentation = Find("MatchPresentationBehaviour");
                if (presentation == null)
                {
                    var child = new GameObject("Presentation");
                    child.transform.SetParent(root.transform, false);
                    var source = child.AddComponent<AudioSource>();
                    source.playOnAwake = false;
                    source.spatialBlend = 0f;
                    UploadReadiness.AddSpatialAudio(source);
                    presentation = AddUdon(child, "MatchPresentationBehaviour");
                    Set(presentation, "audioSource", source);
                }
                Set(presentation, "operatorAuthority", authority);
                foreach (var u in root.GetComponentsInChildren<UdonBehaviour>(true))
                    if (u.programSource != null && u.programSource.name == "UmpireCallBehaviour") Set(u, "presentation", presentation);
                // The field mode for the Ball-side sets (HomePlateSet, AutomaticKnock): Ball/ cannot see Match/.
                var fieldMode = Find("FieldModeAdapterBehaviour");
                if (fieldMode == null)
                {
                    var child = new GameObject("FieldModeAdapter");
                    child.transform.SetParent(root.transform, false);
                    var program = EnsureProgram("FieldModeAdapterBehaviour", RuntimeFolder);
                    fieldMode = child.AddComponent<UdonBehaviour>();
                    fieldMode.programSource = program;
                    var so = new SerializedObject(fieldMode);
                    so.FindProperty("serializedProgramAsset").objectReferenceValue = program.SerializedProgramAsset;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                Set(fieldMode, "match", controller);
                // The umpire authority's token: the umpire is its Owner (docs/development/umpire-authority.md).
                // Its own child, so a claim moves nothing of the MatchManager.
                var token = Find("UmpireAuthorityTokenBehaviour");
                if (token == null)
                {
                    var child = new GameObject("UmpireAuthority");
                    child.transform.SetParent(root.transform, false);
                    var program = EnsureProgram("UmpireAuthorityTokenBehaviour", MatchFolder + "Roster/");
                    token = child.AddComponent<UdonBehaviour>();
                    token.programSource = program;
                    var so = new SerializedObject(token);
                    so.FindProperty("serializedProgramAsset").objectReferenceValue = program.SerializedProgramAsset;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                token.SyncMethod = VRC.SDKBase.Networking.SyncType.Manual;
                Set(token, "authority", authority);
                Set(authority, "token", token);
                foreach (var source in root.GetComponentsInChildren<AudioSource>(true))
                {
                    if (source.gameObject.name == "UmpireCall") source.spatialBlend = 0f;
                    UploadReadiness.AddSpatialAudio(source);
                }
                PrefabUtility.SaveAsPrefabAsset(root, MatchManagerPath);
                Debug.Log("[VVBC] MatchManager.prefab: team names, event log, presentation and umpire authority token added");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        // The main field's practice umpire in the open scene: the selected HomePlate (or any object
        // under it) becomes the practice field — its pitch reporter reports practice pitches and its
        // batter's box gives the practice batter — and the MatchManager's controller instance gets
        // the practice state (scene instances keep their own variable tables). Every other HomePlate's
        // reporter stays official-only.
        [MenuItem("VVBC/Match/Make Selected HomePlate The Practice Field")]
        internal static void MakePracticeField()
        {
            var selected = Selection.activeGameObject;
            if (selected == null) return;
            Transform plate = selected.transform;
            UdonBehaviour reporter = null;
            for (Transform t = plate; t != null && reporter == null; t = t.parent)
                foreach (var u in t.GetComponentsInChildren<UdonBehaviour>(true))
                    if (u.programSource != null && u.programSource.name == "UmpirePitchReporterBehaviour") { reporter = u; break; }
            if (reporter == null) { Debug.LogWarning("[VVBC] select a HomePlate with an UmpirePitchReporter"); return; }
            var scene = selected.scene;
            UdonBehaviour FindInScene(string program)
            {
                foreach (var u in Object.FindObjectsOfType<UdonBehaviour>(true))
                    if (u.gameObject.scene == scene && u.programSource != null && u.programSource.name == program) return u;
                return null;
            }
            foreach (var u in Object.FindObjectsOfType<UdonBehaviour>(true))
                if (u.gameObject.scene == scene && u.programSource != null && u.programSource.name == "UmpirePitchReporterBehaviour")
                    UdonFields.Write(u, "practiceField", typeof(bool), u == reporter, "Practice field");
            var zone = UdonFields.ReadReference(reporter, "strikeZone");
            var adapter = FindInScene("MatchBallQueryAdapterBehaviour");
            if (adapter != null && zone != null) UdonFields.Write(adapter, "strikeZone", typeof(UdonBehaviour), zone, "Practice field");
            var controller = FindInScene("MatchControllerBehaviour");
            var practice = FindInScene("PracticeGameStateBehaviour");
            if (controller != null && practice != null) UdonFields.Write(controller, "practice", typeof(UdonBehaviour), practice, "Practice field");
            Debug.Log("[VVBC] practice field: " + reporter.transform.parent.name + (zone == null ? " (no strike zone found)" : "") + (practice == null ? " (no PracticeGameState in the scene)" : ""));
        }
    }
}
