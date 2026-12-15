using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

namespace VVBC.UploadChecks.Tests
{
    /// <summary>
    /// Re-implements the VRChat SDK build panel checks that VVBC treats as upload blockers
    /// (see docs/development/upload-checks.md) and fails on any hit in the Ballpark scene.
    /// The conditions mirror VRCSdkControlPanelWorldBuilder; SDK changes are reviewed by hand.
    /// </summary>
    public class UploadChecksTests
    {
        const string ScenePath = "Assets/VirtualVenueBaseballComponents/Scene/Ballpark.unity";
        const string ExclusionsPath = "Assets/VirtualVenueBaseballComponents/UploadChecks/Editor/UploadCheckExclusions.json";
        const string DefaultUiShaderName = "UI/Default";
        const string SuperSampledUiShaderName = "VRChat/Mobile/Worlds/Supersampled UI";

        const string SpatialAudioCheck = "SpatialAudio";
        const string ParticleRollCheck = "ParticleRoll";
        const string DefaultUiShaderCheck = "DefaultUiShader";
        const string BoxMipFilterCheck = "BoxMipFilter";
        static readonly string[] Checks = { SpatialAudioCheck, ParticleRollCheck, DefaultUiShaderCheck, BoxMipFilterCheck };

        [Serializable]
        class ExclusionFile
        {
            public List<Exclusion> exclusions = new List<Exclusion>();
        }

        [Serializable]
        class Exclusion
        {
            public string check;
            public string hierarchy;
            public string asset;
            public string reason;
        }

        /// <summary>One hit. Asset prefixes match the origin prefab or, for textures, the texture path.</summary>
        class Hit
        {
            public string Hierarchy;
            public string Origin;
            public string Texture;
            public string Detail;
        }

        SceneSetup[] _previousSetup;
        string _setupError;
        readonly List<string> _exclusionErrors = new List<string>();
        readonly Dictionary<string, List<Hit>> _hits = new Dictionary<string, List<Hit>>();

        [OneTimeSetUp]
        public void OpenSceneAndCollect()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene open = SceneManager.GetSceneAt(i);
                if (open.isDirty)
                {
                    _setupError = $"Scene '{open.path}' has unsaved changes. Save or discard them before running the upload checks.";
                    return;
                }
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                _setupError = "The upload checks run in Edit Mode only.";
                return;
            }

            _previousSetup = EditorSceneManager.GetSceneManagerSetup();
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            List<Exclusion> exclusions = LoadExclusions();
            var used = new bool[exclusions.Count];
            _hits[SpatialAudioCheck] = Filter(SpatialAudioCheck, CollectSpatialAudio(scene), exclusions, used);
            _hits[ParticleRollCheck] = Filter(ParticleRollCheck, CollectParticleRoll(scene), exclusions, used);
            _hits[DefaultUiShaderCheck] = Filter(DefaultUiShaderCheck, CollectDefaultUiShader(scene), exclusions, used);
            _hits[BoxMipFilterCheck] = Filter(BoxMipFilterCheck, CollectBoxMipFilter(scene), exclusions, used);

            for (int i = 0; i < exclusions.Count; i++)
            {
                if (!used[i] && IsValid(exclusions[i]))
                    _exclusionErrors.Add($"Exclusion #{i} ({Describe(exclusions[i])}) matches nothing; remove it.");
            }
        }

        [OneTimeTearDown]
        public void RestoreScenes()
        {
            // An unsaved untitled scene has no path and cannot be restored; Ballpark stays open then.
            if (_previousSetup != null && _previousSetup.Length > 0
                && _previousSetup.All(s => !string.IsNullOrEmpty(s.path)))
                EditorSceneManager.RestoreSceneManagerSetup(_previousSetup);
        }

        [Test]
        public void SpatialAudio() => AssertNoHits(SpatialAudioCheck,
            "AudioSource without VRC Spatial Audio Source");

        [Test]
        public void ParticleRoll() => AssertNoHits(ParticleRollCheck,
            "Billboard particle renderer with Allow Roll enabled");

        [Test]
        public void DefaultUiShader()
        {
            RequireSetup();
            Assert.IsNotNull(Shader.Find(SuperSampledUiShaderName),
                $"Shader '{SuperSampledUiShaderName}' was not found. The SDK only runs this check when it exists; review the SDK change by hand.");
            AssertNoHits(DefaultUiShaderCheck, "UI Graphic using the built-in UI/Default shader");
        }

        [Test]
        public void BoxMipFilter() => AssertNoHits(BoxMipFilterCheck,
            "Texture with Box mipmap filtering");

        [Test]
        public void ExclusionList()
        {
            RequireSetup();
            if (_exclusionErrors.Count > 0)
                Assert.Fail(string.Join("\n", _exclusionErrors));
        }

        void RequireSetup()
        {
            if (_setupError != null) Assert.Fail(_setupError);
        }

        void AssertNoHits(string check, string title)
        {
            RequireSetup();
            List<Hit> hits = _hits[check];
            if (hits.Count == 0) return;
            var message = new StringBuilder();
            message.Append(title).Append(": ").Append(hits.Count).Append(" hit(s) in ").Append(ScenePath);
            foreach (Hit hit in hits)
            {
                message.Append("\n- ").Append(hit.Texture ?? hit.Hierarchy);
                if (hit.Detail != null) message.Append(" [").Append(hit.Detail).Append(']');
                if (hit.Texture == null) message.Append(" (origin: ").Append(hit.Origin).Append(')');
            }
            Assert.Fail(message.ToString());
        }

        // ---- Exclusions ----

        List<Exclusion> LoadExclusions()
        {
            if (!File.Exists(ExclusionsPath))
            {
                _exclusionErrors.Add($"Exclusion list '{ExclusionsPath}' was not found.");
                return new List<Exclusion>();
            }
            ExclusionFile file;
            try
            {
                file = JsonUtility.FromJson<ExclusionFile>(File.ReadAllText(ExclusionsPath));
            }
            catch (Exception e)
            {
                _exclusionErrors.Add($"Exclusion list '{ExclusionsPath}' could not be parsed: {e.Message}");
                return new List<Exclusion>();
            }
            List<Exclusion> exclusions = file?.exclusions ?? new List<Exclusion>();
            for (int i = 0; i < exclusions.Count; i++)
            {
                Exclusion e = exclusions[i];
                if (e == null)
                {
                    exclusions[i] = new Exclusion();
                    _exclusionErrors.Add($"Exclusion #{i} is empty.");
                    continue;
                }
                if (e.check != "*" && !Checks.Contains(e.check))
                    _exclusionErrors.Add($"Exclusion #{i} has unknown check '{e.check}' (use {string.Join(", ", Checks)} or *).");
                if (string.IsNullOrEmpty(e.hierarchy) == string.IsNullOrEmpty(e.asset))
                    _exclusionErrors.Add($"Exclusion #{i} must set exactly one of 'hierarchy' or 'asset'.");
                if (string.IsNullOrWhiteSpace(e.reason))
                    _exclusionErrors.Add($"Exclusion #{i} has no reason.");
            }
            return exclusions;
        }

        static bool IsValid(Exclusion e) =>
            (e.check == "*" || Checks.Contains(e.check))
            && string.IsNullOrEmpty(e.hierarchy) != string.IsNullOrEmpty(e.asset)
            && !string.IsNullOrWhiteSpace(e.reason);

        static string Describe(Exclusion e) =>
            $"check {e.check}, " + (string.IsNullOrEmpty(e.hierarchy) ? $"asset '{e.asset}'" : $"hierarchy '{e.hierarchy}'");

        static List<Hit> Filter(string check, List<Hit> hits, List<Exclusion> exclusions, bool[] used)
        {
            var kept = new List<Hit>();
            foreach (Hit hit in hits)
            {
                bool excluded = false;
                for (int i = 0; i < exclusions.Count; i++)
                {
                    Exclusion e = exclusions[i];
                    if (!IsValid(e) || (e.check != "*" && e.check != check)) continue;
                    bool match = string.IsNullOrEmpty(e.hierarchy)
                        ? hit.Origin.StartsWith(e.asset, StringComparison.Ordinal)
                            || (hit.Texture != null && hit.Texture.StartsWith(e.asset, StringComparison.Ordinal))
                        : hit.Hierarchy.StartsWith(e.hierarchy, StringComparison.Ordinal);
                    if (!match) continue;
                    used[i] = true;
                    excluded = true;
                }
                if (!excluded) kept.Add(hit);
            }
            if (check != BoxMipFilterCheck) return kept;

            // Report each texture once, with the first renderer that still references it.
            return kept.GroupBy(h => h.Texture)
                .Select(g => new Hit
                {
                    Hierarchy = g.First().Hierarchy,
                    Origin = g.First().Origin,
                    Texture = g.Key,
                    Detail = $"{g.Count()} reference(s), e.g. {g.First().Detail} on {g.First().Hierarchy}",
                })
                .OrderBy(h => h.Texture, StringComparer.Ordinal)
                .ToList();
        }

        // ---- Collection (mirrors VRCSdkControlPanelWorldBuilder) ----

        /// <summary>Same set as the SDK's GatherComponentsOfTypeInScene, limited to the checked scene.</summary>
        static List<T> Gather<T>(Scene scene) where T : Component
        {
            var results = new List<T>();
            foreach (T candidate in Resources.FindObjectsOfTypeAll<T>())
            {
                if (EditorUtility.IsPersistent(candidate.transform.root.gameObject)) continue;
                if (candidate.hideFlags == HideFlags.NotEditable || candidate.hideFlags == HideFlags.HideAndDontSave) continue;
                if (candidate.gameObject.scene != scene) continue;
                results.Add(candidate);
            }
            return results;
        }

        static Hit HitFor(Component component, string detail) => new Hit
        {
            Hierarchy = HierarchyPath(component.transform),
            Origin = OriginOf(component.gameObject),
            Detail = detail,
        };

        static string HierarchyPath(Transform transform)
        {
            var parts = new List<string>();
            for (Transform t = transform; t != null; t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        /// <summary>The prefab asset that defines the object, or "scene" when it was placed in the scene itself.</summary>
        static string OriginOf(GameObject gameObject)
        {
            GameObject source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(gameObject);
            string path = source != null ? AssetDatabase.GetAssetPath(source) : null;
            return string.IsNullOrEmpty(path) ? "scene" : path;
        }

        static List<Hit> Sorted(List<Hit> hits) => hits.OrderBy(h => h.Hierarchy, StringComparer.Ordinal).ToList();

        static List<Hit> CollectSpatialAudio(Scene scene)
        {
            var hits = new List<Hit>();
            foreach (AudioSource source in Gather<AudioSource>(scene))
            {
                if (source.GetComponent<VRCSpatialAudioSource>() != null) continue;
                AnimationCurve curve = source.GetCustomCurve(AudioSourceCurveType.SpatialBlend);
                bool is2D = Math.Abs(source.spatialBlend) < float.Epsilon && (curve == null || curve.keys.Length <= 1);
                hits.Add(HitFor(source, is2D ? "2D" : "3D"));
            }
            return Sorted(hits);
        }

        static List<Hit> CollectParticleRoll(Scene scene)
        {
            var hits = new List<Hit>();
            foreach (ParticleSystemRenderer renderer in Gather<ParticleSystemRenderer>(scene))
            {
                if (renderer.renderMode == ParticleSystemRenderMode.Billboard && renderer.allowRoll)
                    hits.Add(HitFor(renderer, null));
            }
            return Sorted(hits);
        }

        static List<Hit> CollectDefaultUiShader(Scene scene)
        {
            var hits = new List<Hit>();
            foreach (Graphic graphic in Gather<Graphic>(scene))
            {
                bool usingDefaultUi;
                try
                {
                    if (graphic is TMP_SubMeshUI subMesh)
                    {
                        usingDefaultUi = subMesh.sharedMaterial != null
                            && subMesh.sharedMaterial.shader.name == DefaultUiShaderName;
                    }
                    else
                    {
                        usingDefaultUi = graphic.material != null
                            && graphic.material.shader.name == DefaultUiShaderName
                            && graphic.materialForRendering != null
                            && graphic.materialForRendering.shader.name == DefaultUiShaderName;
                    }
                }
                catch (Exception)
                {
                    // The SDK leaves graphics it cannot read alone.
                    usingDefaultUi = false;
                }
                if (usingDefaultUi) hits.Add(HitFor(graphic, graphic.GetType().Name));
            }
            return Sorted(hits);
        }

        static List<Hit> CollectBoxMipFilter(Scene scene)
        {
            var hits = new List<Hit>();
            foreach (Renderer renderer in Gather<Renderer>(scene))
            {
                foreach (Material material in renderer.sharedMaterials)
                {
                    if (!material) continue;
                    foreach (int id in material.GetTexturePropertyNameIDs())
                    {
                        Texture texture = material.GetTexture(id);
                        if (!texture) continue;
                        string path = AssetDatabase.GetAssetPath(texture);
                        if (string.IsNullOrEmpty(path)) continue;
                        if (!(AssetImporter.GetAtPath(path) is TextureImporter importer)) continue;
                        if (importer.mipmapFilter != TextureImporterMipFilter.BoxFilter || !importer.mipmapEnabled) continue;
                        Hit hit = HitFor(renderer, material.name);
                        hit.Texture = path;
                        hits.Add(hit);
                    }
                }
            }
            return Sorted(hits);
        }
    }
}
