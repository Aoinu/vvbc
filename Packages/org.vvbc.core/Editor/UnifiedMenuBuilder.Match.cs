using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

namespace VVBC.Editor
{
    // The Match category's All perks (docs/development/perk-build.md 12.2); the Roster is with the
    // dugout panel's parts in UnifiedMenuBuilder.cs.
    internal static partial class UnifiedMenuBuilder
    {
        // One row per player in a scroll list, made up front for this many and hidden until used.
        internal const int PlayerCardCount = 40;

        private static GameObject BuildPerkPlayersPage(RectTransform host, UdonBehaviour view, Sprite[] cardSprites)
        {
            var page = Page(host, "PerkPlayersPage");
            const float rowH = 104f, pitch = rowH + 8f, nameW = 270f, noteW = 170f, side = 44f;
            var content = ScrollArea(page, "Players", 0f, 0f, InnerW, InnerH, PlayerCardCount * pitch, out _);
            float w = InnerW - ScrollbarGap - ScrollbarW;
            const int icons = PerkPlayersPageBehaviour.CardIcons;
            float left = RowPad + nameW + 12f, step = (w - left - noteW - 24f) / icons;
            var cards = new GameObject[PlayerCardCount];
            var names = new TextMeshProUGUI[PlayerCardCount];
            var notes = new TextMeshProUGUI[PlayerCardCount];
            var images = new Image[PlayerCardCount * icons];
            var stages = new TextMeshProUGUI[images.Length];
            for (int c = 0; c < PlayerCardCount; c++)
            {
                var row = Panel(content, "Player" + (c + 1), 0f, c * pitch, w, rowH);
                names[c] = Text(row, "Name", RowPad, 0f, nameW, rowH, "", TextRow, TextColor);
                notes[c] = Text(row, "Note", w - noteW - 20f, 0f, noteW, rowH, "", TextButton, BadText, TextAlignmentOptions.MidlineRight);
                for (int i = 0; i < icons; i++)
                {
                    int slot = c * icons + i;
                    float x = left + i * step;
                    images[slot] = IconImage(row, "Icon" + i, x + (step - side) / 2f, 12f, side, MenuIconFolder + "Bunt.svg");
                    images[slot].color = Color.clear;
                    stages[slot] = Text(row, "Stage" + i, x, 12f + side, step, 38f, "", TextMin, TextColor, TextAlignmentOptions.Center);
                }
                cards[c] = row.gameObject;
                row.gameObject.SetActive(false);
            }
            Set(view, "cards", cards);
            Set(view, "cardNames", names);
            Set(view, "cardNotes", notes);
            Set(view, "cardIcons", images);
            Set(view, "cardBadges", stages);
            Set(view, "cardSprites", cardSprites);
            Set(view, "listContent", content);
            Set(view, "cardPitch", pitch);
            Set(view, "buffColor", TextColor);
            Set(view, "debuffColor", AccentText);
            return page.gameObject;
        }
    }
}
