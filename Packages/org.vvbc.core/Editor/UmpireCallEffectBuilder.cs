using System;
using System.Collections.Generic;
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
    // Builds the umpire call effect (docs/development/automatic-umpire.md#call-effects):
    // the icosphere and shard meshes, the materials, UmpireCallEffect.prefab (MaxSlots slots of
    // Particle Systems), nests it in MatchManager.prefab and wires MatchManager/UmpireCall to it.
    // Place In Open Scene wires a scene whose UmpireCall keeps its own Udon variable table.
    internal static class UmpireCallEffectBuilder
    {
        private const string Runtime = "Packages/org.vvbc.core/Runtime/";
        private const string PrefabPath = Runtime + "Prefabs/UmpireCallEffect.prefab";
        private const string MatchManagerPath = Runtime + "Prefabs/MatchManager.prefab";
        private const string SpherePath = Runtime + "Meshes/UmpireCallBarrier.asset";
        private const string ShardPath = Runtime + "Meshes/UmpireCallShard.asset";
        private const string OutTexturePath = Runtime + "Textures/UmpireCallOut.png";
        private const string SafeTexturePath = Runtime + "Textures/UmpireCallSafe.png";
        private const string OutTextMaterialPath = Runtime + "Materials/MT_UmpireCallOutText.mat";
        private const string SafeTextMaterialPath = Runtime + "Materials/MT_UmpireCallSafeText.mat";
        private const string BarrierMaterialPath = Runtime + "Materials/MT_UmpireCallBarrier.mat";
        private const string GlowMaterialPath = Runtime + "Materials/MT_UmpireCallGlow.mat";
        private const string ProgramName = "UmpireCallEffectBehaviour";
        private const string ScriptPath = Runtime + "Match/" + ProgramName + ".cs";

        private const int Slots = 4;            // UmpireCallEffectBehaviour.MaxSlots
        private const int SystemsPerSlot = 7;   // UmpireCallEffectBehaviour.SystemsPerSlot
        private const float ShardSeconds = 1.6f; // UmpireCallEffectBehaviour.ShardSeconds

        // Defaults until the Behaviour applies the config at its first effect.
        private const float TextSeconds = 2f;
        private const float BarrierSeconds = 1.4f;
        private const float ShatterDelay = 0.2f;

        [MenuItem("Tools/VVBC/Umpire/Build Call Effect Prefab")]
        internal static void Build()
        {
            ImportTexture(OutTexturePath);
            ImportTexture(SafeTexturePath);
            Mesh sphere = SaveMesh(SpherePath, Icosphere(1));
            Mesh shard = SaveMesh(ShardPath, Shard());
            Material outText = SaveMaterial(OutTextMaterialPath, "VVBC/Call Text", AssetDatabase.LoadAssetAtPath<Texture2D>(OutTexturePath));
            Material safeText = SaveMaterial(SafeTextMaterialPath, "VVBC/Call Text", AssetDatabase.LoadAssetAtPath<Texture2D>(SafeTexturePath));
            Material barrier = SaveMaterial(BarrierMaterialPath, "VVBC/Barrier", null);
            Material glow = SaveMaterial(GlowMaterialPath, "VVBC/Glow Particle", null);
            BuildPrefab(sphere, shard, outText, safeText, barrier, glow);
            NestInMatchManager();
            AssetDatabase.SaveAssets();
            Debug.Log("[VVBC] UmpireCallEffect.prefab written and nested in MatchManager.prefab");
        }

        [MenuItem("Tools/VVBC/Umpire/Place Call Effect In Open Scene")]
        internal static void PlaceInOpenScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            int wired = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (UdonBehaviour call in root.GetComponentsInChildren<UdonBehaviour>(true))
                {
                    if (!IsProgram(call, "UmpireCallBehaviour")) continue;
                    UdonBehaviour effect = FindEffectBeside(call.transform);
                    if (effect == null)
                    {
                        Debug.LogWarning("[VVBC] No UmpireCallEffect beside " + call.name + " (rebuild MatchManager.prefab first).", call);
                        continue;
                    }
                    if (UdonFields.ReadReference(call, "callEffect") == effect) continue;
                    UmpireConsoleBuilder.Set(call, "callEffect", effect);
                    UdonFields.MarkChanged(call);
                    wired++;
                }
            Debug.Log("[VVBC] UmpireCall wired to its call effect in " + wired + " place(s) in " + scene.name + ".");
        }

        private static bool IsProgram(UdonBehaviour udon, string name)
        {
            return udon.programSource is TsukimiProgramAsset asset && asset.name == name;
        }

        private static UdonBehaviour FindEffectBeside(Transform call)
        {
            Transform parent = call.parent != null ? call.parent : call;
            foreach (UdonBehaviour udon in parent.GetComponentsInChildren<UdonBehaviour>(true))
                if (IsProgram(udon, ProgramName)) return udon;
            return null;
        }

        // ---- Program ----

        private static TsukimiProgramAsset EnsureProgram()
        {
            var script = AssetDatabase.LoadAssetAtPath<MonoScript>(ScriptPath);
            if (script == null) throw new InvalidOperationException("No script " + ScriptPath);
            string folder = null;
            foreach (string guid in AssetDatabase.FindAssets("t:TsukimiProgramAsset"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var existing = AssetDatabase.LoadAssetAtPath<TsukimiProgramAsset>(path);
                if (existing != null && existing.sourceCsScript == script) return existing;
                if (path.EndsWith("/UmpireCallBehaviour.asset")) folder = path.Substring(0, path.LastIndexOf('/') + 1);
            }
            if (folder == null) throw new InvalidOperationException("No UmpireCallBehaviour Program Asset found");
            var asset = ScriptableObject.CreateInstance<TsukimiProgramAsset>();
            asset.sourceCsScript = script;
            AssetDatabase.CreateAsset(asset, folder + ProgramName + ".asset");
            asset.CompileFromSource();
            AssetDatabase.SaveAssets();
            return asset;
        }

        private static UdonBehaviour AddUdon(GameObject go, TsukimiProgramAsset program)
        {
            var udon = go.AddComponent<UdonBehaviour>();
            udon.programSource = program;
            var so = new SerializedObject(udon);
            so.FindProperty("serializedProgramAsset").objectReferenceValue = program.SerializedProgramAsset;
            so.ApplyModifiedPropertiesWithoutUndo();
            return udon;
        }

        // ---- Prefab ----

        private static void BuildPrefab(Mesh sphere, Mesh shard, Material outText, Material safeText, Material barrier, Material glow)
        {
            TsukimiProgramAsset program = EnsureProgram();
            var root = new GameObject("UmpireCallEffect");
            try
            {
                UdonBehaviour udon = AddUdon(root, program);
                var slots = new Transform[Slots];
                var texts = new Transform[Slots];
                var barriers = new Transform[Slots];
                var systems = new ParticleSystem[Slots * SystemsPerSlot];
                for (int i = 0; i < Slots; i++)
                {
                    slots[i] = Child(root.transform, "Slot" + i, Vector3.zero, 1f);
                    texts[i] = Child(slots[i], "Text", new Vector3(0f, 2.3f, 0f), 1.2f);
                    barriers[i] = Child(slots[i], "Barrier", new Vector3(0f, 1f, 0f), 1.5f);
                    int b = i * SystemsPerSlot;
                    systems[b + 0] = Text(texts[i], "OutText", outText);
                    systems[b + 1] = Barrier(barriers[i], "OutBarrier", sphere, barrier, false);
                    systems[b + 2] = Shards(barriers[i], shard, barrier);
                    systems[b + 3] = Sparks(barriers[i], glow);
                    systems[b + 4] = Text(texts[i], "SafeText", safeText);
                    systems[b + 5] = Barrier(barriers[i], "SafeBarrier", sphere, barrier, true);
                    systems[b + 6] = Motes(barriers[i], glow);
                }
                UmpireConsoleBuilder.Set(udon, "slots", slots);
                UmpireConsoleBuilder.Set(udon, "textAnchors", texts);
                UmpireConsoleBuilder.Set(udon, "barrierAnchors", barriers);
                UmpireConsoleBuilder.Set(udon, "systems", systems);
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static Transform Child(Transform parent, string name, Vector3 position, float scale)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = position;
            t.localScale = Vector3.one * scale;
            return t;
        }

        private static ParticleSystem NewSystem(Transform parent, string name, ParticleSystemSimulationSpace space, float lifetime, int maxParticles)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 1f;
            main.simulationSpace = space;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.startLifetime = lifetime;
            main.startSpeed = 0f;
            main.startColor = Color.white;
            main.maxParticles = maxParticles;
            main.gravityModifier = 0f;
            var emission = ps.emission;
            emission.rateOverTime = 0f;
            var shape = ps.shape;
            shape.enabled = false;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return ps;
        }

        private static void Burst(ParticleSystem ps, params ParticleSystem.Burst[] bursts)
        {
            var emission = ps.emission;
            emission.enabled = true;
            emission.SetBursts(bursts);
        }

        private static AnimationCurve Curve(params float[] timeValue)
        {
            var keys = new Keyframe[timeValue.Length / 2];
            for (int i = 0; i < keys.Length; i++) keys[i] = new Keyframe(timeValue[i * 2], timeValue[i * 2 + 1]);
            var curve = new AnimationCurve(keys);
            for (int i = 0; i < keys.Length; i++) AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
            for (int i = 0; i < keys.Length; i++) AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
            return curve;
        }

        private static void Size(ParticleSystem ps, AnimationCurve curve)
        {
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, curve);
        }

        private static void Fade(ParticleSystem ps, params float[] timeAlpha)
        {
            var alpha = new GradientAlphaKey[timeAlpha.Length / 2];
            for (int i = 0; i < alpha.Length; i++) alpha[i] = new GradientAlphaKey(timeAlpha[i * 2 + 1], timeAlpha[i * 2]);
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) }, alpha);
            var color = ps.colorOverLifetime;
            color.enabled = true;
            color.color = new ParticleSystem.MinMaxGradient(gradient);
        }

        // The text pops out of the player: from nothing to 1.3x and back to 1x within 0.15 s (of a
        // 2 s life), hopping up and settling, then holds and fades.
        private static ParticleSystem Text(Transform anchor, string name, Material material)
        {
            ParticleSystem ps = NewSystem(anchor, name, ParticleSystemSimulationSpace.Local, TextSeconds, 1);
            ps.transform.localPosition = new Vector3(0f, -0.12f, 0f);
            var main = ps.main;
            main.startSize3D = true;
            main.startSizeX = 1f;
            main.startSizeY = 0.5f;
            main.startSizeZ = 1f;
            Burst(ps, new ParticleSystem.Burst(0f, 1));
            Size(ps, Curve(0f, 0f, 0.04f, 1.3f, 0.075f, 1f, 0.85f, 1f, 1f, 0.92f));
            Fade(ps, 0f, 0f, 0.02f, 1f, 0.8f, 1f, 1f, 0f);
            var velocity = ps.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.Local;
            velocity.x = new ParticleSystem.MinMaxCurve(0f, Curve(0f, 0f, 1f, 0f));
            velocity.z = new ParticleSystem.MinMaxCurve(0f, Curve(0f, 0f, 1f, 0f));
            velocity.y = new ParticleSystem.MinMaxCurve(1f, Curve(0f, 2.4f, 0.05f, 0f, 0.08f, -0.9f, 0.11f, 0f, 1f, 0f));
            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.allowRoll = false;     // VRChat recommends billboards that do not roll with the head
            renderer.sharedMaterial = material;
            renderer.sortingFudge = -10f;
            return ps;
        }

        // SAFE: swells in, overshoots, pulses and fades. OUT: shows for the shatter delay, then
        // the shards take over.
        private static ParticleSystem Barrier(Transform anchor, string name, Mesh sphere, Material material, bool safe)
        {
            ParticleSystem ps = NewSystem(anchor, name, ParticleSystemSimulationSpace.Local, safe ? BarrierSeconds : ShatterDelay, 1);
            var main = ps.main;
            main.startSize = 1f;
            Burst(ps, new ParticleSystem.Burst(0f, 1));
            if (safe)
            {
                Size(ps, Curve(0f, 0.6f, 0.12f, 1.06f, 0.22f, 1f, 0.42f, 1.035f, 0.62f, 1f, 0.82f, 1.02f, 1f, 1.04f));
                Fade(ps, 0f, 0f, 0.08f, 1f, 0.7f, 0.8f, 1f, 0f);
            }
            else
            {
                Size(ps, Curve(0f, 0.85f, 0.5f, 1.05f, 1f, 1f));
                Fade(ps, 0f, 0.4f, 0.3f, 1f, 1f, 1f);
            }
            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Mesh;
            renderer.mesh = sphere;
            renderer.alignment = ParticleSystemRenderSpace.Local;
            renderer.sharedMaterial = material;
            return ps;
        }

        // Triangles of the broken barrier: thrown outward from its surface, tumbling and falling.
        private static ParticleSystem Shards(Transform anchor, Mesh shard, Material material)
        {
            ParticleSystem ps = NewSystem(anchor, "OutShards", ParticleSystemSimulationSpace.World, ShardSeconds, 80);
            var main = ps.main;
            main.startDelay = ShatterDelay;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, ShardSeconds);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 3.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.42f);
            main.startRotation3D = true;
            main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = 0.55f;
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 1f;
            shape.radiusThickness = 0f;
            Burst(ps, new ParticleSystem.Burst(0f, 60));
            Fade(ps, 0f, 1f, 0.6f, 0.9f, 1f, 0f);
            var rotation = ps.rotationOverLifetime;
            rotation.enabled = true;
            rotation.separateAxes = true;
            rotation.x = new ParticleSystem.MinMaxCurve(-6f, 6f);
            rotation.y = new ParticleSystem.MinMaxCurve(-6f, 6f);
            rotation.z = new ParticleSystem.MinMaxCurve(-6f, 6f);
            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Mesh;
            renderer.mesh = shard;
            renderer.alignment = ParticleSystemRenderSpace.World;
            renderer.sharedMaterial = material;
            return ps;
        }

        private static ParticleSystem Sparks(Transform anchor, Material material)
        {
            ParticleSystem ps = NewSystem(anchor, "OutSparks", ParticleSystemSimulationSpace.World, 0.8f, 80);
            var main = ps.main;
            main.startDelay = ShatterDelay;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.08f);
            main.gravityModifier = 0.4f;
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 1f;
            shape.radiusThickness = 0f;
            Burst(ps, new ParticleSystem.Burst(0f, 50));
            Fade(ps, 0f, 1f, 0.5f, 1f, 1f, 0f);
            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.velocityScale = 0.06f;
            renderer.lengthScale = 1f;
            renderer.sharedMaterial = material;
            return ps;
        }

        // Green motes rising from the barrier's surface.
        private static ParticleSystem Motes(Transform anchor, Material material)
        {
            ParticleSystem ps = NewSystem(anchor, "SafeMotes", ParticleSystemSimulationSpace.Local, 1.4f, 80);
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.1f);
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 1f;
            shape.radiusThickness = 0f;
            Burst(ps, new ParticleSystem.Burst(0f, 30), new ParticleSystem.Burst(0.3f, 20));
            Fade(ps, 0f, 0f, 0.15f, 1f, 0.7f, 0.8f, 1f, 0f);
            var velocity = ps.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.Local;
            // All three axes in the same mode (random between two constants), as Unity requires.
            velocity.x = new ParticleSystem.MinMaxCurve(0f, 0f);
            velocity.y = new ParticleSystem.MinMaxCurve(0.35f, 0.7f);
            velocity.z = new ParticleSystem.MinMaxCurve(0f, 0f);
            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.allowRoll = false;
            renderer.sharedMaterial = material;
            return ps;
        }

        // ---- MatchManager ----

        private static void NestInMatchManager()
        {
            var effectPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            GameObject manager = PrefabUtility.LoadPrefabContents(MatchManagerPath);
            try
            {
                UdonBehaviour call = null;
                foreach (UdonBehaviour udon in manager.GetComponentsInChildren<UdonBehaviour>(true))
                    if (IsProgram(udon, "UmpireCallBehaviour")) call = udon;
                if (call == null) throw new InvalidOperationException("MatchManager.prefab has no UmpireCall");
                UdonBehaviour effect = FindEffectBeside(call.transform);
                if (effect == null)
                {
                    var instance = (GameObject)PrefabUtility.InstantiatePrefab(effectPrefab, call.transform.parent);
                    instance.transform.SetSiblingIndex(call.transform.GetSiblingIndex() + 1);
                    effect = instance.GetComponent<UdonBehaviour>();
                }
                UmpireConsoleBuilder.Set(call, "callEffect", effect);
                PrefabUtility.SaveAsPrefabAsset(manager, MatchManagerPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(manager); }
        }

        // ---- Assets ----

        // Grey luminance plus alpha, read as data (not sRGB) so the shader's thresholds hold.
        private static void ImportTexture(string path)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            if (importer == null) throw new InvalidOperationException("No texture " + path);
            bool changed = importer.sRGBTexture || !importer.alphaIsTransparency || importer.wrapMode != TextureWrapMode.Clamp
                || importer.textureCompression != TextureImporterCompression.CompressedHQ || !importer.mipmapEnabled
                || importer.mipmapFilter != TextureImporterMipFilter.KaiserFilter;
            if (!changed) return;
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = false;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.mipmapEnabled = true;
            importer.mipmapFilter = TextureImporterMipFilter.KaiserFilter;   // Box blurs distant text (SDK alert)
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
        }

        private static Material SaveMaterial(string path, string shaderName, Texture texture)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null) throw new InvalidOperationException("No shader " + shaderName);
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            if (texture != null) material.SetTexture("_MainTex", texture);
            material.enableInstancing = false;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Mesh SaveMesh(string path, Mesh mesh)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }
            existing.Clear();
            existing.SetVertices(mesh.vertices);
            existing.SetNormals(mesh.normals);
            existing.SetUVs(0, mesh.uv);
            existing.SetTriangles(mesh.triangles, 0);
            existing.RecalculateBounds();
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(mesh);
            return existing;
        }

        // A unit icosphere whose triangles share no vertices: each carries its corners in UV
        // ((0,0), (1,0), (0,1)) for the edge glow, with the sphere's smooth normals for the rim.
        private static Mesh Icosphere(int subdivisions)
        {
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            var points = new List<Vector3>
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
            };
            for (int i = 0; i < points.Count; i++) points[i] = points[i].normalized;
            var faces = new List<int>
            {
                0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
                3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
            };
            for (int s = 0; s < subdivisions; s++)
            {
                var cache = new Dictionary<long, int>();
                var next = new List<int>();
                for (int f = 0; f < faces.Count; f += 3)
                {
                    int a = faces[f], b = faces[f + 1], c = faces[f + 2];
                    int ab = Middle(points, cache, a, b), bc = Middle(points, cache, b, c), ca = Middle(points, cache, c, a);
                    next.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
                }
                faces = next;
            }
            var vertices = new Vector3[faces.Count];
            var normals = new Vector3[faces.Count];
            var uvs = new Vector2[faces.Count];
            var triangles = new int[faces.Count];
            Vector2[] corners = { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f) };
            for (int i = 0; i < faces.Count; i++)
            {
                vertices[i] = points[faces[i]];
                normals[i] = points[faces[i]];
                uvs[i] = corners[i % 3];
                triangles[i] = i;
            }
            var mesh = new Mesh { name = "UmpireCallBarrier", vertices = vertices, normals = normals, uv = uvs, triangles = triangles };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static int Middle(List<Vector3> points, Dictionary<long, int> cache, int a, int b)
        {
            long key = a < b ? ((long)a << 32) + b : ((long)b << 32) + a;
            if (cache.TryGetValue(key, out int index)) return index;
            points.Add(((points[a] + points[b]) * 0.5f).normalized);
            cache[key] = points.Count - 1;
            return points.Count - 1;
        }

        // One irregular shard triangle about the origin, its corners in UV like the sphere's.
        private static Mesh Shard()
        {
            var vertices = new[] { new Vector3(-0.42f, -0.3f, 0f), new Vector3(0.5f, -0.22f, 0f), new Vector3(-0.08f, 0.52f, 0f) };
            var mesh = new Mesh
            {
                name = "UmpireCallShard",
                vertices = vertices,
                normals = new[] { Vector3.back, Vector3.back, Vector3.back },
                uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f) },
                triangles = new[] { 0, 1, 2 },
            };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
