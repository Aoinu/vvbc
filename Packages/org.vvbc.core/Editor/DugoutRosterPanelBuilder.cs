using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

namespace VVBC.Editor
{
    // Builds Runtime/Prefabs/DugoutRosterPanel.prefab (docs/development/dugout-roster-panel.md): one
    // team's field and batting order side by side for a dugout's rear wall, with the Main Menu's own
    // roster elements (UnifiedMenuBuilder), and places it in the open scene's dugouts. The prefab is
    // the same for both teams: the scene sets fixedTeam.
    internal static class DugoutRosterPanelBuilder
    {
        internal const string PrefabPath = "Packages/org.vvbc.core/Runtime/Prefabs/DugoutRosterPanel.prefab";
        private const string PanelProgram = "RosterPanelBehaviour";
        private const string SceneRoot = "DugoutRosterPanels";
        private const string TeamChip = "TeamColor";

        // ---- Layout (design units; the canvas is WidthMetres wide) ----
        private const float Pad = 40f, OrderW = 706f;
        private const float W = 2f * Pad + UnifiedMenuBuilder.RosterPanelW + UnifiedMenuBuilder.RosterColGap + OrderW;
        private const float FooterY = Pad + UnifiedMenuBuilder.RosterBodyH + 12f;
        private const float H = FooterY + UnifiedMenuBuilder.RosterFooterH + 24f;
        private const float WidthMetres = 2f;
        private const int LayerDefault = 0;

        [MenuItem("VVBC/Menu/Build Dugout Roster Panel")]
        internal static void Build()
        {
            UnifiedMenuBuilder.UseVrcUiFont();
            var root = new GameObject("DugoutRosterPanel");
            try
            {
                // On the always-active root: the panel listens while its canvas is not drawn.
                var panel = UnifiedMenuBuilder.AddUdon(root, PanelProgram, UnifiedMenuBuilder.RosterFolder);
                var screen = MenuBuilder.MakeCanvas(root.transform, "Screen", W, H, WidthMetres / W, LayerDefault);
                UnifiedMenuBuilder.Part("Atoms/Panels/Panel", screen, "Background", 0f, 0f, W, H).GetComponent<Image>().raycastTarget = true;

                var parts = new UnifiedMenuBuilder.RosterParts(1);
                float orderX = Pad + UnifiedMenuBuilder.RosterPanelW + UnifiedMenuBuilder.RosterColGap;
                UnifiedMenuBuilder.BuildRosterField(screen, "Field", Pad, Pad, panel, 0, parts);
                var order = UnifiedMenuBuilder.BuildRosterOrder(screen, "Order", orderX, Pad, OrderW, UnifiedMenuBuilder.RosterBodyH, panel, 0, parts);
                UnifiedMenuBuilder.Label(order, "Title", 16f, 8f, 420f, 40f, "@roster.order", UnifiedMenuBuilder.TextButton,
                    UnifiedMenuBuilder.AccentText).alignment = TextAlignmentOptions.MidlineLeft;
                var heading = UnifiedMenuBuilder.RosterHeading(screen, "Team", Pad, Pad, "", out var chip);
                var status = UnifiedMenuBuilder.RosterStatus(screen, Pad, FooterY, W - 2f * Pad);
                UnifiedMenuBuilder.Set(panel, "lockedBar",
                    UnifiedMenuBuilder.RosterLockedBar(screen, Pad, FooterY, W - 2f * Pad, UnifiedMenuBuilder.RosterFooterH));
                foreach (var button in screen.GetComponentsInChildren<Button>(true)) WithoutAnimator(button);

                parts.Assign(panel);
                UnifiedMenuBuilder.Set(panel, "teamHeaderTexts", new[] { heading });
                chip.name = TeamChip;
                UnifiedMenuBuilder.Set(panel, "statusText", status);
                UnifiedMenuBuilder.RosterColours(panel);
                UnifiedMenuBuilder.Set(panel, "fixedTeam", RosterRules.TeamAway);
                // Neither is drawn nor pressed until the local player is in the dugout.
                var canvas = screen.GetComponent<Canvas>();
                var collider = screen.GetComponent<BoxCollider>();
                UnifiedMenuBuilder.Set(panel, "panelCanvas", canvas);
                UnifiedMenuBuilder.Set(panel, "panelCollider", collider);
                var logic = new GameObject("Logic");
                logic.transform.SetParent(root.transform, false);
                MenuTextTable.Apply(root, logic.transform);
                MenuBuilder.TriggerUiShapeColliders(root);
                UploadReadiness.ApplySuperSampledUi(root);
                canvas.enabled = false;
                collider.enabled = false;
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally { Object.DestroyImmediate(root); }
            Debug.Log("[VVBC] built " + PrefabPath);
        }

        // vrcui's Button carries an Animator that always updates, and an Animator marks its UI changed on
        // every frame. The wall panel stays shown for long, so its buttons only tint: the state's fill,
        // or the frame of a button without one.
        private static void WithoutAnimator(Button button)
        {
            var animator = button.GetComponent<Animator>();
            if (animator != null) Object.DestroyImmediate(animator);
            var fill = button.transform.Find("Body/Fill");
            if (fill != null) button.targetGraphic = fill.GetComponent<Image>();
            button.transition = Selectable.Transition.ColorTint;
            var colors = ColorBlock.defaultColorBlock;
            colors.normalColor = colors.selectedColor = Color.white;
            colors.highlightedColor = new Color(0.72f, 0.72f, 0.72f, 1f);
            colors.pressedColor = new Color(0.5f, 0.5f, 0.5f, 1f);
            colors.disabledColor = new Color(1f, 1f, 1f, 0.45f);
            button.colors = colors;
        }

        // Places a panel on each dugout's rear wall (an existing one keeps its pose), and connects both to
        // the scene: Away on the third-base side, Home on the first-base side, as the team respawns are.
        [MenuItem("VVBC/Menu/Place Dugout Roster Panels In Open Scene")]
        internal static void PlaceInOpenScene()
        {
            var scene = EditorSceneManager.GetActiveScene();
            UdonBehaviour First(string program, System.Func<UdonBehaviour, bool> where = null) =>
                Object.FindObjectsOfType<UdonBehaviour>(true).FirstOrDefault(u => u.gameObject.scene == scene && u.programSource != null &&
                    u.programSource.name == program && (where == null || where(u)));
            var voice = First("DugoutVoiceBehaviour");
            var manager = First("RosterManagerBehaviour");
            var authority = First("ProductionMatchOperatorAuthorityBehaviour");
            var menu = First(PanelProgram, u => PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(u) != PrefabPath);
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (voice == null || manager == null || authority == null || menu == null || asset == null)
            {
                Debug.LogWarning("[VVBC] dugout roster panels need the scene's Dugout Voice, Roster Manager, match authority and Main Menu, and " + PrefabPath);
                return;
            }
            menu.publicVariables.TryGetVariableValue("teamTeleportPoints", out Transform[] points);
            voice.publicVariables.TryGetVariableValue("zones", out BoxCollider[] zones);

            var root = scene.GetRootGameObjects().FirstOrDefault(r => r.name == SceneRoot);
            if (root == null)
            {
                root = new GameObject(SceneRoot);
                Undo.RegisterCreatedObjectUndo(root, "Place dugout roster panels");
            }
            var panels = new UdonBehaviour[zones.Length];
            for (int i = 0; i < zones.Length; i++)
            {
                bool away = zones[i].transform.position.x > 0f;
                string name = away ? "Away" : "Home";
                var placed = root.transform.Find(name);
                if (placed == null)
                {
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, root.transform);
                    go.name = name;
                    Undo.RegisterCreatedObjectUndo(go, "Place dugout roster panels");
                    placed = go.transform;
                    // The field side of the zone is toward x = 0; the canvas is read from behind its forward.
                    var zone = zones[i].transform;
                    var toWall = away ? zone.right : -zone.right;
                    placed.SetPositionAndRotation(zone.position + toWall * WallDistance + Vector3.up * CentreAboveZone, Quaternion.LookRotation(toWall));
                }
                var panel = placed.GetComponent<UdonBehaviour>();
                // The scene keeps the whole variable table as one override: after a rebuild it would hold the old one.
                if (PrefabUtility.IsPartOfPrefabInstance(panel)) PrefabUtility.RevertObjectOverride(panel, InteractionMode.UserAction);
                UnifiedMenuBuilder.SetInScene(panel, "fixedTeam", away ? RosterRules.TeamAway : RosterRules.TeamHome);
                UnifiedMenuBuilder.SetInScene(panel, "manager", manager);
                UnifiedMenuBuilder.SetInScene(panel, "authority", authority);
                UnifiedMenuBuilder.SetInScene(panel, "teamTeleportPoints", points);
                UnifiedMenuBuilder.SetInScene(panel, "teleportListener", voice);
                panels[i] = panel;
            }
            UnifiedMenuBuilder.SetInScene(voice, "zonePanels", panels);
            LinkTeamColors(First(nameof(TeamColorPanelBehaviour)));
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[VVBC] " + panels.Length + " dugout roster panels connected in " + scene.name);
        }

        // The mark beside each panel's team name follows the team's colour: the menu's colours draw it (team-colors.md).
        internal static void LinkTeamColors(UdonBehaviour teamColors)
        {
            var root = teamColors != null ? teamColors.gameObject.scene.GetRootGameObjects().FirstOrDefault(r => r.name == SceneRoot) : null;
            if (root == null || !teamColors.publicVariables.TryGetVariableValue("swatches", out Image[] swatches)) return;
            // Away and Home by turns, after the menu's own.
            var chips = new[] { "Away", "Home" }.Select(team => root.transform.Find(team))
                .Select(panel => panel != null ? panel.GetComponentsInChildren<Image>(true).FirstOrDefault(i => i.name == TeamChip) : null).ToArray();
            UnifiedMenuBuilder.SetInScene(teamColors, "swatches", swatches.Where(s => s != null && !s.transform.IsChildOf(root.transform)).Concat(chips).ToArray());
        }

        // From the zone object's position (the dugout's middle, 1.15 m above its floor) to just in front
        // of the rear wall (its face is 1.68 m away), and up to the panel's centre: the panel's lower
        // edge is above the bench backs (1.1 m from the floor).
        private const float WallDistance = 1.66f, CentreAboveZone = 0.6f;
    }
}
