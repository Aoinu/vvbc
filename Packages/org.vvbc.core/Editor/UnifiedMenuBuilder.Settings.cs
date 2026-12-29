using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

namespace VVBC.Editor
{
    // The Settings category: Language, Ball, Sound, Stadium, Display, FPS (docs/development/menu.md).
    internal static partial class UnifiedMenuBuilder
    {
        // A list of choices with a check mark on the chosen one.
        private static Toggle[] Choices(RectTransform page, string name, float x, ref float y, float w, UdonBehaviour target, string eventName, params string[] texts)
        {
            var card = Card.At(page, name, x, y, w);
            var group = Group(card.Root);
            var toggles = texts.Select((text, i) => CheckRow(card, "Choice" + (i + 1), text, group, target, eventName, i == 0, out _)).ToArray();
            y = card.End();
            return toggles;
        }

        private static GameObject BuildLanguagePage(RectTransform host, UdonBehaviour language)
        {
            var page = Page(host, "LanguagePage");
            float y = 0f;
            // MenuLanguageBehaviour's choices, in its order.
            Set(language, "choiceToggles", Choices(page, "Languages", 0f, ref y, InnerW, language, "_ChoiceToggled",
                "@language.auto", "@language.japanese", "@language.english", "@language.korean"));
            return page.gameObject;
        }

        // GloveDisplaySettingsBehaviour.SettingsName: found by name by every glove and AI body.
        internal const string GloveDisplaySettingsName = "VVBCGloveDisplay";
        // CrowdBehaviour.SettingsName: found by name by the crowd.
        internal const string SoundSettingsName = "VVBCSoundSettings";

        private const string BallUnlitMaterialPath = "Packages/org.vvbc.core/Runtime/Materials/MT_BallUnlit.mat";
        // BallVisibilitySettingsBehaviour.MinEnlargeDistance / MaxDistance / Min- and MaxOutlineWidth (the slider ranges).
        private const float BallVisibilityMinEnlargeDistance = 5f, BallVisibilityMaxDistance = 60f;
        private const float BallVisibilityMinOutlineWidth = 0.01f, BallVisibilityMaxOutlineWidth = 0.2f;

        // The local player's visibility settings (docs/development/ball-visibility.md).
        private static GameObject BuildBallVisibilityPage(RectTransform host, UdonBehaviour visibility)
        {
            var page = Page(host, "BallVisibilityPage");
            const float switchH = 84f, sliderH = 72f, indent = 40f, labelW = 400f;
            var card = Card.At(page, "Ball", 0f, 0f, InnerW);
            void Switch(string name, string symbol, string eventName) =>
                Set(visibility, symbol, SwitchRow(card, name, "@ball." + name.Substring(0, 1).ToLowerInvariant() + name.Substring(1), visibility, eventName, switchH));
            void Distance(string name, string text, float low, float high, bool whole, string symbol, string eventName)
            {
                Set(visibility, symbol + "Slider", SliderRow(card, name, text, low, high, whole, visibility, eventName, out var value, labelW, sliderH, indent));
                Set(visibility, symbol + "Text", value);
            }
            Switch("Path", "pathToggle", "_PathToggled");
            Switch("Enlarge", "enlargeToggle", "_EnlargeToggled");
            Distance("EnlargeDistance", "@ball.distance", BallVisibilityMinEnlargeDistance, BallVisibilityMaxDistance, true, "enlargeDistance", "_EnlargeDistanceChanged");
            Switch("Marker", "markerToggle", "_MarkerToggled");
            Distance("MarkerDistance", "@ball.distance", 0f, BallVisibilityMaxDistance, true, "markerDistance", "_MarkerDistanceChanged");
            Switch("Outline", "outlineToggle", "_OutlineToggled");
            Distance("OutlineDistance", "@ball.distance", 0f, BallVisibilityMaxDistance, true, "outlineDistance", "_OutlineDistanceChanged");
            Distance("OutlineWidth", "@ball.width", BallVisibilityMinOutlineWidth, BallVisibilityMaxOutlineWidth, false, "outlineWidth", "_OutlineWidthChanged");
            Switch("Unlit", "unlitToggle", "_UnlitToggled");
            Switch("ZoneBorder", "zoneBorderToggle", "_ZoneBorderToggled");
            card.End();
            var unlitMaterial = AssetDatabase.LoadAssetAtPath<Material>(BallUnlitMaterialPath);
            if (unlitMaterial == null) Debug.LogWarning("[VVBC] menu: no " + BallUnlitMaterialPath + " for the unlit ball");
            Set(visibility, "unlitBallMaterial", unlitMaterial);
            return page.gameObject;
        }

        // The crowd volumes, 0-100 % (docs/development/crowd-audio.md#personal-volume).
        private static GameObject BuildSoundPage(RectTransform host, UdonBehaviour sound)
        {
            var page = Page(host, "SoundPage");
            var card = Card.At(page, "Volumes", 0f, 0f, InnerW);
            foreach (var (name, symbol) in new[] { ("Ambient", "ambient"), ("Reactions", "reactions"), ("Organ", "organ") })
            {
                Set(sound, symbol + "Slider", SliderRow(card, name, "@sound." + symbol, 0f, 100f, true, sound, "_" + name + "Changed", out var value, 400f, 112f));
                Set(sound, symbol + "Text", value);
            }
            card.End();
            return page.gameObject;
        }

        // How this client draws the ballpark (StadiumSettingsBehaviour).
        private static GameObject BuildStadiumPage(RectTransform host, UdonBehaviour stadium)
        {
            var page = Page(host, "StadiumPage");
            float y = Heading(page, "ModelHeading", 0f, 0f, InnerW, "@stadium.model");
            Set(stadium, "modelToggles", Choices(page, "Models", 0f, ref y, InnerW, stadium, "_ModelToggled", "@stadium.high", "@stadium.light"));
            y = Heading(page, "CrowdHeading", 0f, y, InnerW, "@stadium.crowd");
            Set(stadium, "crowdToggles", Choices(page, "Crowds", 0f, ref y, InnerW, stadium, "_CrowdToggled", "@stadium.moving", "@stadium.still", "@stadium.none"));
            return page.gameObject;
        }

        // What this client draws of the gloves, the calls and the batting results (switch on = shown).
        private static GameObject BuildDisplayPage(RectTransform host, UdonBehaviour gloves, UdonBehaviour battingPanel, UdonBehaviour fielding)
        {
            var page = Page(host, "DisplayPage");
            float y = Heading(page, "GloveHeading", 0f, 0f, InnerW, "@display.gloves");
            var card = Card.At(page, "Gloves", 0f, y, InnerW);
            Set(gloves, "ownToggle", SwitchRow(card, "Own", "@display.ownGlove", gloves, "_OwnToggled"));
            Set(gloves, "othersToggle", SwitchRow(card, "Others", "@display.otherGloves", gloves, "_OthersToggled"));
            Set(gloves, "customSkinsToggle", SwitchRow(card, "CustomSkins", "@display.otherPictures", gloves, "_CustomSkinsToggled"));
            y = Heading(page, "BattingHeading", 0f, card.End(), InnerW, "@display.batting");
            card = Card.At(page, "Batting", 0f, y, InnerW);
            Set(battingPanel, "panelToggle", SwitchRow(card, "ResultPanel", "@display.besideBox", battingPanel, "_PanelToggled"));
            Set(battingPanel, "missToggle", SwitchRow(card, "ShowOnMiss", "@display.misses", battingPanel, "_MissToggled"));
            y = Heading(page, "CallHeading", 0f, card.End(), InnerW, "@display.calls");
            card = Card.At(page, "Calls", 0f, y, InnerW);
            Set(fielding, "barrierToggle", SwitchRow(card, "Barrier", "@display.barrier", fielding, "_BarrierToggled"));
            card.End();
            return page.gameObject;
        }

        // This client's graph (a shader over a Custom Render Texture) and every player's row
        // (docs/development/fps-page.md).
        private static GameObject BuildFpsPage(RectTransform host, UdonBehaviour view, UdonBehaviour navigation)
        {
            var page = Page(host, "FpsPage");
            const float leftW = 760f, gap = 24f, graphX = 92f, graphY = 78f, graphH = 330f, bottomH = 120f;
            var history = PlayerFpsBuilder.History();
            float seconds = history.material.GetFloat("_Seconds"), top = history.material.GetFloat("_MaxFps");
            var own = Card.At(page, "Own", 0f, 0f, leftW);
            own.Row("Graph", 480f);
            Text(own.Root, "GraphTitle", RowPad, 8f, 400f, 56f, "@fps.own", TextRow, TextColor);
            float graphW = leftW - graphX - RowPad;
            var graphRect = Area(own.Root, "GraphPicture", graphX, graphY, graphW, graphH);
            var graph = graphRect.gameObject.AddComponent<RawImage>();
            graph.texture = history;
            graph.material = PlayerFpsBuilder.GraphMaterial();
            graph.color = AccentColor;
            graph.raycastTarget = false;
            int gridRows = Mathf.RoundToInt(graph.material.GetFloat("_GridLines"));
            for (int i = 0; i <= gridRows; i++)
                Text(own.Root, "Rate" + i, 8f, graphY + graphH * (1f - i / (float)gridRows) - 16f, graphX - 20f, 32f,
                    Mathf.RoundToInt(top * i / gridRows).ToString(), TextMin, SubText, TextAlignmentOptions.MidlineRight);
            Text(own.Root, "Oldest", graphX, graphY + graphH + 14f, 300f, 36f, "−" + seconds + " s", TextMin, SubText);
            Text(own.Root, "Newest", graphX + graphW - 300f, graphY + graphH + 14f, 300f, 36f, "@fps.now", TextMin, SubText, TextAlignmentOptions.MidlineRight);
            PressRow(own, "ToStadium", "@fps.toStadium", navigation, "_SelectStadium");
            own.End();

            // Every player: name, platform, average, lowest.
            const float listX = leftW + gap, headH = 64f, rowH = 72f;
            float listW = InnerW - listX, listH = InnerH - bottomH;
            var list = Card.At(page, "Players", listX, 0f, listW);
            list.Row("Head", headH);
            list.End(listH);
            float rowW = listW - ScrollbarGap - ScrollbarW - 12f;
            float lowestX = rowW - 24f - 110f, averageX = lowestX - 120f, platformX = averageX - 180f;
            Text(list.Root, "NameHeading", RowPad, 0f, platformX - RowPad, headH, "@fps.name", TextSub, SubText);
            Text(list.Root, "PlatformHeading", platformX, 0f, 170f, headH, "@fps.platform", TextSub, SubText);
            Text(list.Root, "AverageHeading", averageX, 0f, 110f, headH, "@fps.average", TextSub, SubText, TextAlignmentOptions.MidlineRight);
            Text(list.Root, "LowestHeading", lowestX, 0f, 110f, headH, "@fps.lowest", TextSub, SubText, TextAlignmentOptions.MidlineRight);
            var content = ScrollArea(list.Root, "List", 0f, headH, listW - 12f, listH - headH - 12f, PlayerCardCount * rowH, out _);
            var rows = new GameObject[PlayerCardCount];
            var names = new TextMeshProUGUI[PlayerCardCount];
            var platforms = new TextMeshProUGUI[PlayerCardCount];
            var averages = new TextMeshProUGUI[PlayerCardCount];
            var lowests = new TextMeshProUGUI[PlayerCardCount];
            for (int r = 0; r < PlayerCardCount; r++)
            {
                var row = Area(content, "Player" + (r + 1), 0f, r * rowH, rowW, rowH);
                // The full row height: the fallback fonts that draw Japanese names have taller lines.
                names[r] = Text(row, "Name", RowPad, 0f, platformX - RowPad - 12f, rowH, "", TextButton, TextColor);
                platforms[r] = Text(row, "Platform", platformX, 0f, 170f, rowH, "", TextSub, SubText);
                averages[r] = Text(row, "Average", averageX, 0f, 110f, rowH, "", TextButton, TextColor, TextAlignmentOptions.MidlineRight);
                lowests[r] = Text(row, "Lowest", lowestX, 0f, 110f, rowH, "", TextButton, TextColor, TextAlignmentOptions.MidlineRight);
                rows[r] = row.gameObject;
                row.gameObject.SetActive(false);
            }
            Set(view, "rows", rows);
            Set(view, "rowNames", names);
            Set(view, "rowPlatforms", platforms);
            Set(view, "rowAverages", averages);
            Set(view, "rowLowests", lowests);
            Set(view, "listContent", content);
            Set(view, "rowPitch", rowH);

            var about = Card.At(page, "About", 0f, InnerH - RowH, InnerW);
            PressRow(about, "ToRecord", "@record.title", navigation, "_SelectRecord");
            about.End();
            return page.gameObject;
        }

        // The notice that play data may be sent (docs/development/play-record.md); the umpire's button
        // is on the match settings.
        private static GameObject BuildRecordPage(RectTransform host, UdonBehaviour navigation)
        {
            var page = Page(host, "RecordPage");
            float y = BackTitle(page, "@record.title", navigation, "_Back", out _);
            var card = Card.At(page, "Notice", 0f, y, InnerW);
            card.Row("Text", 200f);
            Paragraph(card.Root, "Body", 40f, 32f, InnerW - 80f, 136f, "@record.notice", TextRow, TextColor);
            card.End();
            return page.gameObject;
        }
    }
}
