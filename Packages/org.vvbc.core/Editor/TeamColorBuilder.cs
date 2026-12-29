using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // The team colours (docs/development/team-colors.md): the Behaviour that hands them out on the MatchManager
    // prefab, and what follows it in the open scene (the boards, their stadium name, the movies, the umpire page).
    internal static class TeamColorBuilder
    {
        private const string MatchFolder = "Packages/org.vvbc.core/Runtime/Match/";
        private const string MatchManagerPath = "Packages/org.vvbc.core/Runtime/Prefabs/MatchManager.prefab";
        private const string Program = nameof(StadiumColorsBehaviour);
        private const string PanelProgram = nameof(TeamColorPanelBehaviour);
        private const string NetCanvas = "BacknetScreenCanvas", CentreCanvas = "BackScreenCanvas";
        private const string Surfaces = "Surfaces", NameSurface = "Name", StadiumName = "Stadium Name";

        // One pattern's colour (TeamColorRules), as it is seen.
        internal static Color ColorOf(int pattern, int role)
        {
            if (table == null)
            {
                var host = new GameObject(Program) { hideFlags = HideFlags.HideAndDontSave };
                try { table = host.AddComponent<StadiumColorsBehaviour>().table; }
                finally { Object.DestroyImmediate(host); }
            }
            return StadiumColorsBehaviour.ColorOf(table[pattern * TeamColorRules.RoleCount + role]);
        }

        private static int[] table;

        [MenuItem("VVBC/Match/Set Up Team Colors (MatchManager And Open Scene)")]
        internal static void SetUp()
        {
            AddToMatchManager();
            Connect(SceneManager.GetActiveScene());
        }

        internal static void AddToMatchManager()
        {
            var program = UmpireConsoleBuilder.EnsureProgram(Program, MatchFolder);
            UmpireConsoleBuilder.EnsureProgram(PanelProgram, MatchFolder);
            var root = PrefabUtility.LoadPrefabContents(MatchManagerPath);
            try
            {
                var colors = Find(root, Program);
                if (colors == null)
                {
                    var child = new GameObject("TeamColors");
                    child.transform.SetParent(root.transform, false);
                    colors = child.AddComponent<UdonBehaviour>();
                    colors.programSource = program;
                    var so = new SerializedObject(colors);
                    so.FindProperty("serializedProgramAsset").objectReferenceValue = program.SerializedProgramAsset;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    colors.SyncMethod = Networking.SyncType.None;
                }
                UmpireConsoleBuilder.Set(colors, "teamNames", Find(root, "MatchTeamMetadataBehaviour"));
                PrefabUtility.SaveAsPrefabAsset(root, MatchManagerPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        internal static void Connect(Scene scene)
        {
            var colors = All(scene, Program).Find(u => true);
            if (colors == null) throw new InvalidOperationException("no " + Program + " in " + scene.name + ": is the MatchManager there?");
            UnifiedMenuBuilder.SetInScene(colors, "teamNames", All(scene, "MatchTeamMetadataBehaviour").Find(u => true));
            int linked = 0;
            foreach (string board in new[] { "InningScoreboardBehaviour", "BattingOrderBehaviour", "BackScreenMovieBehaviour" })
                foreach (var udon in All(scene, board))
                {
                    UnifiedMenuBuilder.SetInScene(udon, "colors", colors);
                    linked++;
                }
            var panels = new List<Image>();
            foreach (var top in scene.GetRootGameObjects())
                foreach (var canvas in top.GetComponentsInChildren<Canvas>(true))
                    if (canvas.name == NetCanvas || canvas.name == CentreCanvas)
                    {
                        if (canvas.name == CentreCanvas) NameOnTheCentre(scene, canvas.transform);
                        var name = canvas.transform.Find(Surfaces + "/" + NameSurface);
                        if (name == null) continue;
                        UploadReadiness.ApplySuperSampledUi(name.gameObject);
                        panels.Add(name.GetComponent<Image>());
                    }
            UnifiedMenuBuilder.SetInScene(colors, "homePanels", panels.ToArray());
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[VVBC] " + scene.name + ": team colors connected (" + linked + " displays, " + panels.Count + " stadium names)");
        }

        // The screen in centre field has the stadium's name in its picture, on green. A surface in the home team's
        // colour with the name of the screen behind home plate goes over it. Units of the canvas: 0.026 m.
        private static void NameOnTheCentre(Scene scene, Transform canvas)
        {
            const float width = 1734f, top = 280.2f, inset = 44f, nameWidth = 1100f;
            if (canvas.Find(Surfaces + "/" + NameSurface) != null) return;
            RawImage from = null;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var image in root.GetComponentsInChildren<RawImage>(true))
                    if (image.name == StadiumName) from = image;
            if (from == null) return;
            var size = ((RectTransform)canvas).rect.size;
            var surfaces = Rect(canvas, Surfaces, Vector2.zero, size);
            surfaces.SetAsFirstSibling();
            var middle = new Vector2(width * 0.5f - size.x * 0.5f, (size.y - top) * 0.5f - size.y * 0.5f);
            var surface = Rect(surfaces, NameSurface, middle, new Vector2(width, size.y - top)).gameObject.AddComponent<Image>();
            surface.color = ColorOf(TeamColorRules.DefaultHome, TeamColorRules.RolePanel);
            surface.raycastTarget = false;
            var ratio = from.rectTransform.rect.size;
            var name = Object.Instantiate(from.gameObject, surfaces, false);
            name.name = StadiumName;
            var place = (RectTransform)name.transform;
            place.sizeDelta = new Vector2(nameWidth, nameWidth * ratio.y / ratio.x);
            place.anchoredPosition3D = new Vector3(inset + nameWidth * 0.5f - size.x * 0.5f, middle.y, 0f);
            Undo.RegisterCreatedObjectUndo(surfaces.gameObject, "Team colors");
        }

        private static RectTransform Rect(Transform parent, string name, Vector2 at, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = size;
            rect.anchoredPosition3D = at;
            return rect;
        }

        private static List<UdonBehaviour> All(Scene scene, string program)
        {
            var found = new List<UdonBehaviour>();
            foreach (var top in scene.GetRootGameObjects())
                foreach (var u in top.GetComponentsInChildren<UdonBehaviour>(true))
                    if (u.programSource != null && u.programSource.name == program) found.Add(u);
            return found;
        }

        private static UdonBehaviour Find(GameObject root, string program)
        {
            foreach (var u in root.GetComponentsInChildren<UdonBehaviour>(true))
                if (u.programSource != null && u.programSource.name == program) return u;
            return null;
        }
    }
}
