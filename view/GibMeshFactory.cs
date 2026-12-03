using System.Collections.Generic;
using Godot;

namespace Warhost.View
{
    /// <summary>
    /// Builds all 8 low-poly dismemberment gib meshes directly as ArrayMeshes with linear
    /// vertex colours and UV.x natural/team-colour masks matching soldier.gdshader:
    ///   0 = Human peasant head (straw hat + bloody neck stump)
    ///   1 = Orc head (tusks + topknot + green-black ichor stump)
    ///   2 = Elf head (golden hair + pointed ears + circlet + bloody stump)
    ///   3 = Severed arm (team sleeve + skin hand + bloody bone stump)
    ///   4 = Jagged meat/rib chunk (tinted crimson or Orc green-black via instance custom RGB)
    ///   5 = Flying Human pitchfork
    ///   6 = Flying Orc cleaver-axe
    ///   7 = Flying Elf curved sabre
    /// </summary>
    public static class GibMeshFactory
    {
        private static Color Lin(float r, float g, float b)
        {
            return new Color(Mathf.Pow(r, 2.2f), Mathf.Pow(g, 2.2f), Mathf.Pow(b, 2.2f), 1f);
        }

        private static readonly Color BloodRed = Lin(0.55f, 0.03f, 0.04f);
        private static readonly Color BloodOrc = Lin(0.08f, 0.24f, 0.06f);
        private static readonly Color Bone = Lin(0.90f, 0.86f, 0.74f);
        private static readonly Color HumanSkin = Lin(0.93f, 0.75f, 0.60f);
        private static readonly Color Straw = Lin(0.84f, 0.70f, 0.38f);
        private static readonly Color OrcSkin = Lin(0.38f, 0.56f, 0.25f);
        private static readonly Color OrcDark = Lin(0.25f, 0.39f, 0.17f);
        private static readonly Color HairDark = Lin(0.14f, 0.12f, 0.11f);
        private static readonly Color ElfSkin = Lin(0.96f, 0.84f, 0.74f);
        private static readonly Color ElfHair = Lin(0.92f, 0.80f, 0.44f);
        private static readonly Color Gold = Lin(0.88f, 0.74f, 0.32f);
        private static readonly Color Wood = Lin(0.46f, 0.30f, 0.16f);
        private static readonly Color IronDark = Lin(0.26f, 0.28f, 0.32f);
        private static readonly Color IronBright = Lin(0.76f, 0.81f, 0.88f);
        private static readonly Color TeamBase = Lin(0.94f, 0.94f, 0.94f);

        public static ArrayMesh Build(int gibType)
        {
            Builder b = new Builder();
            switch (gibType)
            {
                case 0: // Human peasant head + straw hat + bloody neck stump
                    b.Add(Cyl(0.07f, 0.08f, 0.06f, 5), Pos(0f, -0.09f, 0f), BloodRed, natural: true);
                    b.Add(Cyl(0.12f, 0.11f, 0.19f, 6), Pos(0f, 0.03f, 0f), HumanSkin, natural: true);
                    b.Add(Cyl(0.20f, 0.24f, 0.045f, 7), Tilted(0f, 0.13f, 0f, -0.10f), Straw, natural: true);
                    b.Add(Cyl(0.14f, 0.15f, 0.06f, 7), Tilted(0f, 0.18f, 0f, -0.10f), TeamBase, natural: false);
                    b.Add(Cyl(0.07f, 0.14f, 0.09f, 6), Tilted(0f, 0.25f, 0f, -0.10f), Straw, natural: true);
                    break;

                case 1: // Orc head + tusks + topknot + green-black ichor stump
                    b.Add(Cyl(0.09f, 0.10f, 0.07f, 5), Pos(0f, -0.10f, 0f), BloodOrc, natural: true);
                    b.Add(Cyl(0.13f, 0.14f, 0.22f, 6), Pos(0f, 0.03f, 0f), OrcSkin, natural: true);
                    b.Add(new BoxMesh { Size = new Vector3(0.13f, 0.09f, 0.17f) }, Pos(0.09f, -0.03f, 0f), OrcDark, natural: true);
                    b.Add(Cyl(0.006f, 0.024f, 0.12f, 4), Pos(0.15f, 0.04f, 0.065f), Bone, natural: true);
                    b.Add(Cyl(0.006f, 0.024f, 0.12f, 4), Pos(0.15f, 0.04f, -0.065f), Bone, natural: true);
                    b.Add(Cyl(0.136f, 0.14f, 0.055f, 6), Pos(0f, 0.12f, 0f), TeamBase, natural: false);
                    b.Add(Cyl(0.015f, 0.055f, 0.20f, 5), Tilted(-0.06f, 0.22f, 0f, 0.45f), HairDark, natural: true);
                    break;

                case 2: // Elf head + golden hair + pointed ears + gold circlet + bloody stump
                    b.Add(Cyl(0.06f, 0.07f, 0.06f, 5), Pos(0f, -0.09f, 0f), BloodRed, natural: true);
                    b.Add(Cyl(0.11f, 0.095f, 0.20f, 6), Pos(0f, 0.03f, 0f), ElfSkin, natural: true);
                    b.Add(new BoxMesh { Size = new Vector3(0.12f, 0.035f, 0.035f) }, new Transform3D(new Basis(Vector3.Up, 0.65f), new Vector3(-0.05f, 0.05f, 0.13f)), ElfSkin, natural: true);
                    b.Add(new BoxMesh { Size = new Vector3(0.12f, 0.035f, 0.035f) }, new Transform3D(new Basis(Vector3.Up, -0.65f), new Vector3(-0.05f, 0.05f, -0.13f)), ElfSkin, natural: true);
                    b.Add(Cyl(0.112f, 0.114f, 0.032f, 6), Pos(0f, 0.11f, 0f), Gold, natural: true);
                    b.Add(Cyl(0.08f, 0.12f, 0.09f, 6), Tilted(-0.02f, 0.16f, 0f, 0.15f), ElfHair, natural: true);
                    b.Add(Cyl(0.02f, 0.07f, 0.26f, 5), Tilted(-0.16f, 0.06f, 0f, 0.85f), ElfHair, natural: true);
                    break;

                case 3: // Severed arm (team sleeve + skin hand + bloody bone stump)
                    b.Add(new BoxMesh { Size = new Vector3(0.06f, 0.09f, 0.09f) }, Pos(-0.20f, 0f, 0f), BloodRed, natural: true);
                    b.Add(new BoxMesh { Size = new Vector3(0.07f, 0.035f, 0.035f) }, Pos(-0.24f, 0f, 0f), Bone, natural: true);
                    b.Add(new BoxMesh { Size = new Vector3(0.32f, 0.11f, 0.11f) }, Pos(-0.02f, 0f, 0f), TeamBase, natural: false);
                    b.Add(new BoxMesh { Size = new Vector3(0.10f, 0.085f, 0.085f) }, Pos(0.18f, 0f, 0f), HumanSkin, natural: true);
                    break;

                case 4: // Jagged meat / rib chunk (tinted crimson or Orc green-black via instance custom RGB)
                    b.Add(Cyl(0.08f, 0.14f, 0.16f, 5), new Transform3D(Basis.FromEuler(new Vector3(0.3f, 0.5f, 0.2f)), Vector3.Zero), TeamBase, natural: false);
                    b.Add(new BoxMesh { Size = new Vector3(0.05f, 0.13f, 0.035f) }, new Transform3D(Basis.FromEuler(new Vector3(0.4f, 0.2f, 0.8f)), new Vector3(0.06f, 0.04f, 0.04f)), Bone, natural: true);
                    break;

                case 5: // Flying Human pitchfork
                    b.Add(new BoxMesh { Size = new Vector3(0.95f, 0.05f, 0.05f) }, Pos(-0.10f, 0f, 0f), Wood, natural: true);
                    b.Add(new BoxMesh { Size = new Vector3(0.05f, 0.05f, 0.34f) }, Pos(0.36f, 0f, 0f), IronDark, natural: true);
                    b.Add(new BoxMesh { Size = new Vector3(0.34f, 0.03f, 0.03f) }, Pos(0.53f, 0f, -0.15f), IronBright, natural: true);
                    b.Add(new BoxMesh { Size = new Vector3(0.39f, 0.03f, 0.03f) }, Pos(0.55f, 0f, 0f), IronBright, natural: true);
                    b.Add(new BoxMesh { Size = new Vector3(0.34f, 0.03f, 0.03f) }, Pos(0.53f, 0f, 0.15f), IronBright, natural: true);
                    break;

                case 6: // Flying Orc cleaver-axe
                    b.Add(new BoxMesh { Size = new Vector3(0.88f, 0.075f, 0.075f) }, Pos(-0.06f, 0f, 0f), Wood, natural: true);
                    b.Add(new BoxMesh { Size = new Vector3(0.30f, 0.045f, 0.22f) }, Pos(0.24f, 0f, 0.12f), IronDark, natural: true);
                    b.Add(new BoxMesh { Size = new Vector3(0.36f, 0.025f, 0.08f) }, Pos(0.26f, 0f, 0.25f), IronBright, natural: true);
                    b.Add(new BoxMesh { Size = new Vector3(0.05f, 0.04f, 0.16f) }, Pos(0.22f, 0f, -0.09f), IronDark, natural: true);
                    break;

                default: // Flying Elf curved blade
                    b.Add(new BoxMesh { Size = new Vector3(0.16f, 0.04f, 0.04f) }, Pos(-0.25f, 0f, 0f), Gold, natural: true);
                    b.Add(new BoxMesh { Size = new Vector3(0.035f, 0.035f, 0.15f) }, Pos(-0.17f, 0f, 0f), Gold, natural: true);
                    b.Add(new BoxMesh { Size = new Vector3(0.42f, 0.022f, 0.065f) }, Pos(0.04f, 0f, 0.01f), IronBright, natural: true);
                    b.Add(new BoxMesh { Size = new Vector3(0.36f, 0.018f, 0.048f) }, new Transform3D(new Basis(Vector3.Up, 0.22f), new Vector3(0.39f, 0f, 0.05f)), IronBright, natural: true);
                    break;
            }
            return b.Build();
        }

        private static CylinderMesh Cyl(float topR, float botR, float h, int segs)
        {
            return new CylinderMesh { TopRadius = topR, BottomRadius = botR, Height = h, RadialSegments = segs, Rings = 1 };
        }

        private static Transform3D Pos(float x, float y, float z)
        {
            return new Transform3D(Basis.Identity, new Vector3(x, y, z));
        }

        private static Transform3D Tilted(float x, float y, float z, float angleZ)
        {
            return new Transform3D(new Basis(Vector3.Back, angleZ), new Vector3(x, y, z));
        }

        private sealed class Builder
        {
            private readonly List<Vector3> _verts = new List<Vector3>();
            private readonly List<Vector3> _norms = new List<Vector3>();
            private readonly List<Color> _cols = new List<Color>();
            private readonly List<Vector2> _uvs = new List<Vector2>();
            private readonly List<int> _indices = new List<int>();

            public void Add(PrimitiveMesh part, Transform3D transform, Color color, bool natural)
            {
                Godot.Collections.Array arrays = part.GetMeshArrays();
                Vector3[] vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                Vector3[] normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
                int[] indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();

                Vector2 uv = new Vector2(natural ? 1f : 0f, 0f);
                int start = _verts.Count;
                for (int i = 0; i < vertices.Length; i++)
                {
                    _verts.Add(transform * vertices[i]);
                    _norms.Add((transform.Basis * normals[i]).Normalized());
                    _cols.Add(color);
                    _uvs.Add(uv);
                }
                for (int i = 0; i < indices.Length; i++) _indices.Add(start + indices[i]);
            }

            public ArrayMesh Build()
            {
                Godot.Collections.Array arrays = new Godot.Collections.Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex] = _verts.ToArray();
                arrays[(int)Mesh.ArrayType.Normal] = _norms.ToArray();
                arrays[(int)Mesh.ArrayType.Color] = _cols.ToArray();
                arrays[(int)Mesh.ArrayType.TexUV] = _uvs.ToArray();
                arrays[(int)Mesh.ArrayType.Index] = _indices.ToArray();

                ArrayMesh mesh = new ArrayMesh();
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                return mesh;
            }
        }
    }
}
