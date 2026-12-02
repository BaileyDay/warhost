using System.Collections.Generic;
using Godot;

namespace Warhost.View
{
    /// <summary>
    /// Builds the placeholder soldier out of a few primitives merged into one mesh, so a
    /// whole team still draws as a single MultiMesh.
    ///
    /// The soldier stands on the origin, is about 1.5 m tall, and faces +X. Its right
    /// hand is +Z. Vertex colours are shades of grey: the MultiMesh multiplies them by
    /// the team colour, so the head comes out bright and the spear dark.
    /// </summary>
    public static class MeshFactory
    {
        public static ArrayMesh Soldier()
        {
            Builder b = new Builder();

            // Torso and legs: a tapered post.
            b.Add(new CylinderMesh { TopRadius = 0.20f, BottomRadius = 0.28f, Height = 1.05f, RadialSegments = 8, Rings = 1 },
                new Transform3D(Basis.Identity, new Vector3(0f, 0.525f, 0f)), new Color(0.8f, 0.8f, 0.8f));

            // Head.
            b.Add(new SphereMesh { Radius = 0.19f, Height = 0.38f, RadialSegments = 8, Rings = 4 },
                new Transform3D(Basis.Identity, new Vector3(0f, 1.26f, 0f)), new Color(1f, 1f, 1f));

            // Spear in the right hand, tipped slightly up, pointing the way the soldier faces.
            b.Add(new BoxMesh { Size = new Vector3(1.25f, 0.05f, 0.05f) },
                new Transform3D(new Basis(Vector3.Back, Mathf.DegToRad(18f)), new Vector3(0.30f, 0.98f, 0.27f)), new Color(0.16f, 0.16f, 0.16f));

            // Shield on the left arm.
            b.Add(new BoxMesh { Size = new Vector3(0.07f, 0.55f, 0.42f) },
                new Transform3D(Basis.Identity, new Vector3(0.24f, 0.72f, -0.22f)), new Color(0.45f, 0.45f, 0.45f));

            return b.Build();
        }

        private sealed class Builder
        {
            private readonly List<Vector3> _vertices = new List<Vector3>();
            private readonly List<Vector3> _normals = new List<Vector3>();
            private readonly List<Color> _colors = new List<Color>();
            private readonly List<int> _indices = new List<int>();

            public void Add(PrimitiveMesh part, Transform3D transform, Color color)
            {
                Godot.Collections.Array arrays = part.GetMeshArrays();
                Vector3[] vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                Vector3[] normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
                int[] indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();

                int start = _vertices.Count;
                for (int i = 0; i < vertices.Length; i++)
                {
                    _vertices.Add(transform * vertices[i]);
                    _normals.Add((transform.Basis * normals[i]).Normalized());
                    _colors.Add(color);
                }
                for (int i = 0; i < indices.Length; i++) _indices.Add(start + indices[i]);
            }

            public ArrayMesh Build()
            {
                Godot.Collections.Array arrays = new Godot.Collections.Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex] = _vertices.ToArray();
                arrays[(int)Mesh.ArrayType.Normal] = _normals.ToArray();
                arrays[(int)Mesh.ArrayType.Color] = _colors.ToArray();
                arrays[(int)Mesh.ArrayType.Index] = _indices.ToArray();

                ArrayMesh mesh = new ArrayMesh();
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                return mesh;
            }
        }
    }
}
