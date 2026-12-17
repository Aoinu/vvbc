using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace VVBC.Editor
{
    // Shows, under the GameObject header of the Inspector, how many polygons the selected
    // MeshRenderer / SkinnedMeshRenderer objects draw. Unity's own renderer Inspectors are left as
    // they are; the counts are drawn through Editor.finishedDefaultHeaderGUI.
    //  - Triangles: index count per submesh (quads count as two triangles, lines and points none).
    //  - Drawn: when a renderer has more materials than its mesh has submeshes, Unity draws the
    //    last submesh again for every extra material, so those passes are added.
    //  - Children: the same totals over every renderer under the selection, inactive included.
    [InitializeOnLoad]
    internal static class RendererPolygonCount
    {
        private struct Totals
        {
            public int Renderers;
            public long Triangles;
            public long Drawn;
            public long Vertices;
        }

        private static readonly List<Renderer> Buffer = new List<Renderer>();

        static RendererPolygonCount()
        {
            UnityEditor.Editor.finishedDefaultHeaderGUI += OnHeaderGUI;
        }

        private static void OnHeaderGUI(UnityEditor.Editor editor)
        {
            if (!(editor.target is GameObject))
            {
                return;
            }

            var self = new Totals();
            var children = new Totals();
            foreach (var target in editor.targets)
            {
                var go = target as GameObject;
                if (go == null)
                {
                    continue;
                }

                Buffer.Clear();
                go.GetComponents(Buffer);
                foreach (var renderer in Buffer)
                {
                    Add(ref self, renderer);
                }

                Buffer.Clear();
                go.GetComponentsInChildren(true, Buffer);
                foreach (var renderer in Buffer)
                {
                    if (renderer.gameObject != go)
                    {
                        Add(ref children, renderer);
                    }
                }
            }
            Buffer.Clear();

            if (self.Renderers == 0 && children.Renderers == 0)
            {
                return;
            }

            if (self.Renderers > 0)
            {
                EditorGUILayout.LabelField("Polygons", Format(self), EditorStyles.miniLabel);
            }

            if (children.Renderers > 0)
            {
                EditorGUILayout.LabelField(
                    $"Children ({children.Renderers})", Format(children), EditorStyles.miniLabel);
            }
        }

        private static void Add(ref Totals totals, Renderer renderer)
        {
            Mesh mesh;
            if (renderer is SkinnedMeshRenderer skinned)
            {
                mesh = skinned.sharedMesh;
            }
            else if (renderer is MeshRenderer)
            {
                var filter = renderer.GetComponent<MeshFilter>();
                mesh = filter != null ? filter.sharedMesh : null;
            }
            else
            {
                return;
            }

            if (mesh == null)
            {
                return;
            }

            var subMeshCount = mesh.subMeshCount;
            long triangles = 0;
            long last = 0;
            for (var i = 0; i < subMeshCount; i++)
            {
                last = TriangleCount(mesh, i);
                triangles += last;
            }

            var extraPasses = renderer.sharedMaterials.Length - subMeshCount;
            totals.Renderers++;
            totals.Triangles += triangles;
            totals.Drawn += triangles + (extraPasses > 0 ? extraPasses * last : 0);
            totals.Vertices += mesh.vertexCount;
        }

        private static long TriangleCount(Mesh mesh, int subMesh)
        {
            var indices = (long)mesh.GetIndexCount(subMesh);
            switch (mesh.GetTopology(subMesh))
            {
                case MeshTopology.Triangles:
                    return indices / 3;
                case MeshTopology.Quads:
                    return indices / 4 * 2;
                default:
                    return 0;
            }
        }

        private static string Format(Totals totals)
        {
            var text = $"{totals.Triangles:N0} tris, {totals.Vertices:N0} verts";
            if (totals.Drawn != totals.Triangles)
            {
                text += $" (drawn {totals.Drawn:N0} tris)";
            }

            return text;
        }
    }
}
