using System.Collections.Generic;
using System.IO;
using TsukimiCode.UdonTools.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using VRC.Udon;

namespace VVBC.Editor
{
    // Base touch shapes and highlights (docs/development/player-event-collector.md, Bases). Each
    // base's touch volume takes the base's own shape (1B-3B: an 18 in square turned 45 degrees;
    // Home: the 17 in pentagon, point toward +Z) and its Highlight becomes a flat outline on the
    // ground around the base. The meshes are generated into the package; the scene's Bases layout
    // (Home / 1B / 2B / 3B, each with TouchBox and Highlight) is updated in place.
    internal static class BaseShapeBuilder
    {
        private const string MeshFolder = "Packages/org.vvbc.core/Runtime/Meshes";
        private const string SquareOutlinePath = MeshFolder + "/BaseOutlineSquare.asset";
        private const string HomeOutlinePath = MeshFolder + "/BaseOutlineHome.asset";
        private const string HomeTouchPath = MeshFolder + "/BaseTouchHome.asset";

        private const float BaseSide = 0.4572f;     // 18 in
        private const float HomeWidth = 0.4318f;    // 17 in
        private const float TouchHeight = 0.25f;
        private const float OutlineGap = 0.02f;     // from the base's edge to the outline
        private const float OutlineWidth = 0.05f;
        private const float OutlineLift = 0.005f;   // above the ground, against z-fighting

        [MenuItem("Tools/VVBC/Bases/Apply Base Shapes In Open Scene")]
        private static void ApplyInOpenScene()
        {
            Mesh square = SaveMesh(SquareOutlinePath, Outline(Square(BaseSide), "BaseOutlineSquare"));
            Mesh homeOutline = SaveMesh(HomeOutlinePath, Outline(HomePlate(HomeWidth), "BaseOutlineHome"));
            Mesh homeTouch = SaveMesh(HomeTouchPath, Prism(HomePlate(HomeWidth), TouchHeight, "BaseTouchHome"));

            int applied = 0;
            Scene scene = SceneManager.GetActiveScene();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (UdonBehaviour zone in root.GetComponentsInChildren<UdonBehaviour>(true))
                {
                    if (!(zone.programSource is TsukimiProgramAsset asset) || asset.name != "BaseZoneBehaviour") continue;
                    int index = UdonFields.Read(zone, "baseIndex", -1);
                    if (index < 0 || index > 3)
                    {
                        Debug.LogWarning("[VVBC] Base zone without a valid baseIndex: " + zone.name, zone);
                        continue;
                    }
                    ApplyZone(zone, index == 0, homeTouch);
                    Transform highlight = zone.transform.parent != null ? zone.transform.parent.Find("Highlight") : null;
                    if (highlight != null) ApplyHighlight(highlight, index == 0 ? homeOutline : square, index == 0);
                    else Debug.LogWarning("[VVBC] No Highlight beside base zone " + zone.name, zone);
                    applied++;
                }
            }
            if (applied > 0) EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[VVBC] Base shapes applied to " + applied + " base(s) in " + scene.name + ".");
        }

        private static void ApplyZone(UdonBehaviour zone, bool home, Mesh homeTouch)
        {
            GameObject go = zone.gameObject;
            Transform t = go.transform;
            Undo.RecordObject(t, "Apply Base Shapes");
            t.localRotation = home ? Quaternion.identity : Quaternion.Euler(0f, 45f, 0f);
            t.localScale = Vector3.one;

            BoxCollider box = go.GetComponent<BoxCollider>();
            if (box == null) box = Undo.AddComponent<BoxCollider>(go);
            Undo.RecordObject(box, "Apply Base Shapes");
            float side = home ? HomeWidth : BaseSide;
            box.size = new Vector3(side, TouchHeight, side);
            box.center = new Vector3(0f, TouchHeight * 0.5f, 0f);
            box.isTrigger = true;
            box.enabled = !home;   // Home: geometry only, the pentagon MeshCollider takes the capsule

            MeshCollider mesh = go.GetComponent<MeshCollider>();
            if (home)
            {
                if (mesh == null) mesh = Undo.AddComponent<MeshCollider>(go);
                Undo.RecordObject(mesh, "Apply Base Shapes");
                mesh.sharedMesh = homeTouch;
                mesh.convex = true;
                mesh.isTrigger = true;
                mesh.enabled = true;
            }
            else if (mesh != null) Undo.DestroyObjectImmediate(mesh);

            UdonFields.Write(zone, "box", typeof(BoxCollider), box, "Apply Base Shapes");
            UdonFields.Write(zone, "cornerCut", typeof(float), home ? HomeWidth * 0.5f : 0f, "Apply Base Shapes");
        }

        private static void ApplyHighlight(Transform highlight, Mesh outline, bool home)
        {
            Undo.RecordObject(highlight, "Apply Base Shapes");
            highlight.localPosition = new Vector3(0f, OutlineLift, 0f);
            highlight.localRotation = home ? Quaternion.identity : Quaternion.Euler(0f, 45f, 0f);
            highlight.localScale = Vector3.one;
            MeshFilter filter = highlight.GetComponent<MeshFilter>();
            if (filter != null)
            {
                Undo.RecordObject(filter, "Apply Base Shapes");
                filter.sharedMesh = outline;
            }
            MeshRenderer renderer = highlight.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                Undo.RecordObject(renderer, "Apply Base Shapes");
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
            foreach (Collider c in highlight.GetComponents<Collider>()) Undo.DestroyObjectImmediate(c);
        }

        // ---- Shapes (XZ, counter-clockwise seen from above, centred on the base) ----

        private static Vector2[] Square(float side)
        {
            float h = side * 0.5f;
            return new[] { new Vector2(-h, -h), new Vector2(h, -h), new Vector2(h, h), new Vector2(-h, h) };
        }

        // The plate: front edge (toward the pitcher) at -Z, the point (toward the catcher) at +Z.
        private static Vector2[] HomePlate(float width)
        {
            float h = width * 0.5f;
            return new[] { new Vector2(-h, -h), new Vector2(h, -h), new Vector2(h, 0f), new Vector2(0f, h), new Vector2(-h, 0f) };
        }

        // Each edge moved outward by `distance`, corners mitred (convex shapes only).
        private static Vector2[] Offset(Vector2[] shape, float distance)
        {
            int n = shape.Length;
            var result = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                Vector2 prev = shape[(i + n - 1) % n], p = shape[i], next = shape[(i + 1) % n];
                Vector2 n1 = Outward(p - prev), n2 = Outward(next - p);
                Vector2 bisector = (n1 + n2).normalized;
                result[i] = p + bisector * (distance / Vector2.Dot(bisector, n1));
            }
            return result;
        }

        // Counter-clockwise: the outward normal is the edge turned clockwise.
        private static Vector2 Outward(Vector2 edge) { return new Vector2(edge.y, -edge.x).normalized; }

        private static Mesh Outline(Vector2[] shape, string name)
        {
            Vector2[] inner = Offset(shape, OutlineGap);
            Vector2[] outer = Offset(shape, OutlineGap + OutlineWidth);
            int n = shape.Length;
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            for (int i = 0; i < n; i++)
            {
                vertices.Add(new Vector3(inner[i].x, 0f, inner[i].y));
                vertices.Add(new Vector3(outer[i].x, 0f, outer[i].y));
            }
            for (int i = 0; i < n; i++)
            {
                int a = 2 * i, b = a + 1, c = 2 * ((i + 1) % n), d = c + 1;
                AddUp(vertices, triangles, a, b, d);
                AddUp(vertices, triangles, a, d, c);
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            var normals = new Vector3[vertices.Count];
            for (int i = 0; i < normals.Length; i++) normals[i] = Vector3.up;
            mesh.normals = normals;
            mesh.RecalculateBounds();
            return mesh;
        }

        // A triangle facing +Y (Unity's front face is the side its cross product points to).
        private static void AddUp(List<Vector3> v, List<int> triangles, int a, int b, int c)
        {
            bool up = Vector3.Cross(v[b] - v[a], v[c] - v[a]).y > 0f;
            triangles.Add(a);
            triangles.Add(up ? b : c);
            triangles.Add(up ? c : b);
        }

        // The shape extruded from the ground to `height`: the convex trigger of a cut base.
        private static Mesh Prism(Vector2[] shape, float height, string name)
        {
            int n = shape.Length;
            var vertices = new List<Vector3>();
            foreach (Vector2 p in shape) vertices.Add(new Vector3(p.x, 0f, p.y));
            foreach (Vector2 p in shape) vertices.Add(new Vector3(p.x, height, p.y));
            var triangles = new List<int>();
            for (int i = 1; i < n - 1; i++)
            {
                triangles.AddRange(new[] { 0, i + 1, i });                 // bottom
                triangles.AddRange(new[] { n, n + i, n + i + 1 });         // top
            }
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                triangles.AddRange(new[] { i, n + j, j });
                triangles.AddRange(new[] { i, n + i, n + j });
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        // Created once, then updated in place so scene references keep their GUID.
        private static Mesh SaveMesh(string path, Mesh mesh)
        {
            if (!AssetDatabase.IsValidFolder(MeshFolder))
            {
                Directory.CreateDirectory(MeshFolder);
                AssetDatabase.Refresh();
            }
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }
            existing.Clear();
            existing.SetVertices(mesh.vertices);
            existing.SetTriangles(mesh.triangles, 0);
            existing.normals = mesh.normals;
            existing.RecalculateBounds();
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssets();
            Object.DestroyImmediate(mesh);
            return existing;
        }
    }
}
