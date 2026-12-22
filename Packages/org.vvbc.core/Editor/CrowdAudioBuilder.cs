using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon;

namespace VVBC.Editor
{
    // The crowd (docs/development/crowd-audio.md): CrowdBehaviour and its eight voices on the
    // MatchManager prefab, the ball adapter, the wiring of the umpire calls and the presentation, and
    // the AudioSource priorities of the voice budget (D9) on the package prefabs and the open scene.
    internal static class CrowdAudioBuilder
    {
        private const string MatchManagerPath = "Packages/org.vvbc.core/Runtime/Prefabs/MatchManager.prefab";
        private const string MatchFolder = "Packages/org.vvbc.core/Runtime/Match/";
        private const string RuntimeFolder = "Packages/org.vvbc.core/Runtime/";
        private const string PrefabFolder = "Packages/org.vvbc.core/Runtime/Prefabs/";
        private const string CrowdName = "Crowd";
        private const string AdapterName = "CrowdBallAdapter";
        private const string MainBallPath = "HomePlateSet/SharedRig/Ball";
        private const string MainHomePlatePath = "HomePlateSet/SharedRig/HomePlate";
        private const string MoundCenterPath = "ManualPitchMound/MoundCenter";

        // crowd-audio.md#priorities.
        internal const int PriorityUmpire = 64;
        internal const int PriorityContact = 80;
        internal const int PriorityMotion = 96;
        internal const int PriorityReaction = 110;
        internal const int PriorityMusic = 128;
        internal const int PriorityAmbient = 200;

        // Name, local position (MatchManager at home plate, the field toward -Z, 1B at -X), priority, loop.
        // Loops are the ambient: one emitter high over the middle of the ballpark, spread wider.
        private struct Voice
        {
            public string name;
            public Vector3 position;
            public int priority;
            public bool loop;
            public Voice(string name, Vector3 position, int priority, bool loop)
            {
                this.name = name;
                this.position = position;
                this.priority = priority;
                this.loop = loop;
            }
        }

        private static readonly Vector3 AmbientPosition = new Vector3(0f, 35f, -45f);
        // The old 1B / 3B stand emitters, removed by Build (crowd-audio.md#emitters-and-layers).
        private static readonly string[] RemovedVoices = { "AmbientBase1B", "AmbientBase3B", "AmbientExcited1B", "AmbientExcited3B" };

        private static readonly Voice[] Voices =
        {
            new Voice("AmbientBase", AmbientPosition, PriorityAmbient, true),
            new Voice("AmbientExcited", AmbientPosition, PriorityAmbient, true),
            new Voice("ReactionA", new Vector3(0f, 15f, 25f), PriorityReaction, false),
            new Voice("ReactionB", new Vector3(0f, 15f, 25f), PriorityReaction, false),
            new Voice("OrganA", new Vector3(0f, 22f, -120f), PriorityMusic, false),
            new Voice("OrganB", new Vector3(0f, 22f, -120f), PriorityMusic, false),
        };

        [MenuItem("VVBC/Match/Build Crowd Audio (Prefab And Open Scene)")]
        internal static void Build()
        {
            UmpireConsoleBuilder.EnsureProgram("CrowdBehaviour", MatchFolder);
            UmpireConsoleBuilder.EnsureProgram("CrowdSoundSettingsBehaviour", MatchFolder);
            UmpireConsoleBuilder.EnsureProgram("CrowdBallAdapterBehaviour", RuntimeFolder);
            BuildMatchManager();
            ApplyPrefabPriorities();
            WireScene(SceneManager.GetActiveScene());
        }

        // ---- MatchManager prefab ----

        private static void BuildMatchManager()
        {
            var root = PrefabUtility.LoadPrefabContents(MatchManagerPath);
            try
            {
                var controller = Find(root, "MatchControllerBehaviour");
                var presentation = Find(root, "MatchPresentationBehaviour");
                var umpireCall = Find(root, "UmpireCallBehaviour");
                if (controller == null || presentation == null || umpireCall == null)
                    throw new InvalidOperationException("MatchManager.prefab lacks the controller, the presentation or the umpire calls");
                var crowdObject = Child(root.transform, CrowdName);
                foreach (var removed in RemovedVoices)
                {
                    var old = crowdObject.transform.Find(removed);
                    if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
                }
                var crowd = Find(crowdObject, "CrowdBehaviour") ?? AddUdon(crowdObject, "CrowdBehaviour", MatchFolder);
                var sources = new AudioSource[Voices.Length];
                for (int i = 0; i < Voices.Length; i++) sources[i] = EnsureVoice(crowdObject.transform, Voices[i]);
                Set(crowd, "match", controller);
                Set(crowd, "ambientBaseSources", new[] { sources[0] });
                Set(crowd, "ambientExcitedSources", new[] { sources[1] });
                Set(crowd, "reactionSources", new[] { sources[2], sources[3] });
                Set(crowd, "organSources", new[] { sources[4], sources[5] });
                var adapterObject = Child(root.transform, AdapterName);
                var adapter = Find(adapterObject, "CrowdBallAdapterBehaviour") ?? AddUdon(adapterObject, "CrowdBallAdapterBehaviour", RuntimeFolder);
                Set(adapter, "crowd", crowd);
                Set(presentation, "crowd", crowd);
                Set(umpireCall, "crowd", crowd);
                ApplyPriorities(root);
                PrefabUtility.SaveAsPrefabAsset(root, MatchManagerPath);
                Debug.Log("[VVBC] MatchManager.prefab: crowd, its " + Voices.Length + " voices and the ball adapter");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        private static GameObject Child(Transform parent, string name)
        {
            var found = parent.Find(name);
            if (found != null) return found.gameObject;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go;
        }

        // A crowd voice: 3D with a wide volumetric radius (low localisation, crowd-audio.md#playback),
        // the AudioSource's own linear curve, played from code only. The ambient loops are flatter
        // still: mostly 2D, no attenuation inside the ballpark.
        private static AudioSource EnsureVoice(Transform parent, Voice voice)
        {
            bool created = parent.Find(voice.name) == null;
            var go = Child(parent, voice.name);
            if (created) go.transform.localPosition = voice.position;
            // Not ??: a missing component is Unity's fake null in the Editor.
            var source = go.GetComponent<AudioSource>();
            if (source == null) source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = voice.loop;
            source.priority = voice.priority;
            source.spatialBlend = voice.loop ? 0.25f : 0.5f;
            source.dopplerLevel = 0f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = voice.loop ? 150f : 60f;
            source.maxDistance = 400f;
            source.volume = 0f;
            UploadReadiness.AddSpatialAudio(source);
            var spatial = go.GetComponent<VRCSpatialAudioSource>();
            spatial.Gain = 0f;
            spatial.Near = 0f;
            spatial.Far = 400f;
            spatial.VolumetricRadius = voice.loop ? 100f : 40f;
            spatial.UseAudioSourceVolumeCurve = true;
            spatial.EnableSpatialization = true;
            return source;
        }

        // ---- Priorities (D9) ----

        // The priority of a VVBC AudioSource by its object name (0 = not one of the budget's).
        internal static int PriorityFor(string objectName)
        {
            switch (objectName)
            {
                case "UmpireCall":
                case "UmpirePitchReporter":
                    return PriorityUmpire;
                case "Contact Audio":
                case "CatchAudio1":
                case "CatchAudio2":
                case "Bounce":
                case "Sound": // TagContactFeedback
                    return PriorityContact;
                case "Drop Audio":
                case "Wind":
                case "TouchBox": // base footsteps
                case "Swing Audio":
                    return PriorityMotion;
            }
            foreach (var voice in Voices) if (voice.name == objectName) return voice.priority;
            return 0;
        }

        private static int ApplyPriorities(GameObject root)
        {
            int changed = 0;
            foreach (var source in root.GetComponentsInChildren<AudioSource>(true))
            {
                int priority = PriorityFor(source.gameObject.name);
                if (priority == 0 || source.priority == priority) continue;
                Undo.RecordObject(source, "VVBC crowd priorities");
                source.priority = priority;
                if (PrefabUtility.IsPartOfPrefabInstance(source)) PrefabUtility.RecordPrefabInstancePropertyModifications(source);
                EditorUtility.SetDirty(source);
                changed++;
            }
            return changed;
        }

        private static void ApplyPrefabPriorities()
        {
            foreach (string name in new[] { "Ball", "Bat", "Glove", "HomePlateVisual", "TagContactFeedback" })
            {
                string path = PrefabFolder + name + ".prefab";
                if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) { Debug.LogWarning("[VVBC] crowd priorities: no " + path); continue; }
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    int changed = ApplyPriorities(root);
                    if (changed > 0) PrefabUtility.SaveAsPrefabAsset(root, path);
                    Debug.Log("[VVBC] " + name + ".prefab: " + changed + " AudioSource priorities set");
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
        }

        // ---- Scene ----

        // The scene's MatchManager: the adapter's ball and pitching plate, the scene instances'
        // variables (an instance may override the whole table), the voice probe list and the
        // scene's own sources' priorities.
        private static void WireScene(Scene scene)
        {
            GameObject matchManager = null;
            foreach (var top in scene.GetRootGameObjects()) if (top.name == "MatchManager") matchManager = top;
            if (matchManager == null) { Debug.LogWarning("[VVBC] crowd: no MatchManager in " + scene.name); return; }
            var crowd = Find(matchManager.transform.Find(CrowdName)?.gameObject, "CrowdBehaviour");
            var adapter = Find(matchManager.transform.Find(AdapterName)?.gameObject, "CrowdBallAdapterBehaviour");
            if (crowd == null || adapter == null) { Debug.LogWarning("[VVBC] crowd: the MatchManager instance has no crowd (prefab not applied?)"); return; }
            var presentation = Find(matchManager, "MatchPresentationBehaviour");
            var umpireCall = Find(matchManager, "UmpireCallBehaviour");
            var controller = Find(matchManager, "MatchControllerBehaviour");
            var ballObject = GameObject.Find(MainBallPath);
            var ball = ballObject != null ? ballObject.GetComponent<UdonBehaviour>() : null;
            var mound = GameObject.Find(MoundCenterPath);
            if (ball == null) Debug.LogWarning("[VVBC] crowd: no main ball at " + MainBallPath);
            if (mound == null) Debug.LogWarning("[VVBC] crowd: no pitching plate at " + MoundCenterPath);
            SceneSet(adapter, "ball", ball);
            SceneSet(adapter, "crowd", crowd);
            SceneSet(adapter, "pitchingPlate", mound != null ? mound.transform : null);
            SceneSet(presentation, "crowd", crowd);
            SceneSet(umpireCall, "crowd", crowd);
            SceneSet(crowd, "match", controller);
            var crowdObject = crowd.gameObject.transform;
            var voices = new AudioSource[Voices.Length];
            for (int i = 0; i < Voices.Length; i++) voices[i] = crowdObject.Find(Voices[i].name).GetComponent<AudioSource>();
            SceneSet(crowd, "ambientBaseSources", new[] { voices[0] });
            SceneSet(crowd, "ambientExcitedSources", new[] { voices[1] });
            SceneSet(crowd, "reactionSources", new[] { voices[2], voices[3] });
            SceneSet(crowd, "organSources", new[] { voices[4], voices[5] });
            // Probe: the crowd, the umpire calls, the main ball and the main home plate.
            var probe = new List<AudioSource>(voices);
            var call = matchManager.transform.Find("UmpireCall");
            if (call != null && call.GetComponent<AudioSource>() != null) probe.Add(call.GetComponent<AudioSource>());
            if (ballObject != null) probe.AddRange(ballObject.GetComponentsInChildren<AudioSource>(true));
            var plate = GameObject.Find(MainHomePlatePath);
            if (plate != null) probe.AddRange(plate.GetComponentsInChildren<AudioSource>(true));
            SceneSet(crowd, "voiceProbeSources", probe.ToArray());
            int changed = 0;
            foreach (var top in scene.GetRootGameObjects()) changed += ApplyPriorities(top);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[VVBC] " + scene.name + ": crowd wired (probe " + probe.Count + " sources), " + changed + " scene AudioSource priorities set");
        }

        private static void SceneSet(UdonBehaviour udon, string symbol, object value)
        {
            if (udon == null) return;
            Undo.RecordObject(udon, "VVBC crowd wiring");
            Set(udon, symbol, value);
            EditorUtility.SetDirty(udon);
            if (PrefabUtility.IsPartOfPrefabInstance(udon)) PrefabUtility.RecordPrefabInstancePropertyModifications(udon);
        }

        // ---- Helpers ----

        private static UdonBehaviour Find(GameObject root, string program)
        {
            if (root == null) return null;
            foreach (var u in root.GetComponentsInChildren<UdonBehaviour>(true))
                if (u.programSource != null && u.programSource.name == program) return u;
            return null;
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
    }
}
