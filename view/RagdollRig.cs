using System;
using System.Collections.Generic;
using Godot;

namespace Warhost.View
{
    /// <summary>
    /// A soldier model taken apart for the ragdolls. The models are single meshes built from
    /// separate blocks (a head, a hat, a forearm, a pitchfork tine...) with no skeleton, so
    /// this finds the blocks, asks <see cref="RagdollParts"/> which bone each belongs to
    /// (a painted model, which is one skin, names the bone on every corner instead), and
    /// gives back per bone: a mesh of just that bone's blocks, still in the model's own
    /// space, and a collision box round each block. A ragdoll is then one rigid body per
    /// bone drawn with that bone's piece of the real model. View only.
    /// </summary>
    internal sealed class RagdollRig
    {
        public const int Pelvis = 0, Torso = 1, Head = 2, ArmA = 3, ArmB = 4, LegA = 5, LegB = 6, WeaponA = 7, WeaponB = 8;
        public const int BoneCount = 9;
        public const int Spine = 0, Neck = 1, ShoulderA = 2, ShoulderB = 3, HipA = 4, HipB = 5;

        public struct Box
        {
            public Transform3D At;          // in model space
            public BoxShape3D Shape;
        }

        /// <summary>The bone's piece of the model, or null where the model has nothing for that bone.</summary>
        public readonly ArrayMesh?[] Parts = new ArrayMesh?[BoneCount];
        public readonly Box[][] Boxes = new Box[BoneCount][];
        /// <summary>The middle of each bone's piece, in model space.</summary>
        public readonly Vector3[] Middle = new Vector3[BoneCount];
        public readonly Vector3[] Joints = new Vector3[6];

        // Blocks smaller than this (ears, tusks, buckles) get no collision box of their own.
        private const float SmallestBox = 0.10f;
        private const float ThinnestBox = 0.02f;

        private static readonly Dictionary<Mesh, RagdollRig> Made = new Dictionary<Mesh, RagdollRig>();

        /// <summary>The rig for a model: worked out the first time it is asked for, then kept.</summary>
        public static RagdollRig For(Mesh mesh, int model)
        {
            if (!Made.TryGetValue(mesh, out RagdollRig? rig))
            {
                rig = new RagdollRig(mesh, model);
                Made[mesh] = rig;
            }
            return rig;
        }

        private RagdollRig(Mesh mesh, int model)
        {
            // Everything the mesh has, as one list of triangles.
            List<Vector3> verts = new List<Vector3>();
            List<Vector3> normals = new List<Vector3>();
            List<Color> colors = new List<Color>();
            List<Vector2> uvs = new List<Vector2>();
            List<int> tris = new List<int>();
            for (int s = 0; s < mesh.GetSurfaceCount(); s++)
            {
                Godot.Collections.Array arrays = mesh.SurfaceGetArrays(s);
                Vector3[] v = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                Vector3[] n = AsArray(arrays[(int)Mesh.ArrayType.Normal], x => x.AsVector3Array());
                Color[] c = AsArray(arrays[(int)Mesh.ArrayType.Color], x => x.AsColorArray());
                Vector2[] t = AsArray(arrays[(int)Mesh.ArrayType.TexUV], x => x.AsVector2Array());
                int[] index = AsArray(arrays[(int)Mesh.ArrayType.Index], x => x.AsInt32Array());
                int first = verts.Count;
                for (int i = 0; i < v.Length; i++)
                {
                    verts.Add(v[i]);
                    normals.Add(i < n.Length ? n[i] : Vector3.Up);
                    colors.Add(i < c.Length ? c[i] : Colors.White);
                    uvs.Add(i < t.Length ? t[i] : Vector2.Zero);
                }
                if (index.Length > 0)
                {
                    for (int i = 0; i + 2 < index.Length; i += 3) { tris.Add(first + index[i]); tris.Add(first + index[i + 1]); tris.Add(first + index[i + 2]); }
                }
                else
                {
                    for (int i = 0; i + 2 < v.Length; i += 3) { tris.Add(first + i); tris.Add(first + i + 1); tris.Add(first + i + 2); }
                }
            }

            // A block is whatever hangs together: corners in the same place are the same
            // corner, and corners sharing a triangle are the same block.
            int[] place = new int[verts.Count];
            Dictionary<(int, int, int), int> seen = new Dictionary<(int, int, int), int>();
            for (int i = 0; i < verts.Count; i++)
            {
                Vector3 p = verts[i];
                (int, int, int) key = (Mathf.RoundToInt(p.X * 2000f), Mathf.RoundToInt(p.Y * 2000f), Mathf.RoundToInt(p.Z * 2000f));
                if (!seen.TryGetValue(key, out int id)) { id = seen.Count; seen[key] = id; }
                place[i] = id;
            }
            int[] parent = new int[seen.Count];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            for (int i = 0; i < tris.Count; i += 3)
            {
                int a = Find(parent, place[tris[i]]);
                parent[Find(parent, place[tris[i + 1]])] = a;
                parent[Find(parent, place[tris[i + 2]])] = a;
            }

            // A painted model is one skin, not blocks, and says on every corner which bone
            // it belongs to (the green of its colour, written by tools/unit_convert from the
            // skeleton it was made with). Each bone's corners are then one block.
            bool named = SoldierLayer.IsPainted(model);

            Dictionary<int, int> blockOf = new Dictionary<int, int>();
            int[] vertBlock = new int[verts.Count];
            List<Vector3> blockMin = new List<Vector3>(), blockMax = new List<Vector3>();
            List<int> namedBone = new List<int>();
            for (int i = 0; i < verts.Count; i++)
            {
                int root = named ? -1 - Mathf.Clamp((int)(colors[i].G * 255f / 16f), 0, BoneCount - 1) : Find(parent, place[i]);
                if (!blockOf.TryGetValue(root, out int b))
                {
                    b = blockMin.Count;
                    blockOf[root] = b;
                    blockMin.Add(verts[i]);
                    blockMax.Add(verts[i]);
                    namedBone.Add(-1 - root);
                }
                vertBlock[i] = b;
                blockMin[b] = blockMin[b].Min(verts[i]);
                blockMax[b] = blockMax[b].Max(verts[i]);
            }

            // Which bone each block belongs to: that of the nearest entry in the table.
            short[] table = model >= 0 && model < RagdollParts.Blocks.Length ? RagdollParts.Blocks[model] : RagdollParts.Blocks[0];
            int[] blockBone = new int[blockMin.Count];
            for (int b = 0; b < blockBone.Length; b++)
            {
                if (named) { blockBone[b] = namedBone[b]; continue; }
                Vector3 mid = (blockMin[b] + blockMax[b]) * 50f;        // centimetres
                float nearest = float.MaxValue;
                for (int e = 0; e + 3 < table.Length; e += 4)
                {
                    float d = mid.DistanceSquaredTo(new Vector3(table[e], table[e + 1], table[e + 2]));
                    if (d < nearest) { nearest = d; blockBone[b] = table[e + 3]; }
                }
            }

            float[] joints = model >= 0 && model < RagdollParts.Joints.Length ? RagdollParts.Joints[model] : RagdollParts.Joints[0];
            for (int j = 0; j < Joints.Length; j++) Joints[j] = new Vector3(joints[j * 3], joints[j * 3 + 1], joints[j * 3 + 2]);

            // The pieces: each bone's triangles as a mesh of its own, left where they are in the model.
            int[] moved = new int[verts.Count];
            for (int bone = 0; bone < BoneCount; bone++)
            {
                Array.Fill(moved, -1);
                List<Vector3> pv = new List<Vector3>(), pn = new List<Vector3>();
                List<Color> pc = new List<Color>();
                List<Vector2> pt = new List<Vector2>();
                List<int> pi = new List<int>();
                Vector3 low = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), high = -low;
                for (int i = 0; i < tris.Count; i += 3)
                {
                    if (blockBone[vertBlock[tris[i]]] != bone) continue;
                    for (int k = 0; k < 3; k++)
                    {
                        int from = tris[i + k];
                        if (moved[from] < 0)
                        {
                            moved[from] = pv.Count;
                            pv.Add(verts[from]); pn.Add(normals[from]); pc.Add(colors[from]); pt.Add(uvs[from]);
                            low = low.Min(verts[from]);
                            high = high.Max(verts[from]);
                        }
                        pi.Add(moved[from]);
                    }
                }
                Boxes[bone] = Array.Empty<Box>();
                if (pi.Count == 0) continue;

                Godot.Collections.Array arrays = new Godot.Collections.Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex] = pv.ToArray();
                arrays[(int)Mesh.ArrayType.Normal] = pn.ToArray();
                arrays[(int)Mesh.ArrayType.Color] = pc.ToArray();
                arrays[(int)Mesh.ArrayType.TexUV] = pt.ToArray();
                arrays[(int)Mesh.ArrayType.Index] = pi.ToArray();
                ArrayMesh part = new ArrayMesh();
                part.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                Parts[bone] = part;
                Middle[bone] = (low + high) * 0.5f;

                // A box round each block of the bone, turned to fit it, so what touches the
                // ground is what can be seen.
                List<Box> boxes = new List<Box>();
                List<Vector3> points = new List<Vector3>();
                for (int b = 0; b < blockBone.Length; b++)
                {
                    if (blockBone[b] != bone) continue;
                    Vector3 size = blockMax[b] - blockMin[b];
                    if (Mathf.Max(size.X, Mathf.Max(size.Y, size.Z)) < SmallestBox) continue;
                    points.Clear();
                    for (int i = 0; i < verts.Count; i++) if (vertBlock[i] == b) points.Add(verts[i]);
                    boxes.Add(Fit(points, blockMin[b], blockMax[b]));
                }
                if (boxes.Count == 0) boxes.Add(Upright(low, high));
                Boxes[bone] = boxes.ToArray();
            }
        }

        private static T[] AsArray<T>(Variant value, Func<Variant, T[]> read)
        {
            return value.VariantType == Variant.Type.Nil ? Array.Empty<T>() : read(value);
        }

        private static int Find(int[] parent, int a)
        {
            while (parent[a] != a)
            {
                parent[a] = parent[parent[a]];
                a = parent[a];
            }
            return a;
        }

        private static Box Upright(Vector3 low, Vector3 high)
        {
            Vector3 size = (high - low).Max(new Vector3(ThinnestBox, ThinnestBox, ThinnestBox));
            return new Box { At = new Transform3D(Basis.Identity, (low + high) * 0.5f), Shape = new BoxShape3D { Size = size } };
        }

        /// <summary>
        /// The smaller of two boxes round a block: one square to the model, one turned to
        /// the block's own long axis (which is what fits a pitchfork held at a slant).
        /// </summary>
        private static Box Fit(List<Vector3> points, Vector3 low, Vector3 high)
        {
            Box upright = Upright(low, high);

            Vector3 mean = Vector3.Zero;
            for (int i = 0; i < points.Count; i++) mean += points[i];
            mean /= points.Count;
            double[,] a = new double[3, 3];
            for (int i = 0; i < points.Count; i++)
            {
                Vector3 d = points[i] - mean;
                a[0, 0] += d.X * d.X; a[0, 1] += d.X * d.Y; a[0, 2] += d.X * d.Z;
                a[1, 1] += d.Y * d.Y; a[1, 2] += d.Y * d.Z; a[2, 2] += d.Z * d.Z;
            }
            a[1, 0] = a[0, 1]; a[2, 0] = a[0, 2]; a[2, 1] = a[1, 2];

            // The block's own axes: Jacobi rotations until the spread is diagonal.
            double[,] v = { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
            for (int sweep = 0; sweep < 16; sweep++)
            {
                for (int p = 0; p < 2; p++)
                {
                    for (int q = p + 1; q < 3; q++)
                    {
                        if (Math.Abs(a[p, q]) < 1e-12) continue;
                        double theta = (a[q, q] - a[p, p]) / (2.0 * a[p, q]);
                        double t = (theta >= 0 ? 1.0 : -1.0) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1.0));
                        double c = 1.0 / Math.Sqrt(t * t + 1.0), s = t * c;
                        for (int k = 0; k < 3; k++)
                        {
                            double kp = a[k, p], kq = a[k, q];
                            a[k, p] = c * kp - s * kq;
                            a[k, q] = s * kp + c * kq;
                        }
                        for (int k = 0; k < 3; k++)
                        {
                            double pk = a[p, k], qk = a[q, k];
                            a[p, k] = c * pk - s * qk;
                            a[q, k] = s * pk + c * qk;
                        }
                        for (int k = 0; k < 3; k++)
                        {
                            double kp = v[k, p], kq = v[k, q];
                            v[k, p] = c * kp - s * kq;
                            v[k, q] = s * kp + c * kq;
                        }
                    }
                }
            }
            Vector3 x = new Vector3((float)v[0, 0], (float)v[1, 0], (float)v[2, 0]);
            Vector3 y = new Vector3((float)v[0, 1], (float)v[1, 1], (float)v[2, 1]);
            if (x.LengthSquared() < 1e-6f) return upright;
            x = x.Normalized();
            y -= x * x.Dot(y);
            if (y.LengthSquared() < 1e-6f) return upright;
            y = y.Normalized();
            Vector3 z = x.Cross(y);

            Vector3 from = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), to = -from;
            for (int i = 0; i < points.Count; i++)
            {
                Vector3 along = new Vector3(points[i].Dot(x), points[i].Dot(y), points[i].Dot(z));
                from = from.Min(along);
                to = to.Max(along);
            }
            Vector3 size = (to - from).Max(new Vector3(ThinnestBox, ThinnestBox, ThinnestBox));
            Vector3 was = upright.Shape.Size;
            if (size.X * size.Y * size.Z >= was.X * was.Y * was.Z * 0.9f) return upright;

            Vector3 mid = (from + to) * 0.5f;
            return new Box
            {
                At = new Transform3D(new Basis(x, y, z), x * mid.X + y * mid.Y + z * mid.Z),
                Shape = new BoxShape3D { Size = size },
            };
        }
    }
}
