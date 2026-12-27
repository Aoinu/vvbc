using TMPro;
using UnityEngine;
using UnityEngine.UI;

// How the broadcast's displays set a line and the tiles of a batter's day (design pixels).
public static class BroadcastText
{
    // One line in a box of `box` design pixels: condensed, then made smaller (BroadcastRules).
    public static void Fit(TextMeshProUGUI label, string line, float box, float size)
    {
        if (label == null || label.text == line) return;
        float needed = BroadcastRules.TextWidth(line) * size;
        label.fontSize = size * BroadcastRules.FitSize(needed, box);
        // Through Component: TextMeshPro's own rectTransform is another one to T# than to Unity (TUKI0309).
        ((Component)label).transform.localScale = new Vector3(BroadcastRules.FitScale(needed, box), 1f, 1f);
        label.text = line;
    }

    public const float TileGap = 6f;
    public const float TilePad = 12f;

    private static float TileWidth(string text, float size) { return size + BroadcastRules.TextWidth(text) * size + TilePad * 2f; }

    // The plate appearances of one card in a row from its first tile on: number and result, a hit on
    // gold. All are condensed alike when the row is longer than `room`. `first` is the card's first
    // tile in the label arrays, `card` its place in the stats.
    public static void Tiles(BroadcastStatsSourceBehaviour stats, int card, Image[] plates, TextMeshProUGUI[] numbers, TextMeshProUGUI[] texts,
        int first, float size, float room, Sprite gold, Sprite plain)
    {
        int count = stats.cardTileCount[card];
        int[] results = stats.cardTiles;
        int at = card * BroadcastStatsSourceBehaviour.MaxTiles;
        float needed = 0f;
        for (int i = 0; i < count; i++) needed += TileWidth(BroadcastRules.ResultText(results[at + i]), size) + TileGap;
        float scale = needed > room ? room / needed : 1f;
        float x = 0f;
        for (int i = 0; i < BroadcastStatsSourceBehaviour.MaxTiles; i++)
        {
            Image plate = plates[first + i];
            bool used = i < count;
            plate.enabled = used;
            numbers[first + i].enabled = used;
            texts[first + i].enabled = used;
            if (!used) continue;
            int result = results[at + i];
            string text = BroadcastRules.ResultText(result);
            bool hit = BroadcastRules.IsHit(result);
            float width = TileWidth(text, size) * scale;
            RectTransform box = (RectTransform)((Component)plate).transform;
            box.anchoredPosition = new Vector2(x, box.anchoredPosition.y);
            box.sizeDelta = new Vector2(width, box.sizeDelta.y);
            x += width + TileGap;
            plate.sprite = hit ? gold : plain;
            plate.color = hit ? Color.white : PlainTile;
            numbers[first + i].color = hit ? GoldNumber : Mute;
            texts[first + i].color = hit ? Ink : Text;
            numbers[first + i].text = (stats.cardFirstTile[card] + i).ToString();
            Fit(texts[first + i], text, width - TilePad - size * 0.8f - 8f, size);
        }
    }

    // The design's colours that change with the content.
    public static Color Ink { get { return new Color32(0x0A, 0x13, 0x1B, 0xFF); } }
    public static Color Text { get { return new Color32(0xF4, 0xF8, 0xFA, 0xFF); } }
    public static Color Mute { get { return new Color32(0xAF, 0xC1, 0xCD, 0xFF); } }
    public static Color Gold { get { return new Color32(0xFF, 0xD3, 0x6E, 0xFF); } }
    private static Color PlainTile { get { return new Color32(0x25, 0x40, 0x52, 0xFF); } }
    private static Color GoldNumber { get { return new Color32(0x6B, 0x4E, 0x10, 0xFF); } }
}
