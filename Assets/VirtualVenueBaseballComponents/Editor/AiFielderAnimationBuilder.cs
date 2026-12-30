using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VVBC.Toolchain
{
    // The checked-in humanoid clips are the source for both controllers. Only the preview
    // helpers below need the PUDDLE model.
    public static class AiFielderAnimationBuilder
    {
        public const string ModelPath = "Assets/VVBCPrivate/Anagura_Works/PUDDLE/Titans/PUDDLE Titans.prefab";
        public const string ClipFolder = "Assets/VirtualVenueBaseballComponents/Animations/AiFielder";
        public const float ThrowRelease = 0.7f;

        public static readonly string[] ClipNames =
        {
            "AiFielder Idle", "AiFielder Jog", "AiFielder Run", "AiFielder Sprint",
            "AiFielder Ready", "AiFielder Catch Low", "AiFielder Catch Mid", "AiFielder Catch High",
            "AiFielder Throw", "AiFielder Catcher Squat", "AiFielder Catcher Catch"
        };

        static AnimationClip LoadClip(string name)
        {
            string path = ClipFolder + "/" + name + ".anim";
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (!clip) throw new InvalidOperationException("Missing fielder clip. Restore it from Git: " + path);
            if (!clip.isHumanMotion || clip.length <= 0f)
                throw new InvalidOperationException("Expected a humanoid fielder clip: " + path);
            return clip;
        }

        internal static Dictionary<string, AnimationClip> LoadClips()
        {
            return ClipNames.ToDictionary(name => name, LoadClip);
        }

        // Keep the menu and entry point used by existing editor scripts. The former pose
        // generator would replace the authored curves, so this step only checks the inputs.
        [MenuItem("Tools/VVBC/AI/Build Fielder Animation Clips")]
        public static void BuildClips()
        {
            var clips = LoadClips();
            Debug.Log("[VVBC] Verified " + clips.Count + " AI fielder clips in " + ClipFolder);
        }

        // ---------------------------------------------------------------- preview on the model

        class Rig
        {
            public GameObject root;
            public Animator animator;
            public Dictionary<Transform, Quaternion> restRotation = new Dictionary<Transform, Quaternion>();
        }

        static Rig Open()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (!prefab) throw new InvalidOperationException("The model to pose is missing: " + ModelPath);
            var rig = new Rig { root = UnityEngine.Object.Instantiate(prefab) };
            rig.root.hideFlags = HideFlags.HideAndDontSave;
            rig.root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            rig.animator = rig.root.GetComponent<Animator>();
            foreach (var t in rig.root.GetComponentsInChildren<Transform>(true))
                rig.restRotation[t] = t.rotation;
            return rig;
        }

        static void Sample(Rig rig, AnimationClip clip, float time)
        {
            foreach (var kv in rig.restRotation) kv.Key.rotation = kv.Value;
            clip.SampleAnimation(rig.root, time);
        }

        // Report the authored poses at their actual key times, including locomotion clips.
        public static string Report(string name)
        {
            var clip = LoadClip(name);
            var times = AnimationUtility.GetCurveBindings(clip)
                .SelectMany(binding => AnimationUtility.GetEditorCurve(clip, binding).keys)
                .Select(key => key.time).Distinct().OrderBy(time => time);
            var text = new System.Text.StringBuilder();
            var rig = Open();
            try
            {
                HumanBodyBones[] bones = { HumanBodyBones.Hips, HumanBodyBones.Head, HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.RightLowerArm, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot };
                foreach (float time in times)
                {
                    Sample(rig, clip, time);
                    text.AppendLine(name + " " + time.ToString("0.000") + ": " + string.Join(" ",
                        bones.Select(b => b + " " + rig.animator.GetBoneTransform(b).position.ToString("0.00"))));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(rig.root); }
            return text.ToString();
        }

        // ---------------------------------------------------------------- preview sheets

        // Renders a clip at several times, from the front quarter and from the side, into one PNG.
        public static string RenderSheet(string clipPath, float[] times, string outPath, float modelScale = 1f, int cell = 448, Vector3[] views = null)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
            if (!clip) clip = AssetDatabase.LoadAllAssetsAtPath(clipPath).OfType<AnimationClip>().First(c => !c.name.StartsWith("__"));
            var rig = Open();

            // A sampled humanoid clip places the body in the world, so the model stays at the origin
            // and the camera sees only its layer.
            const int layer = 31;
            Vector3 origin = Vector3.zero;
            rig.root.transform.position = origin;
            rig.root.transform.localScale = Vector3.one * modelScale;
            foreach (var t in rig.root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
            var ground = GameObject.CreatePrimitive(PrimitiveType.Quad);
            ground.hideFlags = HideFlags.HideAndDontSave;
            ground.layer = layer;
            var groundMaterial = new Material(Shader.Find("Unlit/Color")) { color = new Color(0.25f, 0.45f, 0.3f), hideFlags = HideFlags.HideAndDontSave };
            ground.GetComponent<Renderer>().sharedMaterial = groundMaterial;
            ground.transform.SetPositionAndRotation(origin, Quaternion.Euler(90f, 0f, 0f));
            ground.transform.localScale = Vector3.one * 6f;
            var lightObject = new GameObject("sheet light") { hideFlags = HideFlags.HideAndDontSave };
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.cullingMask = 1 << layer;
            lightObject.transform.rotation = Quaternion.Euler(45f, 150f, 0f);
            var cameraObject = new GameObject("sheet camera") { hideFlags = HideFlags.HideAndDontSave };
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.35f, 0.4f, 0.5f);
            camera.orthographic = true;
            camera.cullingMask = 1 << layer;
            camera.orthographicSize = 0.8f * modelScale;
            camera.nearClipPlane = 0.1f; camera.farClipPlane = 20f;
            var target = new RenderTexture(cell, cell, 24);
            camera.targetTexture = target;
            // A skinned mesh is skinned once per editor frame unless told to follow its bones at
            // every render.
            foreach (var skin in rig.root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                skin.forceMatrixRecalculationPerRender = true;
                skin.updateWhenOffscreen = true;
            }
            if (views == null) views = new[] { new Vector3(-0.6f, 0.25f, 1f), new Vector3(1f, 0.1f, 0f) };
            var sheet = new Texture2D(cell * times.Length, cell * views.Length, TextureFormat.RGB24, false);
            Vector3 centre = origin + new Vector3(0f, 0.7f * modelScale, 0f);
            try
            {
                for (int i = 0; i < times.Length; i++)
                {
                    Sample(rig, clip, Mathf.Min(times[i], clip.length));
                    for (int v = 0; v < views.Length; v++)
                    {
                        cameraObject.transform.position = centre + views[v].normalized * 5f;
                        cameraObject.transform.LookAt(centre);
                        camera.Render();
                        RenderTexture.active = target;
                        sheet.ReadPixels(new Rect(0, 0, cell, cell), i * cell, (views.Length - 1 - v) * cell);
                    }
                }
                RenderTexture.active = null;
                sheet.Apply();
                Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                File.WriteAllBytes(outPath, sheet.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(sheet);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(lightObject);
                UnityEngine.Object.DestroyImmediate(ground);
                UnityEngine.Object.DestroyImmediate(rig.root);
            }
            return outPath;
        }
    }
}
