using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;
using VRC.SDKBase;
using VRC.Udon;
using Object = UnityEngine.Object;

namespace VVBC.Editor
{
    // The movies on the screens in centre field (docs/development/back-screen-movies.md): makes their meshes,
    // texts, motion table, materials and prefab from the drawings below and connects the prefab in the open
    // scene. The drawings are in the sample videos' units: x to the right and y down from the upper left corner
    // of the screen, times in seconds from the start of the movie.
    internal static class BackScreenMovieBuilder
    {
        private const string RuntimeFolder = "Packages/org.vvbc.core/Runtime/";
        private const string MatchFolder = RuntimeFolder + "Match/";
        private const string PrefabPath = RuntimeFolder + "Prefabs/BackScreenMovies.prefab";
        private const string MeshPath = RuntimeFolder + "Meshes/BackScreenMovies.asset";
        private const string MotionPath = RuntimeFolder + "Textures/BackScreenMovieMotion.asset";
        private const string MaterialFolder = RuntimeFolder + "Materials/";
        private const string DisplayFontFolder = RuntimeFolder + "Fonts/Archivo/";
        private const string DisplayFontPath = DisplayFontFolder + "Archivo-SemiExpandedBlack SDF.asset";
        internal const string TextFontPath = RuntimeFolder + "Fonts/BarlowSemiCondensed/BarlowSemiCondensed-Bold SDF.asset";
        private const string PrefabName = "BackScreenMovies";
        private const string MovieProgram = nameof(BackScreenMovieBehaviour);
        private const string AdapterProgram = nameof(BackScreenMovieBallAdapterBehaviour);
        private const string AdapterName = "BallAdapter";
        private const string IntroProgram = nameof(BackScreenIntroBehaviour);
        private const string IntroName = "Introductions";
        private const string MainBallPath = "HomePlateSet/SharedRig/Ball";
        private const string HoldGlobal = "_UdonBackScreenMovieHold";

        // The screens of the ballpark: the lower screen (1724 x 430 movie units) and the middle of the band above it.
        private static readonly Vector2[] ScreenSizes = { new Vector2(1724f, 430f), new Vector2(2262f, 473f) };
        private static readonly string[] ScreenNames = { "Lower", "Centre" };
        private static readonly Vector3[] ScreenPlaces = { new Vector3(0f, 14.3f, -142.20f), new Vector3(0f, 23.9f, -142.17f) };
        private static readonly float[] ScreenScales = { 22.4f / 1724f, 0.026f };

        private const float Slant = 0.24f;
        private const float Far = 100000f;

        // Whose colour an element wears (VVBCBackScreenMovie.cginc, MovieTeamColor): a side, or the team the movie
        // is about (BackScreenMovieBehaviour.Prepare) and the one it plays against.
        private const int Away = RosterRules.TeamAway, Home = RosterRules.TeamHome, Own = 2, Other = 3;

        // Eases of the shader (VVBCBackScreenMovie.cginc, MovieEase).
        private const float Linear = 0f, Out = 1f, In = 2f, InOut = 3f, Back = 4f, Arc = 5f;

        private static readonly Color32 Ink = Hex(0x0e1618), Panel = Hex(0x24353a), Green = Hex(0x0f4a3b), Green2 = Hex(0x2f8f6f),
            Ivory = Hex(0xf4efdf), White = Hex(0xffffff), Gold = Hex(0xffd36e), Cyan = Hex(0x4cc3e6), Red = Hex(0xee6a5c),
            BallGreen = Hex(0x55d87a), Yellow = Hex(0xf5cc55), Seam = Hex(0xd2493a), Quiet = Hex(0x93a5a6), IntroInk = Hex(0x091315), IntroSide = Hex(0x22343a), IntroCareer = Hex(0x18262b);

        private static Color32 Hex(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

        [MenuItem("VVBC/Match/Build Back Screen Movies (Prefab And Open Scene)")]
        internal static void Build()
        {
            UmpireConsoleBuilder.EnsureProgram(MovieProgram, MatchFolder);
            UmpireConsoleBuilder.EnsureProgram(AdapterProgram, RuntimeFolder);
            UmpireConsoleBuilder.EnsureProgram(IntroProgram, RuntimeFolder);
            BuildPrefab();
            Connect(SceneManager.GetActiveScene());
        }

        // ---- The motion table ----

        private const int Columns = 12;
        // Texts have the rows below: a text's row is the alpha byte of its colour.
        private const int FirstShapeRow = 256;

        // One element's row: when and how it comes, moves, grows, is shown and is cut (columns: MovieMove).
        private sealed class Element
        {
            internal readonly int Row;
            internal readonly float[] V = new float[Columns * 4];
            private readonly Vector2 half;

            internal Element(int row, int screen)
            {
                Row = row;
                half = ScreenSizes[screen] * 0.5f;
                Put(0, -1f, -1f, 0f, 0f);
                Put(8, -1f, -1f, 0f, 0f);
                Put(12, 0f, 1f, 1f, 0f);
                Put(16, -1f, -1f, 0f, 0f);
                Put(20, 0f, 0f, -1f, 1000f);
                Put(24, -1f, -1f, -1f, screen);
                Put(28, -Far, Far, -1f, -1f);
                Put(32, Far, 0f, -1f, -1f);
                Put(40, -1f, 0f, 0f, 0f);
                Put(44, half.x, half.y, 0f, 0f);
            }

            private void Put(int at, float x, float y, float z, float w)
            {
                V[at] = x;
                V[at + 1] = y;
                V[at + 2] = z;
                V[at + 3] = w;
            }

            // Comes from (dx, dy) away.
            internal Element Arrive(float t0, float t1, float ease, float dx, float dy = 0f)
            {
                Put(0, t0, t1, ease, dx);
                V[4] = -dy;
                return this;
            }

            // Runs along x and starts again after a period.
            internal Element Loop(float speed, float period, float start)
            {
                V[5] = speed;
                V[6] = period;
                V[7] = start;
                return this;
            }

            internal Element Move(float t0, float t1, float ease, float dx, float dy = 0f)
            {
                Put(8, t0, t1, ease, dx);
                V[12] = -dy;
                return this;
            }

            internal Element Grow(float t0, float t1, float ease, float from, float to, float cx, float cy)
            {
                V[13] = from;
                V[14] = to;
                Put(16, t0, t1, ease, 0f);
                V[20] = cx - half.x;
                V[21] = half.y - cy;
                return this;
            }

            internal Element Shown(float from, float until = 1000f)
            {
                V[22] = from;
                V[23] = until;
                return this;
            }

            internal Element Inside(Wipe a, Wipe b = null)
            {
                V[24] = a.Row;
                V[25] = b != null ? b.Row : -1f;
                return this;
            }

            internal Element Outside(Wipe wipe)
            {
                V[26] = wipe.Row;
                return this;
            }

            // Seen only within `reach` above and below cy.
            internal Element Band(float cy, float reach)
            {
                V[28] = half.y - cy - reach;
                V[29] = half.y - cy + reach;
                return this;
            }

            // A line that is drawn from its start to its end.
            internal Element Drawn(float t0, float t1)
            {
                V[30] = t0;
                V[31] = t1;
                return this;
            }

            // Uncovered to the right from x0 on.
            internal Element Edge(float x0, float width, float t0, float t1)
            {
                Put(32, x0 - half.x, width, t0, t1);
                return this;
            }

            // Letters come up one after the other.
            internal Element Rise(float t0, float step, float duration, float distance)
            {
                Put(36, t0, step, duration, distance);
                return this;
            }

            internal Element Leave(float t0, float step, float duration)
            {
                Put(40, t0, step, duration, V[43]);
                return this;
            }

            // In a team's colour (TeamColorRules.Role*) instead of its own.
            internal Element Team(int side, int role)
            {
                V[43] = 1 + side * TeamColorRules.RoleCount + role;
                return this;
            }

            internal Element Pieces(float size)
            {
                V[47] = size;
                return this;
            }
        }

        // One wipe's row: a slab or rows that open and close, and a circle that cuts it (columns: MovieWipe).
        private sealed class Wipe
        {
            internal readonly int Row;
            internal readonly float[] V = new float[Columns * 4];
            private readonly Vector2 half;

            internal Wipe(int row, int screen, float open0, float open1, float close0, float close1)
            {
                Row = row;
                half = ScreenSizes[screen] * 0.5f;
                V[0] = open0;
                V[1] = open1;
                V[2] = close0;
                V[3] = close1;
                V[4] = -Far;
                V[8] = Far;
            }

            // The left side, given at the lower edge of the screen: where it is, and how far it goes on opening and closing.
            internal Wipe Left(float slant, float x, float opening, float closing)
            {
                V[4] = x + slant * half.y - half.x;
                V[5] = opening;
                V[6] = closing;
                V[7] = slant;
                return this;
            }

            internal Wipe Right(float slant, float x, float opening, float closing)
            {
                V[7] = slant;
                V[8] = x + slant * half.y - half.x;
                V[9] = opening;
                V[10] = closing;
                return this;
            }

            // Rows from top to bottom instead of a slab.
            internal Wipe Rows(float top, float topOpening, float topClosing, float bottom, float bottomOpening, float bottomClosing)
            {
                V[4] = half.y - bottom;
                V[5] = -bottomOpening;
                V[6] = -bottomClosing;
                V[8] = half.y - top;
                V[9] = -topOpening;
                V[10] = -topClosing;
                V[11] = 1f;
                return this;
            }

            internal Wipe Circle(float cx, float cy, float radius, float opening, float closing)
            {
                V[12] = cx - half.x;
                V[13] = half.y - cy;
                V[14] = radius;
                V[15] = opening;
                V[16] = closing;
                V[17] = 1f;
                return this;
            }
        }

        // ---- Shapes ----

        private sealed class Shapes
        {
            private readonly Vector2 half;
            private readonly List<Vector3> points = new List<Vector3>();
            private readonly List<Color32> colors = new List<Color32>();
            private readonly List<Vector4> elements = new List<Vector4>();
            private readonly List<Vector4> pieces = new List<Vector4>();
            private readonly List<Vector4> corners = new List<Vector4>();
            private readonly List<int> triangles = new List<int>();

            internal Shapes(int screen) { half = ScreenSizes[screen] * 0.5f; }

            private int Point(Element e, Color32 color, float x, float y, float progress, float confetti, Vector4 piece, Vector4 corner)
            {
                points.Add(new Vector3(x - half.x, half.y - y, 0f));
                colors.Add(color);
                elements.Add(new Vector4(e.Row, progress, confetti, 0f));
                pieces.Add(piece);
                corners.Add(corner);
                return points.Count - 1;
            }

            private int Point(Element e, Color32 color, float x, float y, float progress = 0f)
            {
                return Point(e, color, x, y, progress, 0f, Vector4.zero, Vector4.zero);
            }

            private void Fan(int first, int count)
            {
                for (int i = 2; i < count; i++)
                {
                    triangles.Add(first);
                    triangles.Add(first + i - 1);
                    triangles.Add(first + i);
                }
            }

            // Convex; x, y pairs.
            internal void Polygon(Element e, Color32 color, params float[] xy)
            {
                int first = points.Count;
                for (int i = 0; i < xy.Length; i += 2) Point(e, color, xy[i], xy[i + 1]);
                Fan(first, xy.Length / 2);
            }

            internal void Rect(Element e, Color32 color, float x, float y, float w, float h)
            {
                Polygon(e, color, x, y, x + w, y, x + w, y + h, x, y + h);
            }

            // A picture, upright; its place in the picture goes where confetti has its piece.
            internal void Picture(Element e, float x, float y, float side)
            {
                int first = points.Count;
                Point(e, White, x, y, 0f, 0f, new Vector4(0f, 1f, 0f, 0f), Vector4.zero);
                Point(e, White, x + side, y, 0f, 0f, new Vector4(1f, 1f, 0f, 0f), Vector4.zero);
                Point(e, White, x + side, y + side, 0f, 0f, new Vector4(1f, 0f, 0f, 0f), Vector4.zero);
                Point(e, White, x, y + side, 0f, 0f, new Vector4(0f, 0f, 0f, 0f), Vector4.zero);
                Fan(first, 4);
            }

            // A surface with slanted ends, from x0 to x1 at the lower edge of the screen.
            internal void Slab(Element e, Color32 color, float x0, float x1)
            {
                float h = half.y * 2f, over = Slant * h;
                Polygon(e, color, x0 + over, 0f, x1 + over, 0f, x1, h, x0, h);
            }

            internal void Disc(Element e, Color32 color, float cx, float cy, float radius)
            {
                const int sides = 72;
                int first = points.Count;
                for (int i = 0; i < sides; i++)
                {
                    float a = i * Mathf.PI * 2f / sides;
                    Point(e, color, cx + radius * Mathf.Cos(a), cy + radius * Mathf.Sin(a));
                }
                Fan(first, sides);
            }

            // A square on its corner.
            internal void Diamond(Element e, Color32 color, float cx, float cy, float reach)
            {
                Polygon(e, color, cx, cy - reach, cx + reach, cy, cx, cy + reach, cx - reach, cy);
            }

            // The seam of a ball: a curve from angle a0 to a1 with stitches.
            internal void Seam(Element e, Color32 color, float cx, float cy, float radius, float a0, float a1, float width, float length, int stitches)
            {
                const int parts = 64;
                int first = points.Count;
                for (int i = 0; i <= parts; i++)
                {
                    float k = i / (float)parts, a = Mathf.Lerp(a0, a1, k);
                    Point(e, color, cx + (radius - width * 0.5f) * Mathf.Cos(a), cy + (radius - width * 0.5f) * Mathf.Sin(a), k);
                    Point(e, color, cx + (radius + width * 0.5f) * Mathf.Cos(a), cy + (radius + width * 0.5f) * Mathf.Sin(a), k);
                }
                for (int i = 0; i < parts; i++)
                {
                    int at = first + i * 2;
                    triangles.AddRange(new[] { at, at + 1, at + 3, at, at + 3, at + 2 });
                }
                float side = Mathf.Sign(a1 - a0), thick = width * 0.36f;
                for (int i = 0; i < stitches; i++)
                {
                    float k = (i + 0.5f) / stitches, a = Mathf.Lerp(a0, a1, k);
                    var from = new Vector2(cx + radius * Mathf.Cos(a), cy + radius * Mathf.Sin(a));
                    foreach (float turn in new[] { 0.98f, -0.98f })
                    {
                        float b = a + side * Mathf.PI * 0.5f + turn;
                        var along = new Vector2(Mathf.Cos(b), Mathf.Sin(b));
                        var across = new Vector2(-along.y, along.x) * thick;
                        var to = from + along * (length + thick);
                        int at = points.Count;
                        Point(e, color, from.x - across.x, from.y - across.y, k);
                        Point(e, color, from.x + across.x, from.y + across.y, k);
                        Point(e, color, to.x + across.x, to.y + across.y, k);
                        Point(e, color, to.x - across.x, to.y - across.y, k);
                        Fan(at, 4);
                    }
                }
            }

            private static float Random(int i)
            {
                double x = Math.Sin(i * 127.1 + 11.7) * 43758.5453;
                return (float)(x - Math.Floor(x));
            }

            // Falls from the row's "shown from" on.
            internal void Confetti(Element e, int count, float size, params Color32[] palette)
            {
                e.Pieces(size);
                for (int i = 0; i < count; i++)
                {
                    var piece = new Vector4(Random(i + 500) * half.x * 2f - half.x, Random(i) * 1.6f, 150f + Random(i + 900) * 130f, i);
                    float turn = (2f + Random(i + 40) * 3f) * (i % 2 == 1 ? 1f : -1f), flutter = 4f + Random(i + 70) * 4f;
                    float s = size * (0.6f + Random(i + 300) * 0.7f);
                    int first = points.Count, sides = i % 3 == 0 ? 14 : 4;
                    for (int k = 0; k < sides; k++)
                    {
                        float a = k * Mathf.PI * 2f / sides;
                        var corner = sides == 4
                            ? new Vector2(k == 0 || k == 3 ? -s * 0.5f : s * 0.5f, k < 2 ? -s * 0.32f : s * 0.32f)
                            : new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * s * 0.5f;
                        Point(e, palette[i % palette.Length], half.x, half.y, 0f, 1f, piece, new Vector4(turn, flutter, corner.x, corner.y));
                    }
                    Fan(first, sides);
                }
            }

            internal Mesh ToMesh(string name)
            {
                var mesh = new Mesh { name = name };
                if (points.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(points);
                mesh.SetColors(colors);
                mesh.SetUVs(0, elements);
                mesh.SetUVs(1, pieces);
                mesh.SetUVs(2, corners);
                mesh.SetTriangles(triangles, 0);
                mesh.bounds = new Bounds(Vector3.zero, new Vector3(half.x * 2f, half.y * 2f, 2f));
                return mesh;
            }
        }

        // ---- A movie ----

        private enum Side { Left, Middle, Right }

        // The texts of the introductions (BackScreenIntroBehaviour.Label*) count from here.
        private const int IntroLabels = 1000;

        // How a text comes in: the letters of our own fixed words are cut close; names may be in any script.
        private enum Kind { Word, Name, Rich }

        private sealed class Movie
        {
            internal readonly string Name;
            internal readonly int Screen;
            internal readonly float W, H;
            internal readonly GameObject Object;
            internal readonly Shapes Shapes;
            private readonly Studio studio;

            internal Movie(Studio studio, int movie, string name, float seconds)
            {
                this.studio = studio;
                Name = name;
                Screen = BackScreenMovieBehaviour.ScreenOf(movie);
                W = ScreenSizes[Screen].x;
                H = ScreenSizes[Screen].y;
                Shapes = new Shapes(Screen);
                Object = Child(studio.Screens[Screen], name);
                Clear(Object.transform);
                studio.Movies[movie] = Object;
                studio.Seconds[movie] = seconds;
            }

            internal Element New() => studio.NewShape(Screen);
            internal Wipe Wipe(float open0, float open1, float close0 = 1000f, float close1 = 1001f) => studio.NewWipe(Screen, open0, open1, close0, close1);

            // Our fixed words and the names on them: Archivo (display) or Barlow. fit: the widest it may become.
            internal Element Text(string name, int label, string text, bool display, float size, float x, float cy, Side side, Color32 color,
                Kind kind = Kind.Word, float fit = 0f, float spacing = 0f, Transform parent = null)
            {
                var element = studio.NewText(Screen);
                var go = new GameObject(name);
                go.transform.SetParent(parent != null ? parent : Object.transform, false);
                var tmp = go.AddComponent<TextMeshPro>();
                tmp.font = display ? studio.DisplayFont : studio.TextFont;
                tmp.fontSharedMaterial = display ? studio.DisplayMaterial : studio.TextMaterial;
                tmp.isOrthographic = true;
                tmp.richText = kind == Kind.Rich;
                tmp.enableWordWrapping = false;
                tmp.overflowMode = TextOverflowModes.Overflow;
                tmp.alignment = side == Side.Left ? TextAlignmentOptions.CaplineLeft : side == Side.Right ? TextAlignmentOptions.CaplineRight : TextAlignmentOptions.Capline;
                tmp.margin = Vector4.zero;
                tmp.fontSize = size;
                if (fit > 0f)
                {
                    tmp.fontSizeMax = size;
                    tmp.fontSizeMin = size * 0.3f;
                    tmp.enableAutoSizing = true;
                }
                // Bold only for the letters of the client's own fonts (Japanese names); ours is bold already.
                tmp.fontStyle = kind == Kind.Word ? FontStyles.Normal : FontStyles.Bold;
                tmp.characterSpacing = spacing - (kind == Kind.Word || display ? 0f : studio.TextFont.boldSpacing);
                tmp.color = new Color32(color.r, color.g, color.b, (byte)element.Row);
                tmp.raycastTarget = false;
                float width = fit > 0f ? fit : 4000f, height = size * 2f;
                float left = (side == Side.Left ? x : side == Side.Right ? x - width : x - width * 0.5f) - W * 0.5f;
                float foot = H * 0.5f - cy - height * 0.5f;
                var rect = tmp.rectTransform;
                rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(-left / width, -foot / height);
                rect.sizeDelta = new Vector2(width, height);
                rect.localScale = Vector3.one;
                rect.localRotation = Quaternion.identity;
                rect.anchoredPosition3D = new Vector3(0f, 0f, -1f);
                tmp.text = text;
                Dress(go.GetComponent<MeshRenderer>(), 3);
                if (label >= IntroLabels) studio.Intros[label - IntroLabels] = tmp;
                else if (label >= 0) studio.Labels[label] = tmp;
                return element;
            }

            // Letters that come up from t0 on.
            internal Element Rising(string name, int label, string text, bool display, float size, float x, float cy, Side side, Color32 color, float t0,
                Kind kind = Kind.Word, float fit = 0f, float spacing = 0f, float step = 0.028f, float duration = 0.42f)
            {
                var element = Text(name, label, text, display, size, x, cy, side, color, kind, fit, spacing);
                bool word = kind == Kind.Word;
                float cap = display ? 0.686f : 0.7f;
                return element.Band(cy, size * (word ? cap * 0.5f + 0.08f : 0.62f)).Rise(t0, step, duration, size * (word ? cap * 1.25f : 1.25f));
            }

            internal void Finish()
            {
                studio.Flat(Object, Shapes, Name, 1);
                Object.SetActive(false);
            }

            // A part that is shown only in one of the movie's variants.
            internal GameObject Variant(string name, Shapes shapes)
            {
                var go = Child(Object.transform, name);
                go.transform.localPosition = new Vector3(0f, 0f, -0.5f);
                if (shapes != null) studio.Flat(go, shapes, Name + name, 2);
                return go;
            }
        }

        private static void Dress(MeshRenderer renderer, int order)
        {
            renderer.sortingOrder = order;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        }

        // ---- The studio: what all movies share ----

        private sealed class Studio
        {
            internal readonly Transform[] Screens = new Transform[ScreenSizes.Length];
            internal readonly GameObject[] Movies = new GameObject[BackScreenMovieBehaviour.MovieCount];
            internal readonly float[] Seconds = new float[BackScreenMovieBehaviour.MovieCount];
            internal readonly TextMeshPro[] Labels = new TextMeshPro[BackScreenMovieBehaviour.LabelCount];
            internal GameObject ChangeMiddle, ChangeAfter;
            internal readonly TextMeshPro[] Intros = new TextMeshPro[BackScreenIntroBehaviour.LabelCount];
            internal readonly GameObject[] IntroParts = new GameObject[2 * BackScreenIntroBehaviour.PartCount];
            internal readonly MeshRenderer[] Pictures = new MeshRenderer[2];
            internal MeshFilter Tiles;
            internal TMP_FontAsset DisplayFont, TextFont;
            internal Material FlatMaterial, DisplayMaterial, TextMaterial, PictureMaterial;
            private readonly List<float[]> texts = new List<float[]> { new float[Columns * 4] };
            private readonly List<float[]> shapes = new List<float[]>();
            private readonly HashSet<string> meshes = new HashSet<string>();

            internal Element NewText(int screen)
            {
                var element = new Element(texts.Count, screen);
                if (element.Row >= FirstShapeRow) throw new InvalidOperationException("Too many texts for one motion table");
                texts.Add(element.V);
                return element;
            }

            internal Element NewShape(int screen)
            {
                var element = new Element(FirstShapeRow + shapes.Count, screen);
                shapes.Add(element.V);
                return element;
            }

            internal Wipe NewWipe(int screen, float open0, float open1, float close0, float close1)
            {
                var wipe = new Wipe(FirstShapeRow + shapes.Count, screen, open0, open1, close0, close1);
                shapes.Add(wipe.V);
                return wipe;
            }

            internal void Flat(GameObject go, Shapes drawn, string name, int order)
            {
                var filter = Component<MeshFilter>(go);
                filter.sharedMesh = SaveMesh(drawn.ToMesh(name));
                var renderer = Component<MeshRenderer>(go);
                renderer.sharedMaterial = FlatMaterial;
                Dress(renderer, order);
                meshes.Add(name);
            }

            internal MeshRenderer PictureOn(GameObject go, Shapes drawn, string name)
            {
                Flat(go, drawn, name, 2);
                go.transform.localPosition = new Vector3(0f, 0f, -0.25f);
                var renderer = go.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = PictureMaterial;
                renderer.sortingOrder = 3;
                return renderer;
            }

            internal Texture2D Table()
            {
                int rows = FirstShapeRow + shapes.Count;
                var pixels = new Color[Columns * rows];
                for (int row = 0; row < rows; row++)
                {
                    float[] v = row < texts.Count ? texts[row] : row >= FirstShapeRow ? shapes[row - FirstShapeRow] : null;
                    if (v == null) continue;
                    for (int c = 0; c < Columns; c++) pixels[row * Columns + c] = new Color(v[c * 4], v[c * 4 + 1], v[c * 4 + 2], v[c * 4 + 3]);
                }
                var texture = new Texture2D(Columns, rows, TextureFormat.RGBAFloat, false, true)
                {
                    name = "BackScreenMovieMotion", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, anisoLevel = 0
                };
                texture.SetPixels(pixels);
                texture.Apply(false, false);
                return Save(texture, MotionPath);
            }

            internal void RemoveOldMeshes()
            {
                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(MeshPath))
                    if (asset is Mesh mesh && !AssetDatabase.IsMainAsset(mesh) && !meshes.Contains(mesh.name)) Object.DestroyImmediate(mesh, true);
            }
        }

        // ---- The movies ----

        private static void DrawHit(Studio studio)
        {
            var m = new Movie(studio, BackScreenMovieBehaviour.MovieHit, "Hit", 2.9f);
            float w = m.W, h = m.H;
            var wipe = m.Wipe(0f, 0.42f, 2.5f, 2.9f).Left(Slant, -h * 0.3f, 0f, w + h * 0.3f).Right(Slant, -h * 0.3f, w + h * 0.3f, 0f);
            m.Shapes.Rect(m.New().Inside(wipe), Cyan, 0f, 0f, w, h);
            var stripes = m.New().Inside(wipe).Loop(90f, 210f, 0f);
            for (float x = -h - 210f; x < w + h; x += 210f) m.Shapes.Slab(stripes, Hex(0x5fccec), x, x + 86f);
            m.Shapes.Slab(m.New().Inside(wipe).Arrive(0.5f, 0.95f, Out, w + h * 0.3f - 968f), Ink, 968f, w + 200f);
            m.Shapes.Disc(m.New().Arrive(0f, 0.42f, InOut, -(w + 150f)).Move(0f, 0.42f, Linear, 0f, -h * 0.52f).Shown(0f, 0.42f), White, w + 140f, h * 0.82f, 44f);
            m.Rising("Hit", -1, "HIT!", true, 348f, 64f, h * 0.5f, Side.Left, Ink, 0.22f, spacing: -1f).Inside(wipe);
            m.Rising("Name", BackScreenMovieBehaviour.LabelHitName, "", false, 150f, 1120f, h * 0.43f, Side.Left, White, 0.72f, Kind.Name, 540f).Inside(wipe);
            m.Rising("Info", BackScreenMovieBehaviour.LabelHitInfo, "", false, 62f, 1120f, h * 0.72f, Side.Left, Cyan, 0.86f, Kind.Rich, step: 0.012f).Inside(wipe);
            m.Finish();
        }

        private static void DrawStrikeout(Studio studio)
        {
            var m = new Movie(studio, BackScreenMovieBehaviour.MovieStrikeout, "Strikeout", 3.1f);
            float w = m.W, h = m.H;
            m.Shapes.Rect(m.New().Shown(0f, 0.9f), Ink, 0f, 0f, w, h);
            for (int i = 0; i < 3; i++)
            {
                float x = w * 0.5f + (i - 1) * 190f;
                m.Shapes.Disc(m.New().Shown(i * 0.14f, 0.9f).Grow(i * 0.14f, i * 0.14f + 0.22f, Back, 0f, 1f, x, h * 0.5f), Yellow, x, h * 0.5f, 66f);
            }
            var wipe = m.Wipe(0.5f, 0.9f, 2.7f, 3.1f).Rows(0f, 0f, h, h + 10f, 0f, 0f).Circle(w * 0.5f + 190f, h * 0.5f, 66f, 0.82f * w, 0f);
            m.Shapes.Rect(m.New().Inside(wipe).Shown(0.5f), Red, 0f, 0f, w, h);
            m.Shapes.Rect(m.New().Inside(wipe).Shown(0.5f).Edge(520f, w - 600f, 1.1f, 1.45f), Ink, 520f, h * 0.6f, w - 600f, h * 0.27f);
            m.Text("K", -1, "K", true, 430f, 250f, h * 0.5f, Side.Middle, Ink).Inside(wipe).Shown(0.72f).Grow(0.72f, 1.02f, Out, 1.9f, 1f, 250f, h * 0.5f);
            m.Rising("Strikeout", -1, "STRIKEOUT", true, 190f, 520f, h * 0.37f, Side.Left, Ink, 0.86f, fit: w - 618f).Inside(wipe);
            m.Text("Name", BackScreenMovieBehaviour.LabelStrikeoutName, "", false, 92f, 552f, h * 0.735f, Side.Left, White, Kind.Name, 560f)
                .Inside(wipe).Shown(0.5f).Edge(520f, w - 600f, 1.1f, 1.45f);
            m.Text("Speed", BackScreenMovieBehaviour.LabelStrikeoutSpeed, "", false, 78f, w - 112f, h * 0.735f, Side.Right, Yellow)
                .Inside(wipe).Shown(0.5f).Edge(520f, w - 600f, 1.1f, 1.45f);
            m.Finish();
        }

        private static void DrawRun(Studio studio)
        {
            var m = new Movie(studio, BackScreenMovieBehaviour.MovieRun, "Run", 3.2f);
            float w = m.W, h = m.H, cy = h * 0.5f;
            var wipe = m.Wipe(0f, 0.4f, 2.8f, 3.2f).Rows(0f, 0f, h, 0f, h, h);
            m.Shapes.Rect(m.New().Inside(wipe).Team(Own, TeamColorRules.RoleSurface), Gold, 0f, 0f, w, h);
            m.Shapes.Polygon(m.New().Inside(wipe).Grow(0.3f, 0.66f, Back, 0f, 1f, 250f, cy), White,
                100f, cy - 142.5f, 400f, cy - 142.5f, 400f, cy + 22.5f, 250f, cy + 150f, 100f, cy + 22.5f);
            m.Shapes.Slab(m.New().Inside(wipe).Arrive(0.7f, 1.12f, Out, w + h * 0.3f - 1150f), Ink, 1150f, w + 200f);
            m.Rising("Gain", BackScreenMovieBehaviour.LabelRunGain, "", true, 170f, 250f, cy - 22f, Side.Middle, Ink, 0.74f, fit: 280f, step: 0.05f).Inside(wipe);
            m.Rising("Word", BackScreenMovieBehaviour.LabelRunWord, "", true, 240f, 470f, cy, Side.Left, Ink, 0.5f, fit: 640f).Inside(wipe).Team(Own, TeamColorRules.RoleOnSurface);
            const float roll = 186.9f, reach = 77.25f;
            for (int team = 0; team < RosterRules.TeamCount; team++)
            {
                float y = h * (team == RosterRules.TeamAway ? 0.3f : 0.7f);
                string side = team == RosterRules.TeamAway ? "Away" : "Home";
                m.Rising("Team" + side, BackScreenMovieBehaviour.LabelRunTeam + team, "", false, 72f, 1298f, y, Side.Left, White, 0.92f + team * 0.08f, Kind.Name, 262f, step: 0.012f)
                    .Inside(wipe);
                m.Text("Stands" + side, BackScreenMovieBehaviour.LabelRunStands + team, "", false, 178f, 1650f, y, Side.Middle, White, fit: 140f)
                    .Inside(wipe).Shown(0.95f).Arrive(0.95f, 1.3f, Out, 200f);
                m.Text("Before" + side, BackScreenMovieBehaviour.LabelRunBefore + team, "", false, 178f, 1650f, y, Side.Middle, White, fit: 140f)
                    .Inside(wipe).Shown(0.95f).Arrive(0.95f, 1.3f, Out, 200f).Move(1.35f, 1.75f, InOut, 0f, -roll).Band(y, reach);
                m.Text("After" + side, BackScreenMovieBehaviour.LabelRunAfter + team, "", false, 178f, 1650f, y + roll, Side.Middle, White, fit: 140f)
                    .Inside(wipe).Shown(0.95f).Arrive(0.95f, 1.3f, Out, 200f).Move(1.35f, 1.75f, InOut, 0f, -roll).Band(y, reach);
            }
            m.Finish();
        }

        private static void DrawWalk(Studio studio)
        {
            var m = new Movie(studio, BackScreenMovieBehaviour.MovieWalk, "Walk", 3.1f);
            float w = m.W, h = m.H, cx = 260f, cy = h * 0.5f, r = 142f;
            m.Shapes.Rect(m.New().Shown(0f, 0.98f), Ink, 0f, 0f, w, h);
            for (int i = 0; i < 4; i++)
            {
                float x = w * 0.5f + (i - 1.5f) * 190f;
                m.Shapes.Disc(m.New().Shown(i * 0.13f, 0.98f).Grow(i * 0.13f, i * 0.13f + 0.22f, Back, 0f, 1f, x, cy), BallGreen, x, cy, 66f);
            }
            var wipe = m.Wipe(0.62f, 0.98f, 2.7f, 3.1f).Left(0f, 0f, 0f, w).Right(0f, 0f, w, 0f);
            Element Shown() => m.New().Inside(wipe).Shown(0.62f);
            m.Shapes.Rect(Shown(), BallGreen, 0f, 0f, w, h);
            m.Shapes.Diamond(Shown(), Hex(0x2fae58), cx, cy, r);
            m.Shapes.Diamond(Shown(), White, cx + r, cy, 39.6f);
            m.Shapes.Diamond(Shown(), White, cx, cy - r, 39.6f);
            m.Shapes.Diamond(Shown(), White, cx - r, cy, 39.6f);
            m.Shapes.Diamond(m.New().Inside(wipe).Shown(1.75f), Gold, cx + r, cy, 39.6f);
            m.Shapes.Polygon(Shown(), White, cx - 27f, cy + r - 27f, cx + 27f, cy + r - 27f, cx + 27f, cy + r + 4f, cx, cy + r + 30f, cx - 27f, cy + r + 4f);
            m.Shapes.Disc(m.New().Inside(wipe).Shown(0.62f, 1.75f).Arrive(1.05f, 1.75f, InOut, -r, r), Ink, cx + r, cy, 26f);
            m.Shapes.Rect(Shown().Edge(520f, w - 600f, 1.05f, 1.4f), Ink, 520f, h * 0.63f, w - 600f, h * 0.25f);
            m.Rising("Walk", -1, "WALK", true, 226f, 520f, h * 0.37f, Side.Left, Ink, 0.82f).Inside(wipe);
            m.Text("Name", BackScreenMovieBehaviour.LabelWalkName, "", false, 92f, 552f, h * 0.755f, Side.Left, White, Kind.Name, 560f)
                .Inside(wipe).Shown(0.62f).Edge(520f, w - 600f, 1.05f, 1.4f);
            m.Text("Info", BackScreenMovieBehaviour.LabelWalkInfo, "", false, 62f, w - 112f, h * 0.757f, Side.Right, BallGreen, Kind.Rich)
                .Inside(wipe).Shown(0.62f).Edge(520f, w - 600f, 1.05f, 1.4f);
            m.Finish();
        }

        private static void DrawPlayBall(Studio studio)
        {
            var m = new Movie(studio, BackScreenMovieBehaviour.MoviePlayBall, "PlayBall", 5.4f);
            float w = m.W, h = m.H, x = w * 0.5f, cy = h * 0.5f;
            var teams = m.Wipe(0f, 0.5f).Left(Slant, x - h * 0.12f, -w * 0.62f, 0f).Right(Slant, x - h * 0.12f, w * 0.62f, 0f);
            var ball = m.Wipe(1.9f, 2.4f, 4.85f, 5.4f).Circle(x, cy, 104f, w * 0.53f, -(104f + w * 0.53f));
            m.Shapes.Rect(m.New().Inside(teams).Shown(0f, 2.4f).Team(Away, TeamColorRules.RolePanel), Panel, 0f, 0f, w, h);
            m.Shapes.Slab(m.New().Inside(teams).Shown(0f, 2.4f).Team(Home, TeamColorRules.RolePanel), Green, x - h * 0.12f, w + 300f);
            m.Shapes.Disc(m.New().Shown(0.55f, 2.4f).Grow(0.55f, 0.9f, Back, 0f, 1f, x, cy), Ivory, x, cy, 104f);
            m.Shapes.Rect(m.New().Inside(ball).Shown(1.9f), Ivory, 0f, 0f, w, h);
            m.Shapes.Seam(m.New().Inside(ball).Shown(1.9f).Drawn(2.2f, 3.1f), Seam, -775f, cy, 900f, -0.42f, 0.42f, 17f, 46f, 17);
            m.Shapes.Seam(m.New().Inside(ball).Shown(1.9f).Drawn(2.2f, 3.1f), Seam, w + 775f, cy, 900f, Mathf.PI + 0.42f, Mathf.PI - 0.42f, 17f, 46f, 17);
            m.Rising("Away", BackScreenMovieBehaviour.LabelPlayTeam + RosterRules.TeamAway, "", true, 190f, x * 0.5f + 10f, cy, Side.Middle, White, 0.45f, Kind.Name, 780f)
                .Inside(teams).Outside(ball).Shown(0f, 2.4f);
            m.Rising("Home", BackScreenMovieBehaviour.LabelPlayTeam + RosterRules.TeamHome, "", true, 190f, x * 1.5f - 10f, cy, Side.Middle, White, 0.55f, Kind.Name, 780f)
                .Inside(teams).Outside(ball).Shown(0f, 2.4f);
            m.Text("Versus", -1, "VS", true, 82f, x, cy, Side.Middle, Ink).Shown(0.6f, 1.9f).Grow(0.55f, 0.9f, Back, 0f, 1f, x, cy);
            m.Rising("PlayBall", -1, "PLAY BALL!", true, 244f, x, cy, Side.Middle, Ink, 2.35f, step: 0.04f, duration: 0.5f).Inside(ball);
            m.Finish();
        }

        private static void DrawChange(Studio studio)
        {
            var m = new Movie(studio, BackScreenMovieBehaviour.MovieChange, "Change", 4.4f);
            float w = m.W, h = m.H, cy = h * 0.5f;
            var wipe = m.Wipe(0f, 0.45f, 3.95f, 4.4f).Rows(0f, 0f, h, 0f, h, h);
            m.Shapes.Rect(m.New().Inside(wipe), Ink, 0f, 0f, w, h);
            m.Shapes.Rect(m.New().Inside(wipe).Team(Own, TeamColorRules.RoleSide), Green2, 0f, 0f, 560f, h);
            m.Shapes.Rect(m.New().Inside(wipe).Arrive(0.5f, 0.95f, Out, 660f), Panel, w - 620f, 0f, 620f, h);
            Element Turning() => m.New().Inside(wipe).Move(0.85f, 1.35f, InOut, 0f, -h).Team(Own, TeamColorRules.RoleOnSide);
            void Up(Shapes shapes, float y) => shapes.Polygon(Turning(), White, 96f, y + 52f, 156f, y - 52f, 216f, y + 52f);
            void Down(Shapes shapes, float y) => shapes.Polygon(Turning(), White, 96f, y - 52f, 216f, y - 52f, 156f, y + 52f);
            // Top to bottom of the same inning.
            var middle = new Shapes(m.Screen);
            Up(middle, cy);
            Down(middle, cy + h);
            studio.ChangeMiddle = m.Variant("Middle", middle);
            m.Text("Inning", BackScreenMovieBehaviour.LabelChangeInning, "", true, 350f, 385f, cy, Side.Middle, White, fit: 300f, parent: studio.ChangeMiddle.transform).Inside(wipe).Team(Own, TeamColorRules.RoleOnSide);
            // Bottom to the top of the next one.
            var after = new Shapes(m.Screen);
            Down(after, cy);
            Up(after, cy + h);
            studio.ChangeAfter = m.Variant("After", after);
            m.Text("Before", BackScreenMovieBehaviour.LabelChangeBefore, "", true, 350f, 385f, cy, Side.Middle, White, fit: 300f, parent: studio.ChangeAfter.transform)
                .Inside(wipe).Move(0.85f, 1.35f, InOut, 0f, -h).Team(Own, TeamColorRules.RoleOnSide);
            m.Text("After", BackScreenMovieBehaviour.LabelChangeAfter, "", true, 350f, 385f, cy + h, Side.Middle, White, fit: 300f, parent: studio.ChangeAfter.transform)
                .Inside(wipe).Move(0.85f, 1.35f, InOut, 0f, -h).Team(Own, TeamColorRules.RoleOnSide);
            m.Rising("AtBatWord", -1, "AT BAT", false, 58f, 640f, h * 0.2f, Side.Left, Quiet, 0.95f, spacing: 5f, step: 0.015f).Inside(wipe);
            m.Rising("AtBat", BackScreenMovieBehaviour.LabelChangeAtBat, "", true, 158f, 636f, h * 0.46f, Side.Left, Gold, 1.02f, Kind.Name, 860f).Inside(wipe).Team(Own, TeamColorRules.RoleAccent);
            m.Rising("Next", BackScreenMovieBehaviour.LabelChangeNext, "", false, 66f, 640f, h * 0.8f, Side.Left, White, 1.3f, Kind.Rich, 960f, step: 0.012f).Inside(wipe);
            for (int team = 0; team < RosterRules.TeamCount; team++)
            {
                float y = h * (team == RosterRules.TeamAway ? 0.3f : 0.7f);
                string side = team == RosterRules.TeamAway ? "Away" : "Home";
                m.Text("Team" + side, BackScreenMovieBehaviour.LabelChangeTeam + team, "", false, 78f, w - 560f, y, Side.Left, White, Kind.Name, 350f)
                    .Inside(wipe).Arrive(0.5f, 0.95f, Out, 660f);
                m.Text("Runs" + side, BackScreenMovieBehaviour.LabelChangeRuns + team, "", false, 176f, w - 60f, y, Side.Right, White, fit: 150f)
                    .Inside(wipe).Arrive(0.5f, 0.95f, Out, 660f);
            }
            studio.ChangeMiddle.SetActive(false);
            studio.ChangeAfter.SetActive(false);
            m.Finish();
        }

        private static void DrawHomeRun(Studio studio)
        {
            var m = new Movie(studio, BackScreenMovieBehaviour.MovieHomeRun, "HomeRun", 7.4f);
            float w = m.W, h = m.H;
            m.Shapes.Disc(m.New().Shown(0f, 0.95f).Arrive(0f, 0.62f, Linear, -(80f + w * 0.72f)).Move(0f, 0.62f, Arc, 0f, -h * 0.72f)
                .Grow(0f, 0.62f, Linear, 30f / 58f, 1f, w * 0.72f, h * 0.98f), White, w * 0.72f, h * 0.98f, 58f);
            var wipe = m.Wipe(0.55f, 0.95f, 6.85f, 7.4f).Left(Slant, -120f, 0f, w + 120f).Circle(w * 0.72f, h * 0.3f, 0f, w, 0f);
            var middle = m.Wipe(2.75f, 3.2f).Rows(h * 0.5f, -h * 0.5f, 0f, h * 0.5f, h * 0.5f, 0f);
            m.Shapes.Rect(m.New().Inside(wipe).Shown(0.55f).Team(Own, TeamColorRules.RoleSurface), Gold, 0f, 0f, w, h);
            m.Shapes.Rect(m.New().Inside(wipe).Shown(0.55f, 3.2f), Ink, 0f, h * 0.5f, w, h * 0.5f);
            m.Shapes.Rect(m.New().Inside(wipe, middle).Shown(2.75f).Team(Own, TeamColorRules.RoleSurface), Gold, 0f, 0f, w, h);
            var stripes = m.New().Inside(wipe, middle).Shown(2.75f).Loop(70f, 300f, 0f).Team(Own, TeamColorRules.RoleStripe);
            for (float x = -h - 300f; x < w + h; x += 300f) m.Shapes.Slab(stripes, Hex(0xffdc8a), x, x + 120f);
            m.Shapes.Confetti(m.New().Inside(wipe).Shown(3.1f), 90, 30f, White, Yellow, Cyan, Red);
            m.Shapes.Rect(m.New().Inside(wipe).Shown(2.9f).Edge(0f, w, 3.45f, 3.95f), Ink, 0f, h * 0.69f, w, h * 0.31f);
            const string word = "HOME RUN ";
            float period = Advance(studio.DisplayFont, word, 238f);
            var row = new StringBuilder();
            for (float x = -1.2f * period; x < w + period; x += period) row.Append(word);
            m.Text("RowUpper", -1, row.ToString(), true, 238f, 0f, h * 0.25f, Side.Left, Ink).Inside(wipe).Outside(middle).Shown(0.55f, 3.2f).Loop(-620f, period, 0.55f).Team(Own, TeamColorRules.RoleOnSurface);
            m.Text("RowLower", -1, row.ToString(), true, 238f, -1.2f * period, h * 0.75f, Side.Left, Gold).Inside(wipe).Outside(middle).Shown(0.55f, 3.2f).Loop(620f, period, 0.55f).Team(Own, TeamColorRules.RoleAccent);
            m.Rising("HomeRun", -1, "HOME RUN!", true, 262f, 90f, h * 0.39f, Side.Left, Ink, 3f, step: 0.035f, duration: 0.5f).Inside(wipe).Team(Own, TeamColorRules.RoleOnSurface);
            m.Text("Name", BackScreenMovieBehaviour.LabelHomeRunName, "", false, 108f, 96f, h * 0.845f, Side.Left, White, Kind.Rich, 1230f)
                .Inside(wipe).Shown(2.9f).Edge(0f, w, 3.45f, 3.95f);
            m.Text("Kind", BackScreenMovieBehaviour.LabelHomeRunKind, "", true, 92f, w - 90f, h * 0.845f, Side.Right, Gold, fit: 780f)
                .Inside(wipe).Shown(2.9f).Edge(0f, w, 3.45f, 3.95f).Team(Own, TeamColorRules.RoleAccent);
            m.Finish();
        }

        private static void DrawFinal(Studio studio)
        {
            var m = new Movie(studio, BackScreenMovieBehaviour.MovieFinal, "Final", 8f);
            float w = m.W, h = m.H, x = w * 0.5f, cy = h * 0.5f, aside = x + 80f;
            var wipe = m.Wipe(0f, 0.5f, 7.5f, 8f).Left(Slant, -h * 0.3f, 0f, w + h * 0.3f).Right(Slant, -h * 0.3f, w + h * 0.3f, 0f);
            Element Winner(float from = 1.5f) => m.New().Inside(wipe).Shown(from).Arrive(1.5f, 2f, InOut, -x).Move(4.3f, 4.9f, InOut, aside);
            Element Arriving(Element e, float from) => e.Inside(wipe).Arrive(1.5f, 2f, InOut, from);
            m.Shapes.Rect(m.New().Inside(wipe), Ivory, 0f, 0f, w, h);
            m.Shapes.Slab(Winner().Team(Own, TeamColorRules.RolePanel), Green, -1600f, x - h * 0.12f);
            m.Shapes.Slab(Arriving(m.New(), x).Shown(1.5f, 4.9f).Move(4.3f, 4.9f, InOut, aside).Team(Other, TeamColorRules.RolePanel), Panel, x - h * 0.12f, w + 400f);
            m.Shapes.Confetti(m.New().Inside(wipe).Shown(4.8f), 90, 28f, Yellow, Cyan, Red);
            m.Shapes.Rect(m.New().Inside(wipe).Shown(4.3f).Edge(w - 500f, 500f, 4.6f, 5f), Ivory, w - 453f, cy - 11f, 96f, 22f);
            DrawFinalWord(m, wipe);
            const float small = 123.3f;
            Arriving(m.Text("Winner", BackScreenMovieBehaviour.LabelFinalWinner, "", true, small, 90f, cy, Side.Left, White, Kind.Name, 700f), -x)
                .Shown(1.5f).Grow(4.3f, 4.9f, InOut, 1f, 236f / small, 90f, cy).Move(4.3f, 4.9f, InOut, 0f, h * 0.12f);
            Arriving(m.Text("WinnerRuns", BackScreenMovieBehaviour.LabelFinalWinnerRuns, "", false, 330f, x - 190f, cy, Side.Middle, Gold, fit: 250f), -x)
                .Shown(1.5f).Grow(4.3f, 4.9f, InOut, 1f, 360f / 330f, x - 190f, cy).Move(4.3f, 4.9f, InOut, x - 430f).Team(Own, TeamColorRules.RoleAccent);
            Arriving(m.Text("Loser", BackScreenMovieBehaviour.LabelFinalLoser, "", true, 150f, x + 330f, cy, Side.Left, White, Kind.Name, 700f), x)
                .Shown(1.5f, 4.9f).Move(4.3f, 4.9f, InOut, aside);
            Arriving(m.Text("LoserRuns", BackScreenMovieBehaviour.LabelFinalLoserRuns, "", false, 330f, x + 170f, cy, Side.Middle, White, fit: 250f), x)
                .Shown(1.5f, 4.9f).Move(4.3f, 4.9f, InOut, aside);
            m.Text("Result", BackScreenMovieBehaviour.LabelFinalResult, "", false, 360f, w - 190f, cy, Side.Middle, Ivory, fit: 273f)
                .Inside(wipe).Shown(4.3f).Edge(w - 500f, 500f, 4.6f, 5f);
            m.Rising("WinnerWord", -1, "WINNER", true, 84f, 94f, h * 0.24f, Side.Left, Gold, 4.7f, spacing: 4f).Inside(wipe).Team(Own, TeamColorRules.RoleAccent);
            m.Finish();
        }

        private static void DrawFinalWord(Movie m, Wipe wipe)
        {
            m.Rising("Final", -1, "FINAL", true, 330f, m.W * 0.5f, m.H * 0.5f, Side.Middle, Ink, 0.35f, step: 0.05f, duration: 0.5f)
                .Inside(wipe).Shown(0f, 2f).Leave(1.35f, 0.025f, 0.25f);
        }

        private static void DrawDraw(Studio studio)
        {
            var m = new Movie(studio, BackScreenMovieBehaviour.MovieDraw, "Draw", 6.5f);
            float w = m.W, h = m.H, x = w * 0.5f, cy = h * 0.5f;
            var wipe = m.Wipe(0f, 0.5f, 6f, 6.5f).Left(Slant, -h * 0.3f, 0f, w + h * 0.3f).Right(Slant, -h * 0.3f, w + h * 0.3f, 0f);
            Element Arriving(Element e, float from) => e.Inside(wipe).Shown(1.5f).Arrive(1.5f, 2f, InOut, from);
            m.Shapes.Rect(m.New().Inside(wipe), Ivory, 0f, 0f, w, h);
            m.Shapes.Slab(Arriving(m.New(), -x).Team(Away, TeamColorRules.RolePanel), Green, -400f, x - h * 0.12f);
            m.Shapes.Slab(Arriving(m.New(), x).Team(Home, TeamColorRules.RolePanel), Panel, x - h * 0.12f, w + 400f);
            m.Shapes.Disc(m.New().Inside(wipe).Shown(3.6f).Grow(3.6f, 3.95f, Back, 0f, 1f, x, cy).Team(Home, TeamColorRules.RoleAccent), Gold, x, cy, 130f);
            DrawFinalWord(m, wipe);
            for (int team = 0; team < RosterRules.TeamCount; team++)
            {
                bool away = team == RosterRules.TeamAway;
                string side = away ? "Away" : "Home";
                Arriving(m.Text("Team" + side, BackScreenMovieBehaviour.LabelDrawTeam + team, "", true, 150f, away ? 90f : x + 440f, cy, Side.Left, White, Kind.Name, 600f), away ? -x : x);
                Arriving(m.Text("Runs" + side, BackScreenMovieBehaviour.LabelDrawRuns + team, "", false, 330f, away ? x - 300f : x + 300f, cy, Side.Middle, White, fit: 220f), away ? -x : x);
            }
            m.Text("DrawWord", -1, "DRAW", true, 60f, x, cy, Side.Middle, Ink).Inside(wipe).Shown(3.65f).Grow(3.6f, 3.95f, Back, 0f, 1f, x, cy);
            m.Finish();
        }

        // ---- Introductions (BackScreenIntroBehaviour) ----

        private const float IntroSeconds = 4f, IntroPicture = 430f, IntroText = 478f;

        // What both have: the ground, the picture or the team's colour with a large letter, the stripe, the career, the
        // name beside it or over its place as well.
        private static Movie DrawIntro(Studio studio, bool pitching, out Wipe wipe, float right, float careerH)
        {
            int parts = pitching ? BackScreenIntroBehaviour.PartCount : 0;
            var m = new Movie(studio, pitching ? BackScreenMovieBehaviour.MoviePitcher : BackScreenMovieBehaviour.MovieBatter, pitching ? "Pitcher" : "Batter", IntroSeconds);
            float w = m.W, h = m.H;
            var all = m.Wipe(0f, 0.4f, IntroSeconds - 0.4f, IntroSeconds).Left(0f, 0f, 0f, w).Right(0f, 0f, w, 0f);
            wipe = all;
            Element In() => m.New().Inside(all);
            m.Shapes.Rect(In(), IntroInk, 0f, 0f, w, h);

            var shapes = new Shapes(m.Screen);
            shapes.Rect(In().Team(Own, TeamColorRules.RoleSurface), Gold, 0f, 0f, IntroPicture + 10f, h);
            if (!pitching) shapes.Rect(In().Team(Own, TeamColorRules.RoleSurface), Gold, IntroText, 44f, 96f, 76f);
            var with = studio.IntroParts[parts + BackScreenIntroBehaviour.PartPicture] = m.Variant("WithPicture", shapes);
            var picture = new Shapes(m.Screen);
            picture.Picture(In().Team(Own, TeamColorRules.RoleSurface), 0f, 0f, IntroPicture);
            studio.Pictures[pitching ? 1 : 0] = studio.PictureOn(Child(with.transform, "Picture"), picture, m.Name + "Picture");

            shapes = new Shapes(m.Screen);
            shapes.Rect(In().Team(Own, TeamColorRules.RoleSurface), Gold, 0f, 0f, IntroPicture + 10f, h);
            var plain = studio.IntroParts[parts + BackScreenIntroBehaviour.PartPlain] = m.Variant("WithoutPicture", shapes);
            m.Text("Large", pitching ? -1 : IntroLabels + BackScreenIntroBehaviour.LabelOrder + 1, pitching ? "P" : "", true, 330f, 220f, h * 0.5f, Side.Middle, Ink, fit: 400f, parent: plain.transform)
                .Inside(all).Team(Own, TeamColorRules.RoleOnSurface);

            float careerX = w - right - 10f - 310f, nameEnd = w - right - 20f;
            shapes = new Shapes(m.Screen);
            shapes.Rect(In(), IntroCareer, careerX, 0f, 310f, careerH);
            var career = studio.IntroParts[parts + BackScreenIntroBehaviour.PartCareer] = m.Variant("Career", shapes);
            m.Text("CareerWord", -1, "CAREER", false, 34f, careerX + 26f, 42f, Side.Left, Quiet, parent: career.transform).Inside(all);
            for (int i = 0; i < CareerStatsSourceBehaviour.MaxValues; i++)
            {
                float x = careerX + 26f + i % 2 * 144f, y = 110f + i / 2 * 100f;
                int at = (pitching ? CareerStatsSourceBehaviour.MaxValues : 0) + i;
                m.Text("CareerValue" + i, IntroLabels + BackScreenIntroBehaviour.LabelCareerValue + at, "", false, 54f, x, y, Side.Left, White, fit: 132f, parent: career.transform).Inside(all);
                m.Text("CareerCaption" + i, IntroLabels + BackScreenIntroBehaviour.LabelCareerCaption + at, "", false, 28f, x, y + 42f, Side.Left, Quiet, fit: 132f, parent: career.transform).Inside(all);
            }
            var wide = studio.IntroParts[parts + BackScreenIntroBehaviour.PartWide] = m.Variant("NameWide", null);
            int name = IntroLabels + (pitching ? BackScreenIntroBehaviour.LabelPitcherName : BackScreenIntroBehaviour.LabelName);
            float size = pitching ? 140f : 132f;
            m.Text("Name", name, "", false, size, IntroText, 215f, Side.Left, White, Kind.Name, nameEnd - IntroText, parent: wide.transform).Inside(all).Arrive(0.2f, 0.6f, Out, 160f);
            m.Text("NameBesideCareer", name + 1, "", false, size, IntroText, 215f, Side.Left, White, Kind.Name, careerX - 20f - IntroText, parent: career.transform).Inside(all).Arrive(0.2f, 0.6f, Out, 160f);
            return m;
        }

        private static void DrawBatter(Studio studio)
        {
            const float right = 300f;
            var m = DrawIntro(studio, false, out var wipe, right, 300f);
            float x = m.W - right;
            Transform Part(int part) => studio.IntroParts[part].transform;
            m.Text("Position", IntroLabels + BackScreenIntroBehaviour.LabelPosition, "", false, 54f, IntroText + 122f, 82f, Side.Left, Gold, fit: 480f, parent: Part(BackScreenIntroBehaviour.PartPicture))
                .Inside(wipe).Team(Own, TeamColorRules.RoleAccent);
            m.Text("Order", IntroLabels + BackScreenIntroBehaviour.LabelOrder, "", false, 60f, IntroText + 48f, 82f, Side.Middle, Ink, parent: Part(BackScreenIntroBehaviour.PartPicture))
                .Inside(wipe).Team(Own, TeamColorRules.RoleOnSurface);
            m.Text("Position", IntroLabels + BackScreenIntroBehaviour.LabelPosition + 1, "", false, 54f, IntroText, 82f, Side.Left, Gold, fit: 600f, parent: Part(BackScreenIntroBehaviour.PartPlain))
                .Inside(wipe).Team(Own, TeamColorRules.RoleAccent);

            var today = new Shapes(m.Screen);
            today.Rect(m.New().Inside(wipe), IntroSide, x, 0f, right, 300f);
            studio.IntroParts[BackScreenIntroBehaviour.PartToday] = m.Variant("Today", today);
            m.Text("TodayWord", -1, "TODAY", false, 36f, x + 28f, 46f, Side.Left, Quiet, parent: Part(BackScreenIntroBehaviour.PartToday)).Inside(wipe);
            m.Text("Average", IntroLabels + BackScreenIntroBehaviour.LabelAverage, "", false, 118f, x + 28f, 144f, Side.Left, Yellow, fit: 250f, parent: Part(BackScreenIntroBehaviour.PartToday)).Inside(wipe);
            m.Text("Totals", IntroLabels + BackScreenIntroBehaviour.LabelTotals, "", false, 44f, x + 28f, 244f, Side.Left, White, fit: 250f, parent: Part(BackScreenIntroBehaviour.PartToday)).Inside(wipe);

            // The plates' places and colours are written for each batter.
            var tiles = new Shapes(m.Screen);
            var row = m.New().Inside(wipe);
            for (int i = 0; i < TodayRecordBehaviour.MaxTiles; i++) tiles.Rect(row, IntroSide, IntroText, BackScreenIntroBehaviour.TileTop, 0f, BackScreenIntroBehaviour.TileHeight);
            studio.Tiles = m.Variant("Results", tiles).GetComponent<MeshFilter>();
            m.Text("ResultTexts", IntroLabels + BackScreenIntroBehaviour.LabelResults, "", false, BackScreenIntroBehaviour.TileSize, IntroText,
                BackScreenIntroBehaviour.TileTop + BackScreenIntroBehaviour.TileHeight * 0.5f, Side.Left, White, Kind.Rich).Inside(wipe);
            m.Finish();
        }

        private static void DrawPitcher(Studio studio)
        {
            const float right = 184f;
            var m = DrawIntro(studio, true, out var wipe, right, 280f);
            float x = m.W - right, middle = x + right * 0.5f;
            m.Text("NowPitching", -1, "NOW PITCHING", false, 54f, IntroText, 82f, Side.Left, Gold).Inside(wipe).Team(Own, TeamColorRules.RoleAccent);
            string[] captions = { "PITCHES", "STRIKEOUTS", "WALKS", "HITS", "RUNS" };
            float column = (x - IntroText - 20f) / captions.Length;
            for (int i = 0; i < captions.Length; i++)
            {
                float at = IntroText + (i + 0.5f) * column;
                m.Text("Number" + i, IntroLabels + BackScreenIntroBehaviour.LabelPitcherNumbers + i, "", false, 84f, at, 340f, Side.Middle, White, fit: column - 12f).Inside(wipe);
                m.Text("Caption" + i, -1, captions[i], false, 30f, at, 395f, Side.Middle, Quiet).Inside(wipe);
            }
            var top = new Shapes(m.Screen);
            top.Rect(m.New().Inside(wipe).Team(Own, TeamColorRules.RoleSurface), Gold, x, 0f, right, m.H);
            var part = studio.IntroParts[BackScreenIntroBehaviour.PartCount + BackScreenIntroBehaviour.PartToday] = m.Variant("TopSpeed", top);
            m.Text("TopWord", -1, "TOP", false, 40f, middle, 116f, Side.Middle, Ink, parent: part.transform).Inside(wipe).Team(Own, TeamColorRules.RoleOnSurface);
            m.Text("TopSpeed", IntroLabels + BackScreenIntroBehaviour.LabelTopSpeed, "", false, 112f, middle, 210f, Side.Middle, Ink, fit: 164f, parent: part.transform).Inside(wipe).Team(Own, TeamColorRules.RoleOnSurface);
            m.Text("Unit", -1, "km/h", false, 40f, middle, 302f, Side.Middle, Ink, parent: part.transform).Inside(wipe).Team(Own, TeamColorRules.RoleOnSurface);
            m.Finish();
        }

        // ---- Prefab ----

        private static void BuildPrefab()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) == null)
            {
                var empty = new GameObject(PrefabName);
                try { PrefabUtility.SaveAsPrefabAsset(empty, PrefabPath); }
                finally { Object.DestroyImmediate(empty); }
            }
            var root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                var studio = new Studio { DisplayFont = EnsureDisplayFont(), TextFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(TextFontPath) };
                if (studio.TextFont == null) throw new InvalidOperationException("No font at " + TextFontPath);
                studio.FlatMaterial = EnsureMaterial("MT_BackScreenMovieFlat", "VVBC/Back Screen Movie Flat", null);
                studio.DisplayMaterial = EnsureMaterial("MT_BackScreenMovieArchivo", "VVBC/Back Screen Movie Text", studio.DisplayFont);
                studio.PictureMaterial = EnsureMaterial("MT_BackScreenMoviePicture", "VVBC/Back Screen Movie Picture", null);
                studio.TextMaterial = EnsureMaterial("MT_BackScreenMovieBarlow", "VVBC/Back Screen Movie Text", studio.TextFont);
                for (int i = 0; i < ScreenNames.Length; i++)
                {
                    var screen = Child(root.transform, ScreenNames[i]).transform;
                    screen.localPosition = ScreenPlaces[i];
                    screen.localRotation = Quaternion.Euler(0f, 180f, 0f);
                    screen.localScale = Vector3.one * ScreenScales[i];
                    studio.Screens[i] = screen;
                }
                DrawHit(studio);
                DrawStrikeout(studio);
                DrawRun(studio);
                DrawWalk(studio);
                DrawPlayBall(studio);
                DrawChange(studio);
                DrawHomeRun(studio);
                DrawFinal(studio);
                DrawDraw(studio);
                DrawBatter(studio);
                DrawPitcher(studio);
                studio.RemoveOldMeshes();
                var table = studio.Table();
                foreach (var material in new[] { studio.FlatMaterial, studio.DisplayMaterial, studio.TextMaterial, studio.PictureMaterial })
                {
                    material.SetTexture("_Motion", table);
                    EditorUtility.SetDirty(material);
                }

                var udon = Find(root, MovieProgram) ?? AddUdon(root, MovieProgram, MatchFolder);
                Set(udon, "movies", studio.Movies);
                Set(udon, "seconds", studio.Seconds);
                Set(udon, "labels", studio.Labels);
                Set(udon, "changeMiddle", studio.ChangeMiddle);
                Set(udon, "changeAfter", studio.ChangeAfter);
                var adapterObject = Child(root.transform, AdapterName);
                var adapter = Find(adapterObject, AdapterProgram) ?? AddUdon(adapterObject, AdapterProgram, RuntimeFolder);
                Set(adapter, "movies", udon);
                var introObject = Child(root.transform, IntroName);
                var intros = Find(introObject, IntroProgram) ?? AddUdon(introObject, IntroProgram, RuntimeFolder);
                Set(intros, "parts", studio.IntroParts);
                Set(intros, "labels", studio.Intros);
                Set(intros, "pictureViews", studio.Pictures);
                Set(intros, "tiles", studio.Tiles);
                Set(udon, "intros", intros);
                UploadReadiness.ApplySuperSampledUi(root);
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                AssetDatabase.SaveAssets();
                Debug.Log("[VVBC] " + PrefabName + ".prefab: " + studio.Movies.Length + " movies, motion table " + table.width + " x " + table.height);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        // ---- Scene ----

        // The instance in the open scene and what it follows: the match, the roster, the team names, the umpire's
        // calls, the home run presentation and the main field's ball.
        private static void Connect(Scene scene)
        {
            GameObject instance = null;
            foreach (var top in scene.GetRootGameObjects()) if (top.name == PrefabName) instance = top;
            if (instance == null)
            {
                instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath), scene);
                Undo.RegisterCreatedObjectUndo(instance, "Build back screen movies");
            }
            var movies = Find(instance, MovieProgram);
            var adapter = Find(instance, AdapterProgram);
            var intros = Find(instance, IntroProgram);
            // An instance overrides the whole table, so it starts from the prefab's again.
            foreach (var udon in new[] { movies, adapter, intros })
                if (PrefabUtility.GetObjectOverrides(instance).Exists(o => o.instanceObject == udon)) PrefabUtility.RevertObjectOverride(udon, InteractionMode.AutomatedAction);
            SceneSet(movies, "match", InScene(scene, "MatchControllerBehaviour"));
            SceneSet(movies, "roster", InScene(scene, "RosterManagerBehaviour"));
            SceneSet(movies, "teamNames", InScene(scene, "MatchTeamMetadataBehaviour"));
            SceneSet(movies, "colors", InScene(scene, "StadiumColorsBehaviour"));
            SceneSet(intros, "match", InScene(scene, "MatchControllerBehaviour"));
            SceneSet(intros, "roster", InScene(scene, "RosterManagerBehaviour"));
            SceneSet(intros, "record", InScene(scene, nameof(TodayRecordBehaviour)));
            SceneSet(intros, "pictures", InScene(scene, nameof(PlayerPicturesBehaviour)));
            var ballObject = GameObject.Find(MainBallPath);
            SceneSet(adapter, "ball", ballObject != null ? Find(ballObject, "BallBehaviour") : null);
            SceneSet(InScene(scene, "UmpireCallBehaviour"), "movies", movies);
            var presentation = InScene(scene, "MatchPresentationBehaviour");
            var receivers = new List<UdonBehaviour>();
            // Read untyped: the table keeps the array as Component[], which a read as UdonBehaviour[] does not find.
            if (presentation != null && presentation.publicVariables.TryGetVariableValue("homeRunReceivers", out object value) && value is Component[] existing)
                foreach (var one in existing)
                    if (one is UdonBehaviour receiver && receiver != null && receiver != movies) receivers.Add(receiver);
            receivers.Add(movies);
            SceneSet(presentation, "homeRunReceivers", receivers.ToArray());
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[VVBC] " + scene.name + ": back screen movies connected (" + receivers.Count + " home run receivers, ball "
                + (ballObject != null ? "found" : "MISSING") + ")");
        }

        private static UdonBehaviour InScene(Scene scene, string program)
        {
            foreach (var top in scene.GetRootGameObjects())
            {
                var found = Find(top, program);
                if (found != null) return found;
            }
            Debug.LogWarning("[VVBC] back screen movies: no " + program + " in " + scene.name);
            return null;
        }

        private static void SceneSet(UdonBehaviour udon, string symbol, object value)
        {
            if (udon == null) return;
            Undo.RecordObject(udon, "VVBC back screen movie wiring");
            Set(udon, symbol, value);
            EditorUtility.SetDirty(udon);
            if (PrefabUtility.IsPartOfPrefabInstance(udon)) PrefabUtility.RecordPrefabInstancePropertyModifications(udon);
        }

        // ---- Assets ----

        // Kerning of the display font, thousandths of an em to the left (Archivo's own, capitals only).
        private const string Kerning = "AC30 AG30 AO30 AQ30 AT110 AU17 AV60 AW60 AX35 AY115 BV10 BW10 BX15 BY25 CA25 CT25 CV17 CW17 CX20 CY25 CZ25 DA30 DT30 "
            + "DV30 DW30 DX50 DY35 DZ10 EJ25 FA62 FJ90 FX45 FY40 FZ40 GV5 GW5 KA55 KC70 KG70 KJ55 KO70 KQ70 KT35 KV55 KW55 KX20 KY55 KZ10 LC40 LG40 LJ25 LO40 "
            + "LQ40 LT135 LU37 LV95 LW95 LX270 LY165 LZ25 OA30 OT30 OV30 OW30 OX50 OY35 OZ10 PA60 PJ75 PT10 PX60 PY40 PZ30 QA30 QT30 QV30 QW30 QX50 QY35 QZ10 "
            + "RJ35 RT10 RU2 RV5 RW5 RX25 RY25 SY50 TA110 TC30 TG30 TJ135 TO30 TQ30 TX25 TY20 TZ25 UA17 VA60 VC30 VG30 VJ115 VO30 VQ30 VX20 VY20 WA60 WC30 WG30 "
            + "WJ115 WO30 WQ30 WX20 WY20 XA35 XC50 XG50 XO50 XQ50 XT25 XV20 XW20 XY30 XZ20 YA115 YC35 YG35 YJ165 YO35 YQ35 YS50 YT20 YV20 YW20 YX30 ZC10 ZG10 "
            + "ZO10 ZQ10 ZT25 ZX20";

        private static TMP_FontAsset EnsureDisplayFont()
        {
            var existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(DisplayFontPath);
            if (existing != null) return existing;
            string path = DisplayFontFolder + "Archivo-SemiExpandedBlack.ttf";
            var source = AssetDatabase.LoadAssetAtPath<Font>(path);
            if (source == null) throw new InvalidOperationException("No font at " + path);
            var characters = new StringBuilder();
            for (char c = ' '; c <= '~'; c++) characters.Append(c);
            for (int size = 90; size >= 60; size -= 5)
            {
                var font = TMP_FontAsset.CreateFontAsset(source, size, 9, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, false);
                if (!font.TryAddCharacters(characters.ToString(), out string missing))
                {
                    Debug.Log("[VVBC] display font at " + size + ": no room for " + missing);
                    Object.DestroyImmediate(font);
                    continue;
                }
                font.name = Path.GetFileNameWithoutExtension(DisplayFontPath);
                font.boldStyle = 0f;
                font.boldSpacing = 0f;
                foreach (string pair in Kerning.Split(' '))
                {
                    uint first = font.characterLookupTable[pair[0]].glyphIndex, second = font.characterLookupTable[pair[1]].glyphIndex;
                    float advance = -int.Parse(pair.Substring(2)) * size / 1000f;
                    font.fontFeatureTable.glyphPairAdjustmentRecords.Add(new TMP_GlyphPairAdjustmentRecord(
                        new TMP_GlyphAdjustmentRecord(first, new TMP_GlyphValueRecord(0f, 0f, advance, 0f)),
                        new TMP_GlyphAdjustmentRecord(second, new TMP_GlyphValueRecord())));
                }
                font.fontFeatureTable.SortGlyphPairAdjustmentRecords();
                font.atlasPopulationMode = AtlasPopulationMode.Static;
                AssetDatabase.CreateAsset(font, DisplayFontPath);
                font.material.name = font.name + " Material";
                font.atlasTexture.name = font.name + " Atlas";
                AssetDatabase.AddObjectToAsset(font.material, font);
                AssetDatabase.AddObjectToAsset(font.atlasTexture, font);
                font.ReadFontAssetDefinition();
                EditorUtility.SetDirty(font);
                AssetDatabase.SaveAssets();
                return font;
            }
            throw new InvalidOperationException("The display font does not fit its atlas");
        }

        // How far a text of the font reaches when it is repeated.
        private static float Advance(TMP_FontAsset font, string text, float size)
        {
            float units = 0f;
            for (int i = 0; i < text.Length; i++)
            {
                uint glyph = font.characterLookupTable[text[i]].glyphIndex, next = font.characterLookupTable[text[(i + 1) % text.Length]].glyphIndex;
                units += font.characterLookupTable[text[i]].glyph.metrics.horizontalAdvance;
                foreach (var pair in font.fontFeatureTable.glyphPairAdjustmentRecords)
                    if (pair.firstAdjustmentRecord.glyphIndex == glyph && pair.secondAdjustmentRecord.glyphIndex == next)
                        units += pair.firstAdjustmentRecord.glyphValueRecord.xAdvance;
            }
            return units * size / font.faceInfo.pointSize * font.faceInfo.scale;
        }

        private static Material EnsureMaterial(string name, string shaderName, TMP_FontAsset font)
        {
            string path = MaterialFolder + name + ".mat";
            var shader = Shader.Find(shaderName);
            if (shader == null) throw new InvalidOperationException("No shader " + shaderName);
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            if (font != null)
            {
                material.SetTexture("_MainTex", font.atlasTexture);
                foreach (string property in new[] { "_GradientScale", "_TextureWidth", "_TextureHeight", "_ScaleRatioA", "_ScaleRatioB", "_ScaleRatioC" })
                    material.SetFloat(property, font.material.GetFloat(property));
            }
            EditorUtility.SetDirty(material);
            return material;
        }

        // Written over the asset of the same name, so that references to it stay.
        private static T Save<T>(T made, string path) where T : Object
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(made, path);
                return made;
            }
            EditorUtility.CopySerialized(made, existing);
            Object.DestroyImmediate(made);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        private static Mesh SaveMesh(Mesh made)
        {
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(MeshPath))
            {
                if (!(asset is Mesh existing) || existing.name != made.name) continue;
                EditorUtility.CopySerialized(made, existing);
                Object.DestroyImmediate(made);
                EditorUtility.SetDirty(existing);
                return existing;
            }
            // The file's main object takes the file's name, so it is an empty mesh of its own.
            if (AssetDatabase.LoadMainAssetAtPath(MeshPath) == null) AssetDatabase.CreateAsset(new Mesh(), MeshPath);
            AssetDatabase.AddObjectToAsset(made, MeshPath);
            return made;
        }

        // ---- Stills ----

        // The moments of the sample videos to compare with, one picture per movie and time.
        [MenuItem("VVBC/Match/Render Back Screen Movie Stills")]
        internal static void RenderStills()
        {
            string folder = Path.GetFullPath("Temp/BackScreenMovies");
            foreach (var (away, home) in StillPatterns)
                RenderStills(Path.Combine(folder, TeamColorRules.PatternName(away) + "-" + TeamColorRules.PatternName(home)), away, home);
            Debug.Log("[VVBC] back screen movie stills in " + folder);
        }

        // Away and home patterns (TeamColorRules) the stills are made for: the first ones of a new instance, light
        // and dark ones.
        private static readonly (int away, int home)[] StillPatterns = { (6, 0), (16, 17), (1, 13), (10, 2) };

        private static void RenderStills(string folder, int awayPattern, int homePattern)
        {
            Directory.CreateDirectory(folder);
            var scene = EditorSceneManager.NewPreviewScene();
            var host = new GameObject("Movie Preview") { hideFlags = HideFlags.HideAndDontSave };
            Vector4 held = Shader.GetGlobalVector(HoldGlobal), started = Shader.GetGlobalVector(BackScreenMovieBehaviour.StartGlobal);
            var colors = Shader.GetGlobalVectorArray(StadiumColorsBehaviour.TableGlobal);
            try
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath), scene);
                var view = host.AddComponent<BackScreenMovieBehaviour>();
                var udon = Find(instance, MovieProgram);
                CopyFields(udon, view);
                var intros = SampleIntros(host, Find(instance, IntroProgram));
                view.colors = host.AddComponent<StadiumColorsBehaviour>();
                view.colors.Take(awayPattern, homePattern);
                Shader.SetGlobalVectorArray(StadiumColorsBehaviour.TableGlobal, Array.ConvertAll(view.colors.shown, c => (Vector4)c));
                var cameraObject = new GameObject("Camera");
                SceneManager.MoveGameObjectToScene(cameraObject, scene);
                var camera = cameraObject.AddComponent<Camera>();
                camera.scene = scene;
                camera.enabled = false;
                camera.orthographic = true;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.05f, 0.07f, 0.08f);
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 20f;
                foreach (var (movie, times) in Stills)
                {
                    int screen = BackScreenMovieBehaviour.ScreenOf(movie);
                    for (int i = 0; i < view.movies.Length; i++) view.movies[i].SetActive(i == movie);
                    ShowSample(view, movie);
                    // The sample final is won by the away team; the other movies are the home team's.
                    float team = movie == BackScreenMovieBehaviour.MovieFinal ? RosterRules.TeamAway : RosterRules.TeamHome;
                    Shader.SetGlobalVector(BackScreenMovieBehaviour.StartGlobal, new Vector4(0f, 0f, team, team));
                    cameraObject.transform.SetPositionAndRotation(ScreenPlaces[screen] + Vector3.forward * 5f, Quaternion.Euler(0f, 180f, 0f));
                    camera.orthographicSize = ScreenSizes[screen].y * ScreenScales[screen] * 0.5f;
                    foreach (float time in times)
                    {
                        if (movie >= BackScreenMovieBehaviour.MovieBatter) ShowIntroSample(intros, movie == BackScreenMovieBehaviour.MoviePitcher, time);
                        view.CountAt(movie == BackScreenMovieBehaviour.MovieFinal ? movie : BackScreenMovieBehaviour.MovieDraw, time);
                        foreach (var label in instance.GetComponentsInChildren<TextMeshPro>()) label.ForceMeshUpdate(true, true);
                        Shader.SetGlobalVector(HoldGlobal, screen == 0 ? new Vector4(time + 1f, 0f) : new Vector4(0f, time + 1f));
                        Picture(camera, (int)ScreenSizes[screen].x, (int)ScreenSizes[screen].y,
                            Path.Combine(folder, view.movies[movie].name + "_" + time.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ".png"));
                    }
                }
            }
            finally
            {
                Shader.SetGlobalVector(HoldGlobal, held);
                Shader.SetGlobalVector(BackScreenMovieBehaviour.StartGlobal, started);
                // Unknown again (w = 0) when nothing had set them.
                Shader.SetGlobalVectorArray(StadiumColorsBehaviour.TableGlobal, colors ?? new Vector4[RosterRules.TeamCount * TeamColorRules.RoleCount]);
                Object.DestroyImmediate(host);
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static readonly (int movie, float[] times)[] Stills =
        {
            (BackScreenMovieBehaviour.MovieHit, new[] { 0.25f, 0.6f, 1.6f }),
            (BackScreenMovieBehaviour.MovieStrikeout, new[] { 0.45f, 0.75f, 1.8f }),
            (BackScreenMovieBehaviour.MovieRun, new[] { 0.4f, 1.2f, 2.2f }),
            (BackScreenMovieBehaviour.MovieWalk, new[] { 0.5f, 1.3f, 2.2f }),
            (BackScreenMovieBehaviour.MoviePlayBall, new[] { 0.3f, 1.4f, 2.15f, 4f }),
            (BackScreenMovieBehaviour.MovieChange, new[] { 0.3f, 1.1f, 3f }),
            (BackScreenMovieBehaviour.MovieHomeRun, new[] { 0.5f, 1.8f, 3f, 5f }),
            (BackScreenMovieBehaviour.MovieFinal, new[] { 1f, 3.4f, 4.6f, 6f }),
            (BackScreenMovieBehaviour.MovieDraw, new[] { 3f, 5f }),
            (BackScreenMovieBehaviour.MovieBatter, new[] { 0.3f, 2f, 2.1f, 2.2f }),
            (BackScreenMovieBehaviour.MoviePitcher, new[] { 0.3f, 2f, 2.1f, 2.2f }),
        };

        private static void ShowSample(BackScreenMovieBehaviour view, int movie)
        {
            const string away = "CLOUDS", home = "FORESTERS", batter = "AOI";
            string info = BackScreenMovieBehaviour.BattingInfo(3, RosterRules.RoleLF);
            switch (movie)
            {
                case BackScreenMovieBehaviour.MovieHit: view.ShowHit(batter, info); break;
                case BackScreenMovieBehaviour.MovieStrikeout: view.ShowStrikeout("CHIHIRO", 148); break;
                case BackScreenMovieBehaviour.MovieRun: view.ShowRun(away, home, 3, 3, 1, 2); break;
                case BackScreenMovieBehaviour.MovieWalk: view.ShowWalk(batter, info); break;
                case BackScreenMovieBehaviour.MoviePlayBall: view.ShowPlayBall(away, home); break;
                case BackScreenMovieBehaviour.MovieChange:
                    view.ShowChange(5, MatchRules.HalfBottom, home, BackScreenMovieBehaviour.NextBatter(4, "KAITO") + "<space=62>"
                        + BackScreenMovieBehaviour.NextBatter(5, "SUBARU") + "<space=62>" + BackScreenMovieBehaviour.NextBatter(6, "MIZUKI"), away, home, 3, 1);
                    break;
                case BackScreenMovieBehaviour.MovieHomeRun: view.ShowHomeRun(batter, info, BackScreenMovieBehaviour.HomeRunKind(3)); break;
                case BackScreenMovieBehaviour.MovieFinal: view.ShowFinal(away, home, 5, 2); break;
                case BackScreenMovieBehaviour.MovieDraw: view.ShowDraw(away, home, 4, 4); break;
            }
        }

        // An introduction with a day behind it: Aoi's three plate appearances against Chihiro.
        private static BackScreenIntroBehaviour SampleIntros(GameObject host, UdonBehaviour udon)
        {
            var intros = host.AddComponent<BackScreenIntroBehaviour>();
            CopyFields(udon, intros);
            var record = intros.record = host.AddComponent<TodayRecordBehaviour>();
            record.complete = true;
            record.lastPa = 3;
            int[] results = { BroadcastRules.ResultHomeRun, BroadcastRules.ResultFlyOut, BroadcastRules.ResultStrikeout };
            for (int i = 0; i < results.Length; i++)
            {
                int at = (i + 1) * TodayRecordBehaviour.PaStride;
                record.pas[at] = 1;
                record.pas[at + 1] = 2;
                record.pas[at + 2] = (byte)(results[i] * 16 + (i == 0 ? 2 : 0));
            }
            record.counts[TodayRecordBehaviour.CountStride + TodayRecordBehaviour.CountRuns] = 2;
            record.counts[TodayRecordBehaviour.CountStride + TodayRecordBehaviour.CountKmh] = 148;
            return intros;
        }

        // By time: 2 s a picture, 2.1 s none, 2.2 s a picture, a long name and a career.
        private static void ShowIntroSample(BackScreenIntroBehaviour intros, bool pitching, float time)
        {
            bool career = time > 2.15f, plain = !career && time > 2.05f;
            string[] captions = pitching ? new[] { "GAMES", "SO", "BB", "TOP" } : new[] { "AVG", "HR", "RBI", "OPS" };
            string[] values = pitching ? new[] { "14", "96", "21", "151" } : new[] { ".312", "12", "41", ".905" };
            intros.WriteCareer(pitching, career ? values.Length : 0, captions, values);
            var picture = plain ? null : Texture2D.grayTexture;
            if (pitching) intros.Write(true, "CHIHIRO", 0, RosterRules.RoleP, 2, true, 86, picture);
            else intros.Write(false, career ? "MaximilianTheLeftFielder" : "AOI", 4, RosterRules.Role1B, plain ? 3 : 1, true, -1, picture);
        }

        private static void CopyFields(UdonBehaviour from, Component to)
        {
            foreach (var field in to.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
            {
                if (!from.publicVariables.TryGetVariableValue(field.Name, out object value) || value == null) continue;
                // The table keeps an array of components as Component[].
                if (!field.FieldType.IsInstanceOfType(value) && value is Array items && field.FieldType.IsArray)
                {
                    var typed = Array.CreateInstance(field.FieldType.GetElementType(), items.Length);
                    Array.Copy(items, typed, items.Length);
                    value = typed;
                }
                if (field.FieldType.IsInstanceOfType(value)) field.SetValue(to, value);
            }
        }

        private static void Picture(Camera camera, int width, int height, string path)
        {
            var target = RenderTexture.GetTemporary(new RenderTextureDescriptor(width, height, RenderTextureFormat.ARGB32, 24) { sRGB = true, msaaSamples = 4 });
            var active = RenderTexture.active;
            camera.targetTexture = target;
            camera.aspect = width / (float)height;
            camera.Render();
            RenderTexture.active = target;
            var picture = new Texture2D(width, height, TextureFormat.RGB24, false);
            picture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
            RenderTexture.active = active;
            camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(target);
            File.WriteAllBytes(path, picture.EncodeToPNG());
            Object.DestroyImmediate(picture);
        }

        // ---- Helpers ----

        private static GameObject Child(Transform parent, string name)
        {
            var found = parent.Find(name);
            if (found != null) return found.gameObject;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go;
        }

        private static void Clear(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--) Object.DestroyImmediate(parent.GetChild(i).gameObject);
            parent.gameObject.SetActive(true);
        }

        private static T Component<T>(GameObject go) where T : Component
        {
            // Not ??: a missing component is Unity's fake null in the Editor.
            var component = go.GetComponent<T>();
            return component != null ? component : go.AddComponent<T>();
        }

        private static UdonBehaviour Find(GameObject root, string program)
        {
            if (root == null) return null;
            foreach (var u in root.GetComponentsInChildren<UdonBehaviour>(true))
                if (u.programSource != null && u.programSource.name == program) return u;
            return null;
        }

        private static UdonBehaviour AddUdon(GameObject go, string className, string folder)
        {
            var program = UmpireConsoleBuilder.EnsureProgram(className, folder);
            var udon = go.AddComponent<UdonBehaviour>();
            udon.programSource = program;
            var so = new SerializedObject(udon);
            so.FindProperty("serializedProgramAsset").objectReferenceValue = program.SerializedProgramAsset;
            so.ApplyModifiedPropertiesWithoutUndo();
            // Local only: the component's own default (Unknown) is run as Continuous.
            udon.SyncMethod = Networking.SyncType.None;
            return udon;
        }

        private static void Set(UdonBehaviour udon, string symbol, object value) => UmpireConsoleBuilder.Set(udon, symbol, value);
    }}
