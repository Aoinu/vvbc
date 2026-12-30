using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

namespace VVBC.Editor
{
    // The Home page (docs/development/menu.md, "Home"): large and small cards on twelve columns, in
    // three layouts: practice mode, match mode, and registered for the match.
    internal static partial class UnifiedMenuBuilder
    {
        private const float HomeY = 112f, HomeH = 983f, HomeSmallH = 130f;
        private const float ColumnW = (InnerW - 11f * CardGap) / 12f;

        private static float ColumnX(int column) { return (column - 1) * (ColumnW + CardGap); }
        private static float SpanW(int columns) { return columns * ColumnW + (columns - 1) * CardGap; }

        private sealed class HomeCard
        {
            internal RectTransform Root;
            internal Image Fill, Frame, Icon;
            internal TextMeshProUGUI Title, Value;
            internal float ValueX, ValueY, ValueH;
        }

        // A card that is one button: its icon and title at the bottom left, a value below them
        // (`valueSize` 0 = none) and the icon again, large and faint, in the bottom right corner.
        private static HomeCard BigCard(Transform parent, string name, int column, int span, float y, float h, string title, string icon,
            float titleSize, float iconSize, float mark, float valueSize, bool main, UdonBehaviour navigation, string eventName)
        {
            const float left = 34f, bottom = 28f, radius = 24f;
            float w = SpanW(span);
            var card = new HomeCard { Root = Area(parent, name, ColumnX(column), y, w, h) };
            card.Frame = Box(card.Root, "Frame", 0f, 0f, w, h, main ? AccentColor : LineColor, radius);
            card.Fill = Box(card.Root, "Fill", 2f, 2f, w - 4f, h - 4f, main ? MainCard : CardColor, radius - 2f);
            if (mark > 0f)
            {
                card.Fill.gameObject.AddComponent<Mask>();
                var faint = IconImage(card.Fill.transform, "Mark", w - 2f - mark + mark / 9f, h - 2f - mark + mark / 7f, mark, icon);
                faint.color = Color.Lerp(card.Fill.color, Color.white, 0.13f);
            }
            float valueH = valueSize > 0f ? Mathf.Round(valueSize * 1.35f) : 0f;
            float titleH = Mathf.Round(titleSize * 1.3f);
            float titleY = h - bottom - valueH - (valueSize > 0f ? 8f : 0f) - titleH;
            card.Icon = IconImage(card.Root, "Icon", left, titleY + (titleH - iconSize) / 2f, iconSize, icon);
            card.Icon.color = main ? Color.white : AccentColor;
            float titleX = left + iconSize + 24f;
            card.Title = Text(card.Root, "Title", titleX, titleY, w - titleX - left, titleH, title, titleSize, Color.white);
            card.ValueX = left;
            card.ValueY = h - bottom - valueH;
            card.ValueH = valueH;
            if (valueSize > 0f) card.Value = Text(card.Root, "Value", left, card.ValueY, w - 2f * left, valueH, "", valueSize, main ? TextColor : SubText);
            var button = card.Root.gameObject.AddComponent<Button>();
            Veil(button, w, h, radius, Ground);
            OnClick(button, navigation, eventName);
            return card;
        }

        private static readonly Color MainCard = Hex("#11515C");

        // A low card: its icon and title at the left, a value at the right.
        private static HomeCard SmallCard(Transform parent, string name, int column, int span, string title, string icon,
            UdonBehaviour navigation, string eventName, bool value)
        {
            const float pad = 28f, side = 44f, radius = 20f, y = HomeH - HomeSmallH;
            float w = SpanW(span);
            var card = new HomeCard { Root = Area(parent, name, ColumnX(column), y, w, HomeSmallH) };
            card.Frame = Box(card.Root, "Frame", 0f, 0f, w, HomeSmallH, LineColor, radius);
            card.Fill = Box(card.Root, "Fill", 2f, 2f, w - 4f, HomeSmallH - 4f, CardColor, radius - 2f);
            card.Icon = IconImage(card.Root, "Icon", pad, (HomeSmallH - side) / 2f, side, icon);
            card.Icon.color = AccentColor;
            const float titleX = pad + side + 20f, valueW = 150f;
            float nameW = w - titleX - pad - (value ? valueW + 8f : 0f);
            card.Title = Text(card.Root, "Title", titleX, 0f, nameW, HomeSmallH, title, TextRow, TextColor);
            if (value) card.Value = Text(card.Root, "Value", w - pad - valueW, 0f, valueW, HomeSmallH, "", TextButton, SubText, TextAlignmentOptions.MidlineRight);
            var button = card.Root.gameObject.AddComponent<Button>();
            Veil(button, w, HomeSmallH, radius, Ground);
            OnClick(button, navigation, eventName);
            return card;
        }

        // The roster page's field, small, with a dot per position (HomePageBehaviour.dots).
        private static void FieldPicture(RectTransform card, string name, float x, float y, float scale, List<Image> dots)
        {
            const float dot = 24f, line = 3f;
            float w = RosterImageW * scale, h = RosterImageH * scale;
            var field = Area(card, name, x, y, w, h);
            var image = field.gameObject.AddComponent<Image>();
            image.sprite = RosterField();
            image.raycastTarget = false;
            for (int role = 0; role < HomePageBehaviour.FieldRoles; role++)
            {
                var at = RosterFieldImage.ToImage(RoleSpots[role].x, RoleSpots[role].y, w, h);
                var edge = Box(field, RoleNames[role], at.x - dot / 2f, at.y - dot / 2f, dot, dot, Ground, dot / 2f);
                dots.Add(Box(edge.transform, "Dot", line, line, dot - 2f * line, dot - 2f * line, Color.white, dot / 2f - line));
            }
        }

        private static GameObject BuildHomePage(RectTransform host, UdonBehaviour view, UdonBehaviour navigation, List<TextMeshProUGUI> placeTexts)
        {
            // Without tabs the page starts higher than the others.
            var root = Area(host, "HomePage", 0f, HomeY - PageY, ContentW, H - HomeY);
            var page = Area(root, "Content", PadX, 0f, InnerW, HomeH);
            string batting = MenuIconFolder + "CategoryPractice.svg", pitching = MenuIconFolder + "CategoryPitch.svg", fielding = MenuIconFolder + "CatchRadius.svg";
            string match = MenuIconFolder + "CategoryMatch.svg", umpire = Icons + "Shield.svg", perk = MenuIconFolder + "CategoryPerks.svg";
            string pitches = MenuIconFolder + "PitchRepertoire.svg", bat = MenuIconFolder + "Bat.svg", glove = MenuIconFolder + "Glove.svg";
            const float lowY = HomeH - HomeSmallH;
            var layouts = new GameObject[3];
            var dots = new List<Image>();
            var open = new List<TextMeshProUGUI>();
            var umpires = new List<TextMeshProUGUI>();
            var counts = new List<TextMeshProUGUI>();
            var costs = new List<TextMeshProUGUI>();

            RectTransform Layout(int index, string name)
            {
                var layout = Area(page, name, 0f, 0f, InnerW, HomeH);
                layouts[index] = layout.gameObject;
                layout.gameObject.SetActive(index == HomePageBehaviour.LayoutPractice);
                return layout;
            }
            void Prepare(RectTransform layout)
            {
                counts.Add(SmallCard(layout, "Pitches", 1, 3, "@home.pitches", pitches, navigation, "_SelectPitchTypes", true).Value);
                costs.Add(SmallCard(layout, "Perks", 4, 3, "@page.perks", perk, navigation, "_SelectPerks", true).Value);
                SmallCard(layout, "Bat", 7, 3, "@home.bat", bat, navigation, "_SelectBat", false);
                SmallCard(layout, "Glove", 10, 3, "@home.glove", glove, navigation, "_SelectGlove", false);
            }

            // Practice mode.
            var at = Layout(HomePageBehaviour.LayoutPractice, "Practice");
            float rowH = (HomeH - 250f - HomeSmallH - 3f * CardGap) / 2f, y3 = lowY - CardGap - 250f;
            placeTexts.Add(BigCard(at, "Batting", 1, 7, 0f, 2f * rowH + CardGap, "@page.batting", batting, 72f, 96f, 560f, 34f, true, navigation, "_SelectBatting").Value);
            BigCard(at, "Pitching", 8, 5, 0f, rowH, "@page.pitching", pitching, 52f, 72f, 300f, 0f, true, navigation, "_SelectPitching");
            BigCard(at, "Fielding", 8, 5, rowH + CardGap, rowH, "@page.fielding", fielding, 52f, 72f, 300f, 0f, true, navigation, "_SelectKnock");
            var card = BigCard(at, "Join", 1, 8, y3, 250f, "@home.join", match, 44f, 60f, 0f, 30f, false, navigation, "_SelectRoster");
            open.Add(card.Value);
            float pictureX = SpanW(8) - 30f - 520f;
            for (int team = 0; team < 2; team++) FieldPicture(card.Root, team == 0 ? "Away" : "Home", pictureX + team * 268f, 12f, 0.302f, dots);
            umpires.Add(BigCard(at, "Umpire", 9, 4, y3, 250f, "@home.umpire", umpire, 44f, 60f, 230f, 28f, false, navigation, "_SelectUmpire").Value);
            Prepare(at);

            // Match mode, without a place in it.
            at = Layout(HomePageBehaviour.LayoutMatch, "Match");
            rowH = (HomeH - 210f - HomeSmallH - 3f * CardGap) / 2f;
            y3 = lowY - CardGap - 210f;
            card = BigCard(at, "Join", 1, 8, 0f, 2f * rowH + CardGap, "@home.join", match, 72f, 96f, 0f, 34f, true, navigation, "_SelectRoster");
            open.Add(card.Value);
            for (int team = 0; team < 2; team++)
            {
                FieldPicture(card.Root, team == 0 ? "Away" : "Home", 34f + team * 520f, 26f, 0.54f, dots);
                Text(card.Root, team == 0 ? "AwayName" : "HomeName", 34f + team * 520f, 22f, 130f, 40f, team == 0 ? "Away" : "Home", TextButton, TextColor);
            }
            Set(view, "joinFill", card.Fill);
            Set(view, "joinFrame", card.Frame);
            Set(view, "joinIcon", card.Icon);
            Set(view, "joinTitle", card.Title);
            var locked = Area(card.Root, "Locked", card.ValueX, card.ValueY, SpanW(8) - 2f * card.ValueX, card.ValueH);
            IconImage(locked, "Icon", 0f, (card.ValueH - 34f) / 2f, 34f, LockIcon).color = AccentText;
            Text(locked, "Text", 48f, 0f, SpanW(8) - 2f * card.ValueX - 48f, card.ValueH, "@home.locked", 34f, AccentText);
            locked.gameObject.SetActive(false);
            Set(view, "joinLocked", locked.gameObject);
            umpires.Add(BigCard(at, "Umpire", 9, 4, 0f, rowH, "@home.umpire", umpire, 52f, 72f, 280f, 30f, false, navigation, "_SelectUmpire").Value);
            BigCard(at, "Players", 9, 4, rowH + CardGap, rowH, "@page.perkPlayers", perk, 48f, 66f, 200f, 0f, false, navigation, "_SelectPerkPlayers");
            placeTexts.Add(BigCard(at, "Batting", 1, 4, y3, 210f, "@page.batting", batting, 44f, 60f, 190f, 28f, false, navigation, "_SelectBatting").Value);
            placeTexts.Add(BigCard(at, "Pitching", 5, 4, y3, 210f, "@page.pitching", pitching, 44f, 60f, 190f, 28f, false, navigation, "_SelectPitching").Value);
            card = BigCard(at, "Fielding", 9, 4, y3, 210f, "@page.fielding", fielding, 44f, 60f, 190f, 28f, false, navigation, "_SelectKnock");
            card.Value.text = "@home.practiceOnly";
            card.Root.GetComponent<Button>().interactable = false;
            Prepare(at);

            // Registered: the player's own place, and what they bring to it.
            at = Layout(HomePageBehaviour.LayoutReady, "Ready");
            card = BigCard(at, "Place", 1, 7, 0f, 2f * rowH + CardGap, "", match, 72f, 96f, 0f, 0f, true, navigation, "_SelectRoster");
            Set(view, "placeText", card.Title);
            FieldPicture(card.Root, "Field", SpanW(7) - 30f - RosterImageW * 0.56f, 26f, 0.56f, dots);
            Set(view, "perkStateText", BigCard(at, "Perks", 8, 5, 0f, rowH, "@page.perks", perk, 52f, 72f, 280f, 30f, false, navigation, "_SelectPerks").Value);
            Set(view, "pitchListText", BigCard(at, "Pitches", 8, 5, rowH + CardGap, rowH, "@home.pitches", pitches, 52f, 72f, 280f, 30f, false, navigation, "_SelectPitchTypes").Value);
            Set(view, "gloveText", BigCard(at, "Glove", 1, 4, y3, 210f, "@home.glove", glove, 44f, 60f, 190f, 28f, false, navigation, "_SelectGlove").Value);
            BigCard(at, "Bat", 5, 4, y3, 210f, "@home.bat", bat, 44f, 60f, 190f, 28f, false, navigation, "_SelectBat").Value.text = "@bat.standard";
            umpires.Add(BigCard(at, "Umpire", 9, 4, y3, 210f, "@home.umpire", umpire, 44f, 60f, 190f, 28f, false, navigation, "_SelectUmpire").Value);
            placeTexts.Add(SmallCard(at, "Batting", 1, 4, "@page.batting", batting, navigation, "_SelectBatting", true).Value);
            placeTexts.Add(SmallCard(at, "Pitching", 5, 4, "@page.pitching", pitching, navigation, "_SelectPitching", true).Value);
            SmallCard(at, "Players", 9, 4, "@page.perkPlayers", perk, navigation, "_SelectPerkPlayers", false);

            // The pictures and the lock were added over the buttons' own veils: put those on top again.
            foreach (var button in page.GetComponentsInChildren<Button>(true)) button.targetGraphic.transform.SetAsLastSibling();
            Set(view, "layouts", layouts);
            Set(view, "openTexts", open.ToArray());
            Set(view, "dots", dots.ToArray());
            Set(view, "umpireTexts", umpires.ToArray());
            Set(view, "pitchCountTexts", counts.ToArray());
            Set(view, "perkCostTexts", costs.ToArray());
            return root.gameObject;
        }
    }
}
