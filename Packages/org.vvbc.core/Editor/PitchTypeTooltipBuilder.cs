using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.Udon;

namespace VVBC.Editor
{
    // The type tooltip and the outlined aim labels (docs/development/manual-pitching.md#type-tooltip,
    // catcher-lead.md#display-local, fielding-system.md#aim-markers):
    // - imports the tooltip textures (Runtime/Textures/type_tooltip_*.png, tooltip_lock.png) and
    //   makes their materials;
    // - makes the outlined label font material from the core font;
    // - puts Cursor/TypeTooltip into ManualPitchMound.prefab and removes Feedback/PitchTypeLabel;
    // - gives every aim marker label of ThrowAim.prefab the outlined material;
    // - in the open scene, copies the tooltip under each CatcherLead's cursor and removes its old
    //   type label.
    // The reticle's own outline is baked into Runtime/Textures/reticle.png.
    internal static class PitchTypeTooltipBuilder
    {
        private const string TextureFolder = "Packages/org.vvbc.core/Runtime/Textures/";
        private const string MaterialFolder = "Packages/org.vvbc.core/Runtime/Materials/";
        private const string MoundPrefabPath = "Packages/org.vvbc.core/Runtime/Prefabs/ManualPitchMound.prefab";
        private const string ThrowAimPrefabPath = "Packages/org.vvbc.core/Runtime/Prefabs/ThrowAim.prefab";
        private const string OutlineFontMaterialPath = MaterialFolder + "LiberationSans SDF - VVBC Outline.mat";
        private const string UnlitShader = "VVBC/Unlit Transparent";
        private const string CatcherLeadProgram = "CatcherLeadBehaviour";

        // Layout in cursor units: 1 m at the cursorSize (1.0) of the prefab and its instances. The
        // textures hold the panel and its tail (0.62 x 0.27 m, the tail 0.05 m of it).
        private const float Width = 0.62f;
        private const float PanelHeight = 0.22f;
        private const float TailHeight = 0.05f;
        // The tail's tip, just above the reticle's top tick (the ring fills 85 % of the quad).
        private const float TipY = 0.46f;
        private const float CapHeight = 0.13f;
        // LiberationSans: cap height 0.73 em; a 3D TextMeshPro's font size 1 is 0.1 m per em.
        private const float FontSize = CapHeight / 0.73f * 10f;
        private const float LockSize = 0.09f;
        // The text area: right of the padlock (its centre 0.11 m in from the left edge) to 0.04 m
        // from the right edge; longer texts (a code with its repertoire slot) are sized down to fit.
        private const float LockCentreInset = 0.11f;
        private const float TextLeftInset = 0.17f;
        private const float TextRightInset = 0.04f;
        private const float TextWidth = Width - TextLeftInset - TextRightInset;
        private const float TextCentreX = (TextLeftInset - TextRightInset) * 0.5f;

        private static readonly Color OutlineColor = new Color(0.03f, 0.04f, 0.06f, 1f);

        [MenuItem("VVBC/Manual Pitch/Build Type Tooltip And Aim Outlines")]
        internal static void Build()
        {
            Material border = UnlitMaterial("MT_TypeTooltipBorder", ImportTexture("type_tooltip_border.png"));
            Material fill = UnlitMaterial("MT_TypeTooltipFill", ImportTexture("type_tooltip_fill.png"));
            Material padlock = UnlitMaterial("MT_TypeTooltipLock", ImportTexture("tooltip_lock.png"));
            Material outline = OutlineFontMaterial();
            BuildMoundTooltip(border, fill, padlock);
            OutlineThrowAimLabels(outline);
            AssetDatabase.SaveAssets();
            Debug.Log("[VVBC] built the type tooltip in " + MoundPrefabPath + " and outlined the labels of " + ThrowAimPrefabPath);
        }

        // ---- Assets ----

        private static Texture2D ImportTexture(string file)
        {
            string path = TextureFolder + file;
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            if (importer == null) throw new System.InvalidOperationException("Missing texture " + path);
            importer.textureType = TextureImporterType.Default;
            importer.alphaIsTransparency = true;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.mipmapEnabled = true;
            importer.mipmapFilter = TextureImporterMipFilter.KaiserFilter;   // Box blurs at a distance (SDK alert)
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = 1024;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static Material UnlitMaterial(string name, Texture2D texture)
        {
            string path = MaterialFolder + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(Shader.Find(UnlitShader)) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = Shader.Find(UnlitShader);
            material.mainTexture = texture;
            material.SetColor("_Color", Color.white);
            if (material.HasProperty("_Cull")) material.SetFloat("_Cull", (float)CullMode.Back);
            EditorUtility.SetDirty(material);
            return material;
        }

        // The core font's material with the outline on (the aim markers' labels).
        private static Material OutlineFontMaterial()
        {
            TMP_FontAsset font = VVBCFonts.Default;
            var material = AssetDatabase.LoadAssetAtPath<Material>(OutlineFontMaterialPath);
            if (material == null)
            {
                material = new Material(font.material) { name = "LiberationSans SDF - VVBC Outline" };
                AssetDatabase.CreateAsset(material, OutlineFontMaterialPath);
            }
            else material.CopyPropertiesFromMaterial(font.material);
            material.EnableKeyword(ShaderUtilities.Keyword_Outline);
            material.SetColor(ShaderUtilities.ID_OutlineColor, OutlineColor);
            material.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.2f);
            material.SetFloat(ShaderUtilities.ID_FaceDilate, 0.1f);
            ShaderUtilities.UpdateShaderRatios(material);
            EditorUtility.SetDirty(material);
            return material;
        }

        // ---- Mound prefab ----

        private static void BuildMoundTooltip(Material border, Material fill, Material padlock)
        {
            GameObject contents = PrefabUtility.LoadPrefabContents(MoundPrefabPath);
            try
            {
                Transform cursor = contents.transform.Find("Cursor");
                if (cursor == null) throw new System.InvalidOperationException("ManualPitchMound has no Cursor.");
                Transform old = cursor.Find("TypeTooltip");
                if (old != null) Object.DestroyImmediate(old.gameObject);
                Transform label = contents.transform.Find("Feedback/PitchTypeLabel");
                if (label != null) Object.DestroyImmediate(label.gameObject);

                var root = new GameObject("TypeTooltip");
                root.layer = cursor.gameObject.layer;
                root.transform.SetParent(cursor, false);
                float shapeY = TipY + (PanelHeight + TailHeight) * 0.5f;
                float panelY = TipY + TailHeight + PanelHeight * 0.5f;
                // The viewer is on the cursor's -Z side: nearer parts have a smaller z.
                Quad(root.transform, "Border", border, new Vector3(0f, shapeY, 0f), new Vector3(Width, PanelHeight + TailHeight, 1f), 0);
                Quad(root.transform, "Fill", fill, new Vector3(0f, shapeY, -0.001f), new Vector3(Width, PanelHeight + TailHeight, 1f), 1);
                Quad(root.transform, "Lock", padlock, new Vector3(-Width * 0.5f + LockCentreInset, panelY, -0.002f), new Vector3(LockSize, LockSize, 1f), 2);
                Text(root.transform, new Vector3(TextCentreX, panelY, -0.002f));
                UploadReadiness.ApplySuperSampledUi(contents);
                PrefabUtility.SaveAsPrefabAsset(contents, MoundPrefabPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(contents); }
        }

        // The parts share the transparent queue, where Unity sorts by distance to each renderer's
        // centre: the order is set (border, fill, padlock, text) so the full-shape border never
        // covers the fill and the text never goes under it.
        private static void Quad(Transform parent, string name, Material material, Vector3 position, Vector3 scale, int order)
        {
            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = name;
            quad.layer = parent.gameObject.layer;
            Object.DestroyImmediate(quad.GetComponent<Collider>());
            quad.transform.SetParent(parent, false);
            quad.transform.localPosition = position;
            quad.transform.localScale = scale;
            var renderer = quad.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sortingOrder = order;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        private static void Text(Transform parent, Vector3 position)
        {
            var go = new GameObject("Text");
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<TextMeshPro>();
            // In prefab contents the component's Awake has not run: its renderer is read lazily
            // here, or setting the font dereferences null.
            if (text.renderer == null) throw new System.InvalidOperationException("TypeTooltip/Text has no renderer.");
            text.font = VVBCFonts.Default;
            text.text = "4SFB";
            text.fontSize = FontSize;
            text.fontStyle = FontStyles.Bold;
            text.alignment = TextAlignmentOptions.Center;
            text.enableWordWrapping = false;
            text.enableAutoSizing = true;
            text.fontSizeMax = FontSize;
            text.fontSizeMin = FontSize * 0.4f;
            text.overflowMode = TextOverflowModes.Overflow;
            text.color = Color.white;
            text.rectTransform.sizeDelta = new Vector2(TextWidth, PanelHeight);
            text.rectTransform.localPosition = position;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sortingOrder = 3;
        }

        // ---- ThrowAim labels ----

        private static void OutlineThrowAimLabels(Material outline)
        {
            GameObject contents = PrefabUtility.LoadPrefabContents(ThrowAimPrefabPath);
            try
            {
                Transform tracker = contents.transform.Find("Tracker");
                if (tracker == null) throw new System.InvalidOperationException("ThrowAim has no Tracker.");
                int count = 0;
                foreach (Transform marker in tracker)
                {
                    if (!marker.name.StartsWith("Marker") && marker.name != "PlayerMarker") continue;
                    Transform label = marker.Find("Label");
                    var text = label != null ? label.GetComponent<TextMeshPro>() : null;
                    if (text == null) continue;
                    text.fontSharedMaterial = outline;
                    count++;
                }
                UploadReadiness.ApplySuperSampledUi(contents);
                PrefabUtility.SaveAsPrefabAsset(contents, ThrowAimPrefabPath);
                Debug.Log("[VVBC] outlined " + count + " ThrowAim labels");
            }
            finally { PrefabUtility.UnloadPrefabContents(contents); }
        }

        // ---- Catcher leads in the open scene ----

        [MenuItem("VVBC/Manual Pitch/Add Type Tooltip To Catcher Leads In Open Scene")]
        internal static void AddToCatcherLeads()
        {
            var moundPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(MoundPrefabPath);
            Transform source = moundPrefab != null ? moundPrefab.transform.Find("Cursor/TypeTooltip") : null;
            if (source == null)
            {
                Debug.LogError("[VVBC] build the type tooltip first (" + MoundPrefabPath + " has no Cursor/TypeTooltip).");
                return;
            }
            var scene = EditorSceneManager.GetActiveScene();
            int count = 0;
            foreach (var udon in Object.FindObjectsOfType<UdonBehaviour>(true))
            {
                if (udon.gameObject.scene != scene || udon.programSource == null || udon.programSource.name != CatcherLeadProgram) continue;
                if (!udon.publicVariables.TryGetVariableValue("cursor", out Transform cursor) || cursor == null)
                {
                    Debug.LogWarning("[VVBC] " + udon.name + " has no cursor; skipped.", udon);
                    continue;
                }
                Transform old = cursor.Find("TypeTooltip");
                if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
                var copy = (GameObject)Object.Instantiate(source.gameObject, cursor, false);
                copy.name = "TypeTooltip";
                Undo.RegisterCreatedObjectUndo(copy, "Add Type Tooltip");
                // The plain label the tooltip replaces (the field is gone from the program).
                if (udon.publicVariables.TryGetVariableValue("typeLabel", out TextMeshPro label) && label != null &&
                    !label.transform.IsChildOf(cursor))
                    Undo.DestroyObjectImmediate(label.gameObject);
                if (udon.publicVariables.TryGetVariableType("typeLabel", out _))
                {
                    Undo.RecordObject(udon, "Add Type Tooltip");
                    udon.publicVariables.RemoveVariable("typeLabel");
                }
                EditorUtility.SetDirty(udon);
                count++;
            }
            if (count > 0) EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[VVBC] added the type tooltip to " + count + " catcher lead(s) in " + scene.name);
        }
    }
}
