using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;

namespace VVBC.Editor
{
    // Keeps generated content clear of the VRChat SDK build panel alerts that the upload checks
    // (docs/development/upload-checks.md) fail on.
    internal static class UploadReadiness
    {
        // VRCSuperSampledUIMaterial.mat in com.vrchat.worlds (the material the SDK's Auto Fix assigns).
        private const string SuperSampledUiMaterialGuid = "35630e38b4e5ffb40b44ec5348b4333f";
        private const string DefaultUiShaderName = "UI/Default";

        // Gives an AudioSource the VRC Spatial Audio Source the client would otherwise add at runtime,
        // with the component defaults (Gain 10 dB, Near 0, Far 40 m, no volumetric radius, inverse-square
        // falloff instead of the AudioSource curve), so it sounds as it did without one. A 2D source keeps
        // spatialization off, as the SDK's Auto Fix does. Returns false when one is already there.
        internal static bool AddSpatialAudio(AudioSource source)
        {
            if (source == null || source.GetComponent<VRCSpatialAudioSource>() != null) return false;
            var spatial = source.gameObject.AddComponent<VRCSpatialAudioSource>();
            spatial.Gain = 10f;
            spatial.Near = 0f;
            spatial.Far = 40f;
            spatial.VolumetricRadius = 0f;
            spatial.UseAudioSourceVolumeCurve = false;
            spatial.EnableSpatialization = !Is2D(source);
            return true;
        }

        // Same test as the SDK build panel (IsAudioSource2D).
        private static bool Is2D(AudioSource source)
        {
            AnimationCurve curve = source.GetCustomCurve(AudioSourceCurveType.SpatialBlend);
            return Math.Abs(source.spatialBlend) < float.Epsilon && (curve == null || curve.keys.Length <= 1);
        }

        // Points every Graphic under root that renders with the built-in UI/Default shader at the
        // super-sampled UI material. Sets the serialized m_Material directly: a world-space
        // TextMeshPro draws with its font material, so its Graphic material is unused and stays harmless.
        // Returns how many graphics changed.
        internal static int ApplySuperSampledUi(GameObject root)
        {
            if (root == null) return 0;
            var material = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(SuperSampledUiMaterialGuid));
            if (material == null) throw new InvalidOperationException("VRCSuperSampledUIMaterial not found (com.vrchat.worlds)");
            int changed = 0;
            foreach (var graphic in root.GetComponentsInChildren<Graphic>(true))
            {
                if (!UsesDefaultUi(graphic)) continue;
                var serialized = new SerializedObject(graphic);
                serialized.FindProperty("m_Material").objectReferenceValue = material;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                changed++;
            }
            return changed;
        }

        private static bool UsesDefaultUi(Graphic graphic)
        {
            // A TMP sub-mesh's material is managed by its text; leave it to the upload checks to report.
            if (graphic is TMPro.TMP_SubMeshUI) return false;
            try
            {
                return graphic.material != null && graphic.material.shader.name == DefaultUiShaderName;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
