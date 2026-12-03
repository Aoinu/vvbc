using System.IO;
using UnityEditor;
using UnityEngine;

namespace VVBC.Editor
{
    // The field image behind the menu's Roster positions: the dimensions of the Official Baseball
    // Rules (2.01, Appendix 2) in feet, shown with the infield enlarged, and the mapping the menu
    // uses to stand each position's buttons on it.
    //
    // Feet: home plate's back point at the origin, x towards first base's side, y towards centre
    // field; the foul lines are |x| = y. Fair territory is drawn; outside it (foul territory) is
    // transparent except the dirt circle around home plate.
    //
    // Shown scale: directions from home are kept; distance from home is uniform up to InfieldReach
    // (so the infield keeps its true shape) with second base at half the fence radius, and the
    // outfield beyond is compressed into the rest. Positions are given in that shown space as a
    // direction and a fraction of the fence radius.
    internal static class RosterFieldImage
    {
        internal const string AssetPath = "Packages/org.vvbc.core/Runtime/Textures/MenuRosterField.png";

        // ---- Dimensions (feet) ----
        private const float BaseDistance = 90f;          // home to 1B / 3B, 1B to 2B
        private const float RubberFront = 60.5f;         // home's back point to the rubber's front edge
        private const float MoundCentre = 59f;           // 18 ft circle centred 59 ft from home
        private const float MoundRadius = 9f;
        private const float InfieldArcRadius = 95f;      // the grass line, from the rubber's centre
        private const float HomeCircleRadius = 13f;      // 26 ft circle around home plate
        private const float BaseCutoutRadius = 13f;      // dirt around 1B, 2B, 3B
        private const float BasePathHalfWidth = 3f;      // dirt either side of a base line
        private const float FoulLineFence = 325f;        // to the fence down each foul line
        private const float CentreFence = 400f;          // to the fence in centre field
        private const float WarningTrack = 15f;
        private const float LineWidth = 1.2f;             // drawn wider than the 3 in chalk to show at this scale
        private const float BagSize = 4f;                // 15 in bags, drawn larger, placed as the rules place them
        private const float PlateHalfWidth = 17f / 24f;  // 17 in across
        private const float PlateDepth = 17f / 24f + 8.5f / 12f; // the 12 in sides reach 17/24 ft forward, then 8.5 in
        private const float PlateScale = 3f;

        // The fence: the circle through both foul poles and the centre-field point.
        private static readonly float FenceCentreY;
        private static readonly float FenceRadius;

        // Shown scale: distance from home → fraction of the shown centre-field fence radius.
        private const float InfieldReach = 160f;          // uniform scale up to here
        private static readonly float InfieldScale = 0.5f / (BaseDistance * 1.41421356f); // 2B at half the radius
        private static readonly float InfieldRho = InfieldReach * InfieldScale;
        // Image room (design units): above the fence, and below home as a fraction of the radius
        // (the catcher's buttons stand on home plate, DH's level with them).
        private const float TopMargin = 8f;
        private const float BelowHome = 0.09f;

        static RosterFieldImage()
        {
            float pole = FoulLineFence / Mathf.Sqrt(2f);
            // pole^2 + (pole - c)^2 = (CentreFence - c)^2
            FenceCentreY = (CentreFence * CentreFence - 2f * pole * pole) / (2f * (CentreFence - pole));
            FenceRadius = CentreFence - FenceCentreY;
        }

        // The shown fence radius (centre field) and home plate in an image of `width` x `height`
        // (design units, top-left origin).
        internal static float Radius(float height) { return (height - TopMargin) / (1f + BelowHome); }
        internal static Vector2 Home(float width, float height) { return new Vector2(width / 2f, TopMargin + Radius(height)); }

        // A shown position: `degrees` clockwise from centre field (first base's side positive),
        // `rho` the fraction of the fence radius from home.
        internal static Vector2 ToImage(float degrees, float rho, float width, float height)
        {
            float a = degrees * Mathf.Deg2Rad, r = rho * Radius(height);
            return Home(width, height) + new Vector2(Mathf.Sin(a) * r, -Mathf.Cos(a) * r);
        }

        // Feet from home ↔ fraction of the shown radius.
        internal static float ShownRho(float feet)
        {
            return feet <= InfieldReach ? feet * InfieldScale
                : InfieldRho + (feet - InfieldReach) * (1f - InfieldRho) / (CentreFence - InfieldReach);
        }

        internal static float TrueFeet(float rho)
        {
            return rho <= InfieldRho ? rho / InfieldScale
                : InfieldReach + (rho - InfieldRho) * (CentreFence - InfieldReach) / (1f - InfieldRho);
        }

        // ---- Drawing ----

        private static readonly Color Transparent = new Color(0f, 0f, 0f, 0f);
        private static readonly Color Grass = new Color(0.27f, 0.53f, 0.28f, 1f);
        private static readonly Color Dirt = new Color(0.70f, 0.48f, 0.31f, 1f);
        private static readonly Color Track = new Color(0.60f, 0.41f, 0.27f, 1f);
        private static readonly Color Chalk = new Color(0.96f, 0.96f, 0.94f, 1f);

        [MenuItem("VVBC/Menu/Generate Roster Field Image")]
        internal static void GenerateMenu()
        {
            Generate(UnifiedMenuBuilder.RosterImageW, UnifiedMenuBuilder.RosterImageH);
        }

        // Writes the image at twice the design size and imports it as a sprite.
        internal static Sprite Generate(float designW, float designH)
        {
            int w = Mathf.RoundToInt(designW * 2f), h = Mathf.RoundToInt(designH * 2f);
            float radius = Radius(designH) * 2f; // pixels
            Vector2 home = Home(designW, designH) * 2f;
            const int sub = 4;              // supersampling per axis
            var pixels = new Color32[w * h];
            for (int py = 0; py < h; py++)
            {
                for (int px = 0; px < w; px++)
                {
                    Color sum = Transparent;
                    for (int sy = 0; sy < sub; sy++)
                    {
                        for (int sx = 0; sx < sub; sx++)
                        {
                            // Shown offset from home (y up; texture rows run bottom-up), back to feet.
                            float dx = px + (sx + 0.5f) / sub - home.x;
                            float dy = home.y - (h - py - (sy + 0.5f) / sub);
                            float feet = TrueFeet(Mathf.Sqrt(dx * dx + dy * dy) / radius);
                            float a = Mathf.Atan2(dx, dy);
                            Color c = Sample(Mathf.Sin(a) * feet, Mathf.Cos(a) * feet);
                            sum += new Color(c.r * c.a, c.g * c.a, c.b * c.a, c.a);
                        }
                    }
                    sum /= sub * sub;
                    Color o = sum.a > 0f ? new Color(sum.r / sum.a, sum.g / sum.a, sum.b / sum.a, sum.a) : Transparent;
                    pixels[py * w + px] = o;
                }
            }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(AssetPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(AssetPath, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(AssetPath);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.maxTextureSize = 4096;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(AssetPath);
        }

        // The colour at a point (feet), the later layers on top.
        private static Color Sample(float x, float y)
        {
            // Along the base lines: u from home towards 1B (the 1B foul line is v = 0), v towards 3B.
            float u = (x + y) / Mathf.Sqrt(2f);
            float v = (y - x) / Mathf.Sqrt(2f);
            bool fair = u >= 0f && v >= 0f;
            float fromFence = Distance(x, y, 0f, FenceCentreY);
            float home = Distance(x, y, 0f, 0f);
            float rubberCentre = RubberFront + 0.5f * 0.5f; // the rubber is 6 in deep

            Color c = Transparent;
            if (fair && fromFence <= FenceRadius)
            {
                // Outfield grass; the warning track at the fence.
                c = Grass;
                if (fromFence > FenceRadius - WarningTrack) c = Track;
                // Infield dirt inside the 95 ft arc from the rubber.
                if (Distance(x, y, 0f, rubberCentre) <= InfieldArcRadius) c = Dirt;
                // Infield grass: inside the base paths, cut around the bases.
                bool insidePaths = u >= BasePathHalfWidth && v >= BasePathHalfWidth &&
                                   u <= BaseDistance - BasePathHalfWidth && v <= BaseDistance - BasePathHalfWidth;
                bool cut = home <= HomeCircleRadius ||
                           DistanceUv(u, v, BaseDistance, 0f) <= BaseCutoutRadius ||
                           DistanceUv(u, v, BaseDistance, BaseDistance) <= BaseCutoutRadius ||
                           DistanceUv(u, v, 0f, BaseDistance) <= BaseCutoutRadius;
                if (insidePaths && !cut) c = Grass;
                // The mound.
                if (Distance(x, y, 0f, MoundCentre) <= MoundRadius) c = Dirt;
            }
            // The home plate circle reaches into foul territory.
            if (home <= HomeCircleRadius) c = Dirt;

            // Chalk: the foul lines from home to the fence.
            if (fromFence <= FenceRadius && y >= 0f &&
                ((Mathf.Abs(v) <= LineWidth / 2f && u >= 0f) || (Mathf.Abs(u) <= LineWidth / 2f && v >= 0f)))
                c = Chalk;
            // The rubber: 24 in x 6 in, its front edge 60.5 ft from home.
            if (Mathf.Abs(x) <= 1f && y >= RubberFront && y <= RubberFront + 0.5f) c = Chalk;
            // The bags: 1B and 3B entirely in fair territory with a corner on the foul line, 2B centred on its corner.
            if (u >= BaseDistance - BagSize && u <= BaseDistance && v >= 0f && v <= BagSize) c = Chalk;
            if (v >= BaseDistance - BagSize && v <= BaseDistance && u >= 0f && u <= BagSize) c = Chalk;
            if (Mathf.Abs(u - BaseDistance) <= BagSize / 2f && Mathf.Abs(v - BaseDistance) <= BagSize / 2f) c = Chalk;
            // Home plate (drawn PlateScale times): the back point at the origin, the 12 in sides along
            // the foul lines, the 8.5 in sides straight on, the 17 in edge facing the pitcher.
            if (y >= Mathf.Abs(x) && Mathf.Abs(x) <= PlateHalfWidth * PlateScale && y <= PlateDepth * PlateScale) c = Chalk;
            return c;
        }

        private static float Distance(float x, float y, float cx, float cy)
        {
            float dx = x - cx, dy = y - cy;
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        private static float DistanceUv(float u, float v, float cu, float cv)
        {
            float du = u - cu, dv = v - cv;
            return Mathf.Sqrt(du * du + dv * dv);
        }
    }
}
