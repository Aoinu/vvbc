using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace VVBC.Editor
{
    // Sprites of the batting result panel (docs/development/batting-result-panel.md), written as
    // PNGs in Runtime/Textures and imported as sprites:
    // - the swing timing field: a top-down capture of the open scene's home plate (Capture Timing
    //   Field From Open Scene), pitcher up, framed like the figure: TimingScale units per metre,
    //   centred TimingViewAhead in front of the plate transform (the zone snapshot origin), so the
    //   panel's Bat and ball points land on the real plate and boxes;
    // - the Bat: a top-down silhouette, knob at the left edge, end cap at the right; the panel
    //   stretches it to the Bat's shown length;
    // - the timing fan: a ring (no colour over the grip, inside GripFraction of the radius = the
    //   Bat's length) whose colour follows the angle from the on-time direction like the
    //   design mockup (green to yellow at yellowDegrees, to red at redDegrees, red beyond), shown
    //   through a Radial360 fill. The panel's SetFan turns the image by fanHalfDegrees and fills
    //   2 x fanHalfDegrees clockwise from its top, so the on-time direction is drawn fanHalfDegrees
    //   clockwise from the image's top;
    // - a plain white square for the bars (a filled Image needs a sprite, and the built-in UI
    //   sprite shows its rounded border when filled).
    internal static class BattingResultPanelImages
    {
        internal const string FieldPath = "Packages/org.vvbc.core/Runtime/Textures/BattingTimingField.png";
        internal const string BatPath = "Packages/org.vvbc.core/Runtime/Textures/BattingBat.png";
        internal const string WhitePath = "Packages/org.vvbc.core/Runtime/Textures/BattingWhite.png";
        internal const string FanPath = "Packages/org.vvbc.core/Runtime/Textures/BattingTimingFan.png";

        // The figure (design units) and its framing; they match BattingResultPanelBehaviour's
        // timingScale and timingViewAhead and the builder's TimingFigure.
        internal const float FigureW = 460f, FigureH = 410f;
        internal const float TimingScale = 200f;
        // Covers the contact zone in front of the plate (BatContact zone: 0.5 m ahead, +-1.2 m deep)
        // from just behind the plate's back point.
        internal const float TimingViewAhead = 0.72f;

        // The home plate the field is captured at, unless a Transform is selected.
        private const string PlatePath = "HomePlateSet/SharedRig/HomePlate";
        // Only the stadium's own renderers (ground, chalk, plate) are captured, not rigs or effects.
        private const string StadiumRoot = "Ballpark";
        private const float CornerRadius = 12f;       // design units
        private const float Brightness = 0.8f;        // a little darker, so the overlays read

        private static readonly Color Transparent = new Color(0f, 0f, 0f, 0f);

        // The mockup's fan (docs/development/batting-result-panel.md).
        private static readonly Color FanGreen = new Color32(40, 220, 90, 255);
        private static readonly Color FanYellow = new Color32(250, 225, 40, 255);
        private static readonly Color FanRed = new Color32(235, 50, 45, 255);
        private const float FanAlpha = 0.62f;
        // The Bat sprite's grip end (10 in of 34 in): the fan is not drawn over the grip.
        private const float GripFraction = 10f / 34f;

        // A 34 in Bat (inches): end radius 1.3 in (2.6 in barrel), 0.5 in handle, 1.15 in knob.
        private const float BatInches = 34f;
        private const float BatHalfInches = 1.32f;
        private static readonly Color Wood = new Color(0.86f, 0.70f, 0.47f, 1f);
        private static readonly Color Grip = new Color(0.30f, 0.24f, 0.20f, 1f);

        [MenuItem("VVBC/Batting/Capture Timing Field From Open Scene")]
        internal static void CaptureField()
        {
            var plate = Selection.activeTransform != null ? Selection.activeTransform : GameObject.Find(PlatePath)?.transform;
            if (plate == null) throw new System.InvalidOperationException("No " + PlatePath + " in the open scene; select the home plate transform.");
            var stadium = GameObject.Find(StadiumRoot);
            if (stadium == null) throw new System.InvalidOperationException("No " + StadiumRoot + " root in the open scene.");

            // The zone snapshot frame (StrikeZoneBehaviour._Snapshot): forward flat, right = up x forward.
            var forward = plate.forward; forward.y = 0f; forward.Normalize();
            var right = Vector3.Cross(Vector3.up, forward);
            int w = Mathf.RoundToInt(FigureW * 2f), h = Mathf.RoundToInt(FigureH * 2f);

            var hidden = new List<Renderer>();
            foreach (var r in Object.FindObjectsOfType<Renderer>())
                // forceRenderingOff is not serialized, so the scene keeps no override.
                if (!r.forceRenderingOff && !r.transform.IsChildOf(stadium.transform)) { r.forceRenderingOff = true; hidden.Add(r); }
            var camGo = new GameObject("TimingFieldCapture") { hideFlags = HideFlags.HideAndDontSave };
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.orthographic = true;
                cam.orthographicSize = FigureH * 0.5f / TimingScale;
                cam.aspect = FigureW / FigureH;
                cam.transform.SetPositionAndRotation(plate.position + forward * TimingViewAhead + Vector3.up * 5f,
                    Quaternion.LookRotation(Vector3.down, forward));
                if (Vector3.Dot(cam.transform.right, right) < 0f) throw new System.InvalidOperationException("capture would be mirrored");
                cam.nearClipPlane = 0.1f;
                cam.farClipPlane = 10f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                cam.targetTexture = rt;
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                RenderTexture.active = prev;
                cam.targetTexture = null;
                var pixels = tex.GetPixels32();
                Object.DestroyImmediate(tex);
                // Rounded corners, slightly darker.
                float radius = CornerRadius * 2f;
                for (int py = 0; py < h; py++)
                {
                    for (int px = 0; px < w; px++)
                    {
                        float cx = Mathf.Max(Mathf.Max(radius - (px + 0.5f), (px + 0.5f) - (w - radius)), 0f);
                        float cy = Mathf.Max(Mathf.Max(radius - (py + 0.5f), (py + 0.5f) - (h - radius)), 0f);
                        float alpha = Mathf.Clamp01(radius + 0.5f - Mathf.Sqrt(cx * cx + cy * cy));
                        var p = pixels[py * w + px];
                        pixels[py * w + px] = new Color32((byte)(p.r * Brightness), (byte)(p.g * Brightness), (byte)(p.b * Brightness), (byte)(alpha * 255f));
                    }
                }
                Save(FieldPath, w, h, pixels);
            }
            finally
            {
                foreach (var r in hidden) r.forceRenderingOff = false;
                Object.DestroyImmediate(camGo);
                Object.DestroyImmediate(rt);
            }
            Debug.Log("[VVBC] captured " + FieldPath + " at " + plate.name);
        }

        // The captured field; Capture Timing Field From Open Scene writes it.
        internal static Sprite Field()
        {
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(FieldPath);
            if (sprite == null) throw new System.InvalidOperationException("Run VVBC/Batting/Capture Timing Field From Open Scene in Ballpark first.");
            return sprite;
        }

        // `halfDegrees` = the panel's fanHalfDegrees; `yellow`, `red` = the feedback's yellowDegrees, redDegrees.
        internal static Sprite Fan(float halfDegrees, float yellow, float red)
        {
            const int size = 1024;
            return Draw(FanPath, size, size, (u, v) =>
            {
                float x = u - 0.5f, y = v - 0.5f;
                float rr = x * x + y * y, inner = 0.5f * GripFraction;
                if (rr > 0.25f || rr < inner * inner) return Transparent;
                // Clockwise from the image's top, less the on-time direction.
                float a = Mathf.Abs(Mathf.DeltaAngle(halfDegrees, Mathf.Atan2(x, y) * Mathf.Rad2Deg));
                Color c = a <= yellow && yellow > 0f ? Color.Lerp(FanGreen, FanYellow, a / yellow)
                    : red > yellow ? Color.Lerp(FanYellow, FanRed, (a - yellow) / (red - yellow)) : FanRed;
                c.a = FanAlpha;
                return c;
            });
        }

        internal static Sprite White()
        {
            return Draw(WhitePath, 8, 8, (u, v) => Color.white);
        }

        internal static Sprite Bat()
        {
            return Draw(BatPath, 1024, 80, (u, v) => BatColor(u * BatInches, (v - 0.5f) * 2f * BatHalfInches));
        }

        // ---- Bat ----

        // t inches from the knob end, s inches across (top-down).
        private static Color BatColor(float t, float s)
        {
            float r = BatRadius(t);
            if (r <= 0f || Mathf.Abs(s) > r) return Transparent;
            float n = s / r;
            // A cylinder lit from above the panel: brighter toward the top edge, darker at the rims.
            float shade = 0.62f + 0.38f * Mathf.Sqrt(Mathf.Max(0f, 1f - n * n));
            shade += 0.12f * Mathf.Exp(-(n - 0.35f) * (n - 0.35f) * 18f);
            Color baseColor = t > 0.6f && t < 10f ? Grip : Wood;
            Color c = baseColor * shade;
            c.a = 1f;
            return c;
        }

        private static float BatRadius(float t)
        {
            if (t < 0f || t > BatInches) return 0f;
            if (t < 0.15f) return 1.15f * Mathf.Sqrt(t / 0.15f);
            if (t < 0.45f) return 1.15f;
            if (t < 1.0f) return Mathf.Lerp(1.15f, 0.50f, Mathf.SmoothStep(0f, 1f, (t - 0.45f) / 0.55f));
            if (t < 12f) return Mathf.Lerp(0.50f, 0.56f, (t - 1f) / 11f);
            if (t < 23f) return Mathf.Lerp(0.56f, 1.30f, Mathf.SmoothStep(0f, 1f, (t - 12f) / 11f));
            if (t < 33.4f) return 1.30f;
            float e = (t - 33.4f) / (BatInches - 33.4f);
            return 1.30f * Mathf.Sqrt(Mathf.Max(0f, 1f - e * e));
        }

        // ---- Writing ----

        // Samples `color` (u, v in 0..1, v up) 4 x 4 per pixel.
        private static Sprite Draw(string path, int w, int h, System.Func<float, float, Color> color)
        {
            const int sub = 4;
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
                            Color c = color((px + (sx + 0.5f) / sub) / w, (py + (sy + 0.5f) / sub) / h);
                            sum += new Color(c.r * c.a, c.g * c.a, c.b * c.a, c.a);
                        }
                    }
                    sum /= sub * sub;
                    pixels[py * w + px] = sum.a > 0f ? new Color(sum.r / sum.a, sum.g / sum.a, sum.b / sum.a, sum.a) : Transparent;
                }
            }
            return Save(path, w, h, pixels);
        }

        // Writes the PNG and imports it as a sprite.
        private static Sprite Save(string path, int w, int h, Color32[] pixels)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }
    }
}
