using System;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // Builds Runtime/Prefabs/ClubhouseLineupBoards.prefab (docs/development/clubhouse.md): the pictures of the
    // four screens on the clubhouse's column, each team's batting order and its positions on the field, and
    // connects them in the open scene. The prefab stands at the clubhouse's origin. Nothing on them is pressed.
    internal static class ClubhouseLineupBoardsBuilder
    {
        internal const string PrefabPath = "Packages/org.vvbc.core/Runtime/Prefabs/ClubhouseLineupBoards.prefab";
        private const string SceneClubhouse = "Clubhouse";
        private const string MatchFolder = "Packages/org.vvbc.core/Runtime/Match/";

        // ---- The screens of the column (metres, from the clubhouse's origin): the picture lies in the opening of the
        // bezel, above the panel's own dark face. They lean forward, towards the people under them. ----
        private const float ScreenW = 0.932f, ScreenH = 0.630f, ScreenDistance = 0.581f, ScreenY = 2.05f, ScreenLean = 9.17f;

        // ---- Layout (1 unit = 1 mm) ----
        private const float W = ScreenW * 1000f, H = ScreenH * 1000f, HeaderH = 74f, Side = 24f;
        private const float RowsY = HeaderH + 4f, RowH = (H - RowsY - 6f) / (RosterRules.OrderCount + 1);

        private static readonly Color Background = new Color(10f / 255f, 19f / 255f, 27f / 255f);
        private static readonly Color Row = new Color(16f / 255f, 30f / 255f, 41f / 255f);
        private static readonly Color RowAlternate = new Color(23f / 255f, 41f / 255f, 54f / 255f);
        private static readonly Color Line = new Color(54f / 255f, 79f / 255f, 94f / 255f);
        private static readonly Color Quiet = new Color(175f / 255f, 193f / 255f, 205f / 255f);

        // Where each role's name stands on the field picture (RosterFieldImage: degrees from centre field, fraction of
        // the fence radius): as in the menu, moved apart for the wider and lower labels here.
        private static readonly Vector2[] Spots =
        {
            new Vector2(0f, 0.26f), new Vector2(0f, 0f), new Vector2(45f, 0.56f), new Vector2(20f, 0.68f), new Vector2(-45f, 0.56f),
            new Vector2(-20f, 0.68f), new Vector2(-34f, 0.93f), new Vector2(0f, 0.90f), new Vector2(34f, 0.93f), new Vector2(90f, 0.55f),
        };

        [MenuItem("VVBC/Clubhouse/Build Lineup Boards")]
        internal static void Build()
        {
            UnifiedMenuBuilder.UseVrcUiFont();
            var root = new GameObject("ClubhouseLineupBoards");
            try
            {
                // Entering, one looks towards -X and -Z: Home's two boards face that way, Away's the other.
                BuildOrder(Board(root.transform, "Home Order", 90f), BattingOrderTeam.Home);
                BuildField(Board(root.transform, "Home Positions", 0f), BattingOrderTeam.Home);
                BuildOrder(Board(root.transform, "Away Order", 270f), BattingOrderTeam.Away);
                BuildField(Board(root.transform, "Away Positions", 180f), BattingOrderTeam.Away);
                UploadReadiness.ApplySuperSampledUi(root);
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally { Object.DestroyImmediate(root); }
            Debug.Log("[VVBC] built " + PrefabPath);
        }

        // A canvas on the screen that faces `yaw` (0 = +Z, 90 = +X). A canvas is read from behind its forward.
        private static RectTransform Board(Transform root, string name, float yaw)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(root, false);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            go.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 2f;
            var rect = (RectTransform)go.transform;
            rect.sizeDelta = new Vector2(W, H);
            rect.localScale = Vector3.one * 0.001f;
            rect.localPosition = Quaternion.Euler(0f, yaw, 0f) * new Vector3(0f, ScreenY, ScreenDistance);
            rect.localRotation = Quaternion.Euler(-ScreenLean, yaw + 180f, 0f);
            Fill(rect, "Background", 0f, 0f, W, H, Background);
            return rect;
        }

        private static void Header(RectTransform board, string kind, BattingOrderTeam team, out Image header, out Image mark, out TextMeshProUGUI title, out Image line)
        {
            header = Fill(board, "Header", 0f, 0f, W, HeaderH, Row);
            mark = Fill(board, "TeamColor", Side, 15f, 12f, HeaderH - 30f, Quiet);
            string side = team == BattingOrderTeam.Home ? "HOME" : "AWAY";
            title = Text(board, "TeamName", Side + 28f, 0f, 480f, HeaderH, side, 46f, UnifiedMenuBuilder.TextColor, TextAlignmentOptions.MidlineLeft);
            Text(board, "Kind", W - Side - 370f, 0f, 370f, HeaderH, side + "  " + kind, 30f, UnifiedMenuBuilder.AccentText, TextAlignmentOptions.MidlineRight);
            line = Fill(board, "HeaderLine", 0f, HeaderH, W, 3f, Line);
        }

        // Nine rows and the pitcher's, on the stadium's order display (BattingOrderBehaviour). Without the match it
        // shows the registration alone: no batter is lit and no pitches are counted.
        private static void BuildOrder(RectTransform board, BattingOrderTeam team)
        {
            Header(board, "BATTING ORDER", team, out var header, out var mark, out var title, out var line);
            const float numberW = 70f, positionW = 100f, nameSize = 38f;
            int rows = RosterRules.OrderCount;
            var backgrounds = new Image[rows];
            var numbers = new TextMeshProUGUI[rows + 1];
            var positions = new TextMeshProUGUI[rows + 1];
            var names = new TextMeshProUGUI[rows + 1];
            Image pitcher = null;
            for (int row = 0; row <= rows; row++)
            {
                bool p = row == rows;
                float y = RowsY + row * RowH, nameX = Side + numberW + positionW + 16f;
                var back = Fill(board, p ? "PitcherRow" : "Row" + (row + 1), 0f, y, W, RowH - 2f, row % 2 == 0 ? Row : RowAlternate);
                if (p) pitcher = back; else backgrounds[row] = back;
                numbers[row] = Text(board, "Number" + (row + 1), Side, y, numberW, RowH, p ? "" : (row + 1).ToString(), nameSize, UnifiedMenuBuilder.AccentText, TextAlignmentOptions.Center);
                positions[row] = Text(board, "Position" + (row + 1), Side + numberW, y, positionW, RowH, p ? "P" : "", nameSize, Quiet, TextAlignmentOptions.Center);
                names[row] = Text(board, "Player" + (row + 1), nameX, y, W - nameX - Side, RowH, "", nameSize, UnifiedMenuBuilder.TextColor, TextAlignmentOptions.MidlineLeft);
            }
            var udon = UnifiedMenuBuilder.AddUdon(board.gameObject, nameof(BattingOrderBehaviour), MatchFolder);
            void Set(string symbol, object value) => UnifiedMenuBuilder.Set(udon, symbol, value);
            Set("team", (int)team);
            Set("headerBackground", header);
            Set("headerLine", line);
            Set("teamLabel", title);
            Set("teamMark", mark);
            Set("rowBackgrounds", backgrounds);
            Set("indicators", new Image[rows]);          // none: no row is ever lit here
            Set("orderNumbers", numbers.Take(rows).ToArray());
            Set("playerNames", names.Take(rows).ToArray());
            Set("positions", positions.Take(rows).ToArray());
            Set("pitcherBackground", pitcher);
            Set("pitcherLabel", positions[rows]);
            Set("pitcherName", names[rows]);
            Set("numberColor", UnifiedMenuBuilder.AccentText);
            Set("pitcherTextColor", Quiet);
            Set("teamFontSize", 46f);
            Set("numberFontSize", nameSize);
            Set("playerFontSize", nameSize);
            Set("positionFontSize", nameSize);
        }

        private static void BuildField(RectTransform board, BattingOrderTeam team)
        {
            Header(board, "POSITIONS", team, out _, out var mark, out var title, out _);
            const float top = HeaderH + 5f, plateW = 212f, plateH = 48f, tagW = 54f;
            float h = H - top - 4f, w = h * UnifiedMenuBuilder.RosterImageW / UnifiedMenuBuilder.RosterImageH, left = (W - w) / 2f;
            var field = Fill(board, "Field", left, top, w, h, Color.white);
            field.sprite = UnifiedMenuBuilder.RosterField();
            var plates = new Image[RosterRules.RoleCount];
            var names = new TextMeshProUGUI[RosterRules.RoleCount];
            for (int role = 0; role < RosterRules.RoleCount; role++)
            {
                var at = RosterFieldImage.ToImage(Spots[role].x, Spots[role].y, w, h);
                float x = left + at.x - plateW / 2f, y = top + at.y - plateH / 2f;
                string name = RosterRules.RoleName(role);
                plates[role] = Fill(board, "Plate" + name, x, y, plateW, plateH, RowAlternate);
                Fill(board, "Tag" + name, x, y, tagW, plateH, Background);
                Text(board, "Role" + name, x, y, tagW, plateH, name, 28f, UnifiedMenuBuilder.AccentText, TextAlignmentOptions.Center);
                names[role] = Text(board, "Player" + name, x + tagW + 6f, y, plateW - tagW - 12f, plateH, "", 30f, UnifiedMenuBuilder.TextColor, TextAlignmentOptions.Center);
            }
            var udon = UnifiedMenuBuilder.AddUdon(board.gameObject, nameof(FieldingBoardBehaviour), MatchFolder);
            UnifiedMenuBuilder.Set(udon, "team", (int)team);
            UnifiedMenuBuilder.Set(udon, "teamLabel", title);
            UnifiedMenuBuilder.Set(udon, "teamMark", mark);
            UnifiedMenuBuilder.Set(udon, "plates", plates);
            UnifiedMenuBuilder.Set(udon, "playerNames", names);
        }

        private static Image Fill(Transform parent, string name, float x, float y, float w, float h, Color color)
        {
            var image = UnifiedMenuBuilder.Area(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static TextMeshProUGUI Text(Transform parent, string name, float x, float y, float w, float h, string text, float size, Color color, TextAlignmentOptions alignment)
        {
            var label = UnifiedMenuBuilder.Label(parent, name, x, y, w, h, text, size, color);
            label.alignment = alignment;
            UnifiedMenuBuilder.AutoSize(label);
            return label;
        }

        // Stands the boards in the scene's clubhouse and connects them to the match's roster, names and colours.
        [MenuItem("VVBC/Clubhouse/Place Lineup Boards In Open Scene")]
        internal static void PlaceInOpenScene()
        {
            var scene = EditorSceneManager.GetActiveScene();
            UdonBehaviour First(string program) => Object.FindObjectsOfType<UdonBehaviour>(true)
                .FirstOrDefault(u => u.gameObject.scene == scene && u.programSource != null && u.programSource.name == program);
            var house = scene.GetRootGameObjects().FirstOrDefault(r => r.name == SceneClubhouse);
            var roster = First(nameof(RosterManagerBehaviour));
            var names = First(nameof(MatchTeamMetadataBehaviour));
            var colors = First(nameof(StadiumColorsBehaviour));
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (house == null || roster == null || names == null || colors == null || asset == null)
                throw new InvalidOperationException("the lineup boards need the scene's " + SceneClubhouse + ", roster, team names and team colours, and " + PrefabPath);
            var placed = house.transform.Find(asset.name);
            if (placed == null)
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, house.transform);
                Undo.RegisterCreatedObjectUndo(go, "Place lineup boards");
                placed = go.transform;
            }
            foreach (var board in placed.GetComponentsInChildren<UdonBehaviour>(true))
            {
                // The scene keeps the whole variable table as one override: after a rebuild it would hold the old one.
                if (PrefabUtility.IsPartOfPrefabInstance(board)) PrefabUtility.RevertObjectOverride(board, InteractionMode.UserAction);
                UnifiedMenuBuilder.SetInScene(board, "roster", roster);
                UnifiedMenuBuilder.SetInScene(board, "teamNames", names);
                UnifiedMenuBuilder.SetInScene(board, "colors", colors);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[VVBC] lineup boards connected in " + scene.name);
        }
    }
}
