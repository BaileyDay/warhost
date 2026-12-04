using System.Collections.Generic;
using Godot;
using Warhost.Sim;

namespace Warhost.View
{
    /// <summary>
    /// Dresses a map with the nature kit in assets/nature: boulders on rock cells, trees
    /// and undergrowth on woodland cells, grass, flowers and pebbles on open ground, and a
    /// belt of woods beyond the map edge.
    ///
    /// The sim's map is the authority. Anything big enough to look like an obstacle is
    /// placed only on cells the sim already blocks, so what a soldier cannot walk through
    /// and what looks solid are the same places. Things placed on open ground are small
    /// enough to walk through. Nothing here is read back by the sim.
    /// </summary>
    public partial class SceneryLayer : Node3D
    {
        private const string SceneFolder = "res://assets/nature/scenes/";
        private const float ChunkSize = 96f;

        private enum Layer { Rock, Tree, DeepTree, Bush, Cover }

        /// <summary>
        /// Cells in from the edge of a wood at which its trees stop being drawn one by one
        /// with care. A map that is all forest has tens of thousands of trees nobody ever
        /// walks under or sees the foot of: past this depth they are fewer and larger,
        /// one kind per stretch (so they batch), with no undergrowth and no shadows of
        /// their own. The edge, which is what the player actually looks at, is unchanged.
        /// </summary>
        private const int DeepWoods = 4;

        /// <summary>One drawable mesh of a kit scene, with where it sits inside that scene.</summary>
        private sealed class Part
        {
            public Mesh Mesh = null!;
            public Transform3D Local;
        }

        /// <summary>A kit scene boiled down to what a MultiMesh needs.</summary>
        private sealed class Prop
        {
            public string Name = "";
            public Part[] Parts = System.Array.Empty<Part>();
            public Aabb Bounds;
            public float Footprint { get { return Mathf.Max(Bounds.Size.X, Bounds.Size.Z); } }
            public float Height { get { return Bounds.Size.Y; } }
        }

        private static readonly Dictionary<string, Prop?> Library = new Dictionary<string, Prop?>();

        private readonly Dictionary<(Layer, int, int, Prop), List<Transform3D>> _batches =
            new Dictionary<(Layer, int, int, Prop), List<Transform3D>>();
        private System.Random _random = new System.Random(1);

        public int TreeCount { get; private set; }
        public int RockCount { get; private set; }
        public int CoverCount { get; private set; }

        // ---- kit scenes by role ---------------------------------------------------------------------

        private static readonly string[] BigRocks = { "Rock_Big_1", "Rock_Big_2" };
        private static readonly string[] MediumRocks = { "Rock_Medium_1", "Rock_Medium_2", "Rock_Medium_3", "Rock_Medium_4" };
        private static readonly string[] Pebbles =
        {
            "Pebble_Round_1", "Pebble_Round_2", "Pebble_Round_3", "Pebble_Round_4", "Pebble_Round_5",
            "Pebble_Square_1", "Pebble_Square_2", "Pebble_Square_3", "Pebble_Square_4", "Pebble_Square_5", "Pebble_Square_6",
        };
        private static readonly string[] CommonTrees = { "CommonTree_1", "CommonTree_2", "CommonTree_3", "CommonTree_4", "CommonTree_5" };
        private static readonly string[] Birches = { "Birch_1", "Birch_2", "Birch_3", "Birch_4", "Birch_5" };
        private static readonly string[] Pines = { "Pine_1", "Pine_2", "Pine_3", "Pine_4", "Pine_5" };
        private static readonly string[] TallTrees = { "TallThick_1", "TallThick_2", "TallThick_3", "TallThick_4", "TallThick_5" };
        private static readonly string[] GiantPines = { "GiantPine_1", "GiantPine_2", "GiantPine_3" };
        private static readonly string[] Bushes = { "Bush_Common", "Bush_Common_Flowers", "Bush_Large", "Bush_Long_1", "Bush_Long_2", "Fern_1", "Fern_2" };
        private static readonly string[] Undergrowth = { "Fern_1", "Fern_2", "Plant_1_Big", "Plant_7_Big", "Mushroom_Common", "Mushroom_RedCap" };
        // The plain tuft is listed twice: it is the cheapest to draw, so it should be the commonest.
        private static readonly string[] Grasses = { "Grass_Common_Short", "Grass_Common_Short", "Grass_Wide_Short", "Grass_Wispy_Short" };
        private static readonly string[] Flowers =
        {
            "Flower_1_Group", "Flower_2_Group", "Flower_3_Group", "Flower_4_Group", "Flower_7_Group",
            "Flower_1_Single", "Flower_3_Single", "Flower_4_Single",
        };
        private static readonly string[] SmallPlants = { "Clover_1", "Clover_2", "Plant_1", "Plant_2", "Plant_3", "Plant_4", "Plant_7" };

        // ---- loading ahead ------------------------------------------------------------------------

        /// <summary>Kit scenes asked for in the background and not yet collected.</summary>
        private static readonly HashSet<string> Requested = new HashSet<string>();

        /// <summary>
        /// Starts loading every kit scene on the engine's loader threads and returns at once.
        /// Opening the kit is nearly all of what the first map costs (over three seconds
        /// of a three and a half second load, measured), so the studio card calls this and
        /// the scenes are in memory by the time the first map wants them. A scene that is
        /// not ready when asked for is simply waited for.
        /// </summary>
        public static void Preload()
        {
            string[][] families =
            {
                BigRocks, MediumRocks, Pebbles, CommonTrees, Birches, Pines, TallTrees, GiantPines,
                Bushes, Undergrowth, Grasses, Flowers, SmallPlants,
            };
            foreach (string[] family in families)
            {
                foreach (string name in family)
                {
                    string path = SceneFolder + name + ".tscn";
                    if (Library.ContainsKey(name) || Requested.Contains(path) || !ResourceLoader.Exists(path)) continue;
                    // No sub-threads: with them, an exported game started with an empty shader cache
                    // (every first launch on a new machine) froze here for good, every thread asleep.
                    if (ResourceLoader.LoadThreadedRequest(path, "PackedScene", useSubThreads: false) == Error.Ok) Requested.Add(path);
                }
            }
        }

        /// <summary>True when nothing asked for with <see cref="Preload"/> is still being read.</summary>
        public static bool PreloadFinished
        {
            get
            {
                foreach (string path in Requested)
                {
                    if (ResourceLoader.LoadThreadedGetStatus(path) == ResourceLoader.ThreadLoadStatus.InProgress) return false;
                }
                return true;
            }
        }

        /// <summary>A kit scene: from the background load if it was asked for, else read now.</summary>
        private static PackedScene? Open(string path)
        {
            if (Requested.Remove(path)) return ResourceLoader.LoadThreadedGet(path) as PackedScene;     // waits if it must
            return ResourceLoader.Exists(path) ? GD.Load<PackedScene>(path) : null;
        }

        /// <summary>Lets go of scenes loaded ahead that no map has used, so the loader is not left holding them.</summary>
        private static void ReleaseUnused()
        {
            if (Requested.Count == 0) return;
            List<string> done = new List<string>();
            foreach (string path in Requested)
            {
                if (ResourceLoader.LoadThreadedGetStatus(path) != ResourceLoader.ThreadLoadStatus.InProgress) done.Add(path);
            }
            foreach (string path in done)
            {
                Requested.Remove(path);
                ResourceLoader.LoadThreadedGet(path);
            }
        }

        // ---- building -------------------------------------------------------------------------------

        public void Build(MapGrid map)
        {
            foreach (Node child in GetChildren()) child.QueueFree();
            _batches.Clear();
            TreeCount = 0;
            RockCount = 0;
            CoverCount = 0;
            // Seeded from the map, so the same map always gets the same dressing.
            _random = new System.Random(map.Width * 31 + map.Height * 17 + map.BlockedCount * 7);

            int[] rockDepth = DepthInside(map, TerrainKind.Rock);
            int[] forestDepth = DepthInside(map, TerrainKind.Forest);

            PlaceRocks(map, rockDepth);
            PlaceForests(map, forestDepth);
            PlaceGroundCover(map);
            PlaceSurroundings(map);
            Flush();
            ReleaseUnused();

            GD.Print("Scenery: ", TreeCount, " trees, ", RockCount, " rocks, ", CoverCount, " ground plants, in ", GetChildCount(), " batches");
        }

        /// <summary>
        /// For every cell of the given kind: how many cells it is from the nearest cell
        /// that is not that kind (1 on the rim, larger further in). 0 everywhere else.
        /// </summary>
        private static int[] DepthInside(MapGrid map, TerrainKind kind)
        {
            int w = map.Width, h = map.Height;
            int[] depth = new int[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (map.KindAt(x, y) != kind) continue;
                    int up = y > 0 ? depth[(y - 1) * w + x] : 0;
                    int left = x > 0 ? depth[y * w + x - 1] : 0;
                    depth[y * w + x] = Mathf.Min(up, left) + 1;
                }
            }
            for (int y = h - 1; y >= 0; y--)
            {
                for (int x = w - 1; x >= 0; x--)
                {
                    if (depth[y * w + x] == 0) continue;
                    int down = y < h - 1 ? depth[(y + 1) * w + x] : 0;
                    int right = x < w - 1 ? depth[y * w + x + 1] : 0;
                    depth[y * w + x] = Mathf.Min(depth[y * w + x], Mathf.Min(down, right) + 1);
                }
            }
            return depth;
        }

        /// <summary>Boulders packed over every rock cell, bigger and taller toward the middle of an outcrop.</summary>
        private void PlaceRocks(MapGrid map, int[] depth)
        {
            float cell = map.CellSizeUnits;
            for (int cy = 0; cy < map.Height; cy += 2)
            {
                for (int cx = 0; cx < map.Width; cx += 2)
                {
                    // One boulder per 2 x 2 block of cells that has any rock in it.
                    int count = 0, deepest = 0;
                    float sumX = 0f, sumZ = 0f;
                    for (int dy = 0; dy < 2; dy++)
                    {
                        for (int dx = 0; dx < 2; dx++)
                        {
                            int x = cx + dx, y = cy + dy;
                            if (map.KindAt(x, y) != TerrainKind.Rock) continue;
                            count++;
                            sumX += (x + 0.5f) * cell;
                            sumZ += (y + 0.5f) * cell;
                            deepest = Mathf.Max(deepest, depth[y * map.Width + x]);
                        }
                    }
                    if (count == 0) continue;

                    Vector3 at = new Vector3(sumX / count + Range(-0.4f, 0.4f), 0f, sumZ / count + Range(-0.4f, 0.4f));
                    bool big = deepest >= 3 && Chance(0.6f);
                    Prop? prop = Pick(big ? BigRocks : MediumRocks);
                    if (prop == null) continue;

                    // Rim boulders stay close to the blocked cells. Inner ones overlap freely.
                    float footprint = big ? Mathf.Min(7.5f + deepest * 0.7f, 13f) : deepest <= 1 ? count * 0.6f + 2.6f : 6.4f;
                    float scale = footprint / prop.Footprint;
                    float tall = scale * Range(0.85f, 1.3f) * (1f + 0.12f * Mathf.Min(deepest, 6));
                    Add(Layer.Rock, prop, at + new Vector3(0f, -0.12f * tall, 0f), Range(0f, Mathf.Tau), new Vector3(scale, tall, scale));
                    RockCount++;

                    // A few loose stones spilling onto the grass around the rim.
                    if (deepest <= 1)
                    {
                        for (int n = 0; n < 2; n++)
                        {
                            Vector3 spill = at + new Vector3(Range(-3.5f, 3.5f), 0f, Range(-3.5f, 3.5f));
                            if (!IsOpen(map, spill)) continue;
                            Prop? pebble = Pick(Pebbles);
                            if (pebble == null) continue;
                            float size = Range(0.35f, 1.0f) / pebble.Footprint;
                            Add(Layer.Cover, pebble, spill, Range(0f, Mathf.Tau), Vector3.One * size);
                        }
                    }
                }
            }
        }

        /// <summary>Trees over every woodland cell, with bushes thick along the edge so it reads as a wall of green.</summary>
        private void PlaceForests(MapGrid map, int[] depth)
        {
            float cell = map.CellSizeUnits;
            for (int cy = 0; cy < map.Height; cy++)
            {
                for (int cx = 0; cx < map.Width; cx++)
                {
                    if (map.KindAt(cx, cy) != TerrainKind.Forest) continue;
                    int d = depth[cy * map.Width + cx];
                    Vector3 at = new Vector3((cx + Range(0.15f, 0.85f)) * cell, 0f, (cy + Range(0.15f, 0.85f)) * cell);

                    if (d >= DeepWoods)
                    {
                        // About one tree per 9 x 9 m, half as big again: the canopy still closes.
                        if (Chance(0.05f)) PlaceTree(at, cx, cy, 1.45f, deep: true);
                        continue;
                    }

                    // About one tree per 6 x 6 m. Canopies are wider than that, so they close over.
                    if (Chance(0.11f))
                    {
                        PlaceTree(at, cx, cy, d <= 1 ? 0.8f : 1f, deep: false);
                    }
                    if (d <= 1 && Chance(0.55f))
                    {
                        Prop? bush = Pick(Bushes);
                        if (bush != null)
                        {
                            Add(Layer.Bush, bush, at, Range(0f, Mathf.Tau), Vector3.One * Range(0.8f, 1.25f));
                        }
                    }
                    else if (Chance(0.12f))
                    {
                        Prop? plant = Pick(Undergrowth);
                        if (plant != null)
                        {
                            Add(Layer.Cover, plant, at, Range(0f, Mathf.Tau), Vector3.One * Range(0.7f, 1.1f));
                            CoverCount++;
                        }
                    }
                }
            }
        }

        private void PlaceTree(Vector3 at, int cx, int cy, float sizeFactor, bool deep)
        {
            // Each stretch of woodland leans toward one kind of tree, so groves have character.
            float mix = Noise(cx / 34f, cy / 34f + 100f);
            string[] family;
            float min, max;
            float roll = (float)_random.NextDouble();
            if (mix < 0.36f)
            {
                if (roll < 0.12f) { family = GiantPines; min = 0.6f; max = 0.8f; }
                else if (roll < 0.85f) { family = Pines; min = 1.4f; max = 2.0f; }
                else { family = CommonTrees; min = 1.4f; max = 1.9f; }
            }
            else if (mix < 0.6f)
            {
                if (roll < 0.75f) { family = CommonTrees; min = 1.4f; max = 2.0f; }
                else { family = TallTrees; min = 0.7f; max = 0.95f; }
            }
            else
            {
                if (roll < 0.5f) { family = Birches; min = 0.8f; max = 1.1f; }
                else if (roll < 0.9f) { family = CommonTrees; min = 1.4f; max = 2.0f; }
                else { family = TallTrees; min = 0.7f; max = 0.95f; }
            }

            // Deep in the woods every tree of a family in the same stretch is the same model,
            // so a stretch draws in a couple of batches instead of fifteen.
            Prop? tree = deep
                ? Load(family[(Mathf.FloorToInt(at.X / ChunkSize) * 7 + Mathf.FloorToInt(at.Z / ChunkSize) * 13) % family.Length])
                : Pick(family);
            if (tree == null) return;
            float scale = Range(min, max) * sizeFactor;
            Add(deep ? Layer.DeepTree : Layer.Tree, tree, at, Range(0f, Mathf.Tau), new Vector3(scale, scale * Range(0.92f, 1.1f), scale));
            TreeCount++;
        }

        /// <summary>Grass, flowers and stones on open ground, in drifts rather than an even carpet.</summary>
        private void PlaceGroundCover(MapGrid map)
        {
            float width = map.Width * map.CellSizeUnits, depth = map.Height * map.CellSizeUnits;
            const float tile = 16f;
            // The same lushness up close on any map, but no more than about 170,000 tries
            // in all: on a very large map the grass thins out rather than multiplying.
            int tiles = Mathf.CeilToInt(width / tile) * Mathf.CeilToInt(depth / tile);
            int triesPerTile = Mathf.Clamp(170000 / Mathf.Max(tiles, 1), 8, 42);

            for (float z0 = 0f; z0 < depth; z0 += tile)
            {
                for (float x0 = 0f; x0 < width; x0 += tile)
                {
                    for (int n = 0; n < triesPerTile; n++)
                    {
                        Vector3 at = new Vector3(x0 + Range(0f, tile), 0f, z0 + Range(0f, tile));
                        if (!IsOpen(map, at)) continue;

                        float drift = Noise(at.X / 26f, at.Z / 26f);
                        if (drift < 0.32f && Chance(0.8f)) continue;        // leave some ground bare

                        float bloom = Noise(at.X / 18f + 50f, at.Z / 18f + 50f);
                        float roll = (float)_random.NextDouble();
                        Prop? prop;
                        float height;
                        if (bloom > 0.68f && roll < 0.45f) { prop = Pick(Flowers); height = Range(0.4f, 0.65f); }
                        else if (roll < 0.84f) { prop = Pick(Grasses); height = Range(0.4f, 0.8f); }
                        else if (roll < 0.88f) { prop = Pick(Flowers); height = Range(0.4f, 0.6f); }
                        else if (roll < 0.95f) { prop = Pick(SmallPlants); height = Range(0.3f, 0.5f); }
                        else { prop = Pick(Pebbles); height = Range(0.12f, 0.32f); }
                        if (prop == null) continue;

                        float scale = height / Mathf.Max(prop.Height, 0.05f);
                        Add(Layer.Cover, prop, at, Range(0f, Mathf.Tau), Vector3.One * scale);
                        CoverCount++;
                    }
                }
            }
        }

        /// <summary>Woods and the odd crag beyond the map edge, so the battlefield does not end in a void.</summary>
        private void PlaceSurroundings(MapGrid map)
        {
            float width = map.Width * map.CellSizeUnits, depth = map.Height * map.CellSizeUnits;
            const float step = 12f, reach = 84f;

            for (float z = -reach; z < depth + reach; z += step)
            {
                for (float x = -reach; x < width + reach; x += step)
                {
                    Vector3 at = new Vector3(x + Range(0f, step), 0f, z + Range(0f, step));
                    float outside = Mathf.Max(Mathf.Max(-at.X, at.X - width), Mathf.Max(-at.Z, at.Z - depth));
                    if (outside < 5f) continue;                     // keep clear of the playable ground

                    float thinning = 1f - outside / reach;          // dense at the edge, sparse far out
                    if (Chance(0.5f * thinning + 0.08f))
                    {
                        PlaceTree(at, (int)(at.X / 2f), (int)(at.Z / 2f), 1.1f, deep: false);
                    }
                    else if (Chance(0.05f))
                    {
                        Prop? rock = Pick(BigRocks);
                        if (rock == null) continue;
                        float scale = Range(6f, 12f) / rock.Footprint;
                        Add(Layer.Rock, rock, at + new Vector3(0f, -0.3f, 0f), Range(0f, Mathf.Tau), new Vector3(scale, scale * Range(0.9f, 1.5f), scale));
                        RockCount++;
                    }
                    else if (Chance(0.25f))
                    {
                        Prop? bush = Pick(Bushes);
                        if (bush != null) Add(Layer.Bush, bush, at, Range(0f, Mathf.Tau), Vector3.One * Range(0.9f, 1.5f));
                    }
                }
            }
        }

        // ---- batching: one MultiMesh per kit mesh per chunk of ground ---------------------------------

        private void Add(Layer layer, Prop prop, Vector3 position, float yaw, Vector3 scale)
        {
            int chunkX = Mathf.FloorToInt(position.X / ChunkSize), chunkZ = Mathf.FloorToInt(position.Z / ChunkSize);
            var key = (layer, chunkX, chunkZ, prop);
            if (!_batches.TryGetValue(key, out List<Transform3D>? list))
            {
                list = new List<Transform3D>();
                _batches[key] = list;
            }
            Basis basis = new Basis(Vector3.Up, yaw) * Basis.FromScale(scale);
            list.Add(new Transform3D(basis, position));
        }

        private void Flush()
        {
            foreach (KeyValuePair<(Layer, int, int, Prop), List<Transform3D>> batch in _batches)
            {
                Layer layer = batch.Key.Item1;
                Prop prop = batch.Key.Item4;
                List<Transform3D> placements = batch.Value;

                foreach (Part part in prop.Parts)
                {
                    float[] buffer = new float[placements.Count * 12];
                    for (int i = 0; i < placements.Count; i++)
                    {
                        Transform3D t = placements[i] * part.Local;
                        int o = i * 12;
                        buffer[o + 0] = t.Basis.X.X; buffer[o + 1] = t.Basis.Y.X; buffer[o + 2] = t.Basis.Z.X; buffer[o + 3] = t.Origin.X;
                        buffer[o + 4] = t.Basis.X.Y; buffer[o + 5] = t.Basis.Y.Y; buffer[o + 6] = t.Basis.Z.Y; buffer[o + 7] = t.Origin.Y;
                        buffer[o + 8] = t.Basis.X.Z; buffer[o + 9] = t.Basis.Y.Z; buffer[o + 10] = t.Basis.Z.Z; buffer[o + 11] = t.Origin.Z;
                    }

                    MultiMesh mesh = new MultiMesh
                    {
                        TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                        Mesh = part.Mesh,
                        InstanceCount = placements.Count,
                    };
                    mesh.Buffer = buffer;

                    MultiMeshInstance3D node = new MultiMeshInstance3D { Multimesh = mesh };
                    // Small plants neither cast shadows nor draw from far away: there are
                    // thousands of them and neither would be noticed.
                    if (layer == Layer.Cover)
                    {
                        node.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                        node.VisibilityRangeEnd = 230f;
                        node.VisibilityRangeEndMargin = 25f;
                        node.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Self;
                    }
                    else if (layer == Layer.Bush)
                    {
                        node.VisibilityRangeEnd = 520f;
                    }
                    else if (layer == Layer.DeepTree)
                    {
                        // Under a closed canopy a tree's own shadow shows nowhere, and drawing
                        // every one of them into the shadow map is most of what a forest costs.
                        node.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                    }
                    AddChild(node);
                }
            }
            _batches.Clear();
        }

        // ---- loading kit scenes -----------------------------------------------------------------------

        private Prop? Pick(string[] names)
        {
            return Load(names[_random.Next(names.Length)]);
        }

        /// <summary>
        /// Opens a kit scene once and keeps its meshes. Each mesh is copied with the
        /// material its scene shows it with, because a MultiMesh draws a mesh's own
        /// materials and ignores overrides set on the scene's nodes.
        /// </summary>
        private static Prop? Load(string name)
        {
            if (Library.TryGetValue(name, out Prop? cached)) return cached;

            Prop? prop = null;
            PackedScene? scene = Open(SceneFolder + name + ".tscn");
            if (scene == null)
            {
                GD.PushWarning("Scenery: missing kit scene " + name);
            }
            else
            {
                Node root = scene.Instantiate();
                List<Part> parts = new List<Part>();
                Aabb bounds = new Aabb();
                bool first = true;
                Collect(root, Transform3D.Identity, parts, ref bounds, ref first);
                root.Free();
                if (parts.Count > 0) prop = new Prop { Name = name, Parts = parts.ToArray(), Bounds = bounds };
            }
            Library[name] = prop;
            return prop;
        }

        private static void Collect(Node node, Transform3D parent, List<Part> parts, ref Aabb bounds, ref bool first)
        {
            Transform3D here = node is Node3D spatial ? parent * spatial.Transform : parent;
            if (node is MeshInstance3D instance && instance.Mesh != null)
            {
                Mesh mesh = instance.Mesh;
                bool copied = false;
                for (int s = 0; s < mesh.GetSurfaceCount(); s++)
                {
                    Material? shown = instance.GetActiveMaterial(s);
                    if (shown == null || shown == mesh.SurfaceGetMaterial(s)) continue;
                    if (!copied)
                    {
                        mesh = (Mesh)mesh.Duplicate();
                        copied = true;
                    }
                    mesh.SurfaceSetMaterial(s, shown);
                }
                parts.Add(new Part { Mesh = mesh, Local = here });

                Aabb box = here * mesh.GetAabb();
                bounds = first ? box : bounds.Merge(box);
                first = false;
            }
            foreach (Node child in node.GetChildren()) Collect(child, here, parts, ref bounds, ref first);
        }

        // ---- small helpers ----------------------------------------------------------------------------

        private static bool IsOpen(MapGrid map, Vector3 at)
        {
            float cell = map.CellSizeUnits;
            int cx = Mathf.FloorToInt(at.X / cell), cy = Mathf.FloorToInt(at.Z / cell);
            return cx >= 0 && cy >= 0 && cx < map.Width && cy < map.Height && !map.IsBlockedCell(cx, cy);
        }

        private float Range(float min, float max)
        {
            return min + (float)_random.NextDouble() * (max - min);
        }

        private bool Chance(float probability)
        {
            return _random.NextDouble() < probability;
        }

        /// <summary>Smooth noise in 0..1, for patches and drifts. Decoration only.</summary>
        private static float Noise(float x, float y)
        {
            int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
            float fx = x - ix, fy = y - iy;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            float a = Lattice(ix, iy), b = Lattice(ix + 1, iy), c = Lattice(ix, iy + 1), d = Lattice(ix + 1, iy + 1);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        private static float Lattice(int x, int y)
        {
            uint h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
        }
    }
}
