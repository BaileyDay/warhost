namespace Warhost.View
{
    /// <summary>
    /// Which part of the body each piece of a soldier model is, for the ragdolls
    /// (<see cref="RagdollRig"/>). The models are built from separate blocks with no skeleton,
    /// so this table is the skeleton: for every block, the middle of its bounds in
    /// centimetres and the bone it belongs to. A block is given the bone of the nearest
    /// entry, so a model that is touched up still sorts itself out; a model that is rebuilt
    /// from scratch wants its entries looked at again.
    /// Bones: 0 pelvis, 1 torso, 2 head, 3 arm (z-), 4 arm (z+), 5 leg (z-), 6 leg (z+),
    /// 7 weapon, 8 second weapon. Model space is x forward, y up, z across.
    /// </summary>
    internal static class RagdollParts
    {
        // In the order of SoldierLayer's models: human, orc, elf, then their archers.
        public static readonly short[][] Blocks =
        {
            new short[]    // human_peasant.gltf, the block peasant the farmer replaced. Not read: human_farmer.glb is painted and names its own pieces.
            {
                2, 142, 0, 2,   3, 135, 0, 2,   3, 129, 0, 2,   6, 118, 0, 2,   18, 117, 0, 2,   -1, 115, 0, 2,
                111, 102, 3, 7,   111, 102, 19, 7,   106, 102, -13, 7,   1, 99, 0, 1,   93, 95, 5, 7,   88, 94, 6, 7,
                11, 89, -28, 3,   -1, 87, 32, 4,   4, 80, 0, 1,   43, 83, 14, 3,   30, 82, -6, 3,   32, 80, 16, 7,
                3, 77, 27, 4,   10, 74, 20, 4,   0, 59, 0, 0,   0, 47, 0, 0,   4, 28, -10, 5,   -5, 28, 10, 6,
                9, 6, -11, 5,   -7, 6, 11, 6,
            },
            new short[]    // orc.gltf, the block orc the brute replaced. Not read: orc_brute.glb is painted and names its own pieces.
            {
                15, 149, 0, 2,   24, 137, 0, 2,   34, 133, 0, 2,   20, 130, -20, 2,   20, 130, 20, 2,   25, 128, 0, 2,
                7, 128, -43, 1,   40, 127, -6, 2,   40, 127, 6, 2,   17, 122, -42, 1,   74, 122, 0, 7,   33, 120, 0, 2,
                5, 117, 24, 1,   -2, 113, 0, 1,   5, 112, -31, 1,   90, 108, 20, 7,   -16, 106, 2, 1,   18, 97, -36, 3,
                46, 96, 17, 3,   6, 95, 39, 4,   9, 90, 0, 1,   36, 91, -9, 3,   40, 91, 19, 7,   12, 82, 35, 4,
                22, 79, 25, 4,   1, 63, 0, 0,   21, 63, 0, 0,   -6, 60, 34, 0,   -1, 50, 0, 0,   -5, 31, 15, 6,
                4, 31, -15, 5,   11, 7, -17, 5,   -9, 7, 17, 6,
            },
            new short[]    // elf.gltf, the block elf the dancer replaced. Not read: elf_dancer.glb is painted and names its own pieces.
            {
                3, 148, 0, 2,   5, 141, 0, 2,   -1, 136, -15, 2,   -1, 136, 15, 2,   -14, 136, 0, 2,   5, 133, 0, 2,
                3, 119, 0, 2,   -32, 116, 0, 2,   2, 111, 0, 1,   66, 112, 9, 7,   3, 102, -28, 3,   7, 102, 27, 4,
                43, 100, -47, 8,   4, 90, 0, 1,   34, 93, 23, 7,   21, 93, 28, 4,   11, 93, -34, 3,   30, 92, 24, 4,
                -17, 92, 0, 1,   27, 91, 25, 7,   23, 91, -36, 8,   20, 90, -34, 3,   17, 89, -32, 8,   0, 68, 0, 0,
                13, 68, 0, 0,   -34, 56, 0, 1,   -1, 54, 0, 0,   -6, 30, 9, 6,   6, 30, -9, 5,   12, 5, -10, 5,
                -11, 5, 10, 6,
            },
            new short[]    // human_archer.glb, the block archer the bowman replaced. Not read: human_bowman.glb is painted and names its own pieces.
            {
                37, 143, -2, 7,   -3, 132, 0, 2,   -24, 127, 0, 2,   2, 124, 0, 2,   45, 124, -2, 7,   24, 124, -2, 7,
                -27, 115, 7, 1,   -27, 115, 10, 1,   -27, 115, 13, 1,   -26, 110, 5, 1,   -26, 110, 8, 1,   -26, 110, 11, 1,
                49, 105, -2, 7,   -4, 104, 0, 1,   23, 95, 0, 7,   47, 95, 0, 7,   84, 95, 0, 7,   24, 95, -18, 3,
                46, 95, -8, 3,   18, 94, 4, 4,   12, 92, 20, 4,   49, 85, -2, 7,   -25, 83, 13, 1,   0, 78, 0, 1,
                45, 66, -2, 7,   24, 66, -2, 7,   0, 58, 0, 0,   37, 47, -2, 7,   0, 39, -12, 5,   0, 39, 12, 6,
                2, 13, -12, 5,   2, 13, 12, 6,
            },
            new short[]    // orc_archer.glb, the block spear-thrower the painted one replaced. Not read: orc_thrower.glb is painted and names its own pieces.
            {
                -47, 166, 37, 1,   -47, 166, 42, 1,   -47, 166, 32, 1,   8, 129, 0, 2,   95, 120, 34, 7,   122, 120, 34, 7,
                30, 120, 34, 7,   2, 119, -33, 1,   7, 118, 0, 2,   20, 115, -8, 2,   20, 115, 8, 2,   18, 108, 28, 4,
                2, 102, -28, 1,   -37, 101, 25, 1,   -37, 101, 15, 1,   -37, 101, 20, 1,   22, 90, -26, 3,   38, 90, -31, 3,
                39, 90, -45, 3,   -28, 86, 9, 1,   3, 82, 0, 1,   2, 80, 0, 1,   2, 58, 0, 0,   0, 52, 0, 0,
                0, 39, -15, 5,   0, 39, 15, 6,   2, 14, -15, 5,   2, 14, 15, 6,
            },
            new short[]    // elf_archer.glb, the block archer the elf bowman replaced. Not read: elf_bowman.glb is painted and names its own pieces.
            {
                34, 153, -2, 7,   -2, 135, 0, 2,   3, 134, 0, 2,   20, 131, -2, 7,   44, 131, -2, 7,   0, 128, -15, 2,
                0, 128, 15, 2,   2, 128, 0, 2,   -11, 122, 0, 2,   -29, 120, 7, 1,   -29, 120, 10, 1,   -29, 120, 13, 1,
                -28, 115, 5, 1,   -28, 115, 8, 1,   -28, 115, 11, 1,   49, 109, -2, 7,   19, 98, 0, 7,   80, 98, 0, 7,
                43, 98, 0, 7,   25, 98, -15, 3,   46, 98, -7, 3,   18, 97, 3, 4,   12, 96, 17, 4,   -27, 88, 13, 1,
                49, 87, -2, 7,   0, 82, 0, 1,   -16, 74, 0, 1,   20, 65, -2, 7,   44, 65, -2, 7,   0, 60, 0, 0,
                0, 44, -10, 5,   0, 44, 10, 6,   34, 43, -2, 7,   2, 16, -10, 5,   2, 16, 10, 6,
            },
        };

        // Where the joints are, per model: spine, neck, shoulder (z-), shoulder (z+),
        // hip (z-), hip (z+), each as x, y, z in metres.
        public static readonly float[][] Joints =
        {
            new[] { 0.01f, 0.88f, 0.00f,   0.04f, 1.13f, 0.01f,   0.12f, 1.10f, -0.19f,   -0.12f, 1.10f, 0.14f,   0.00f, 0.71f, -0.10f,   0.00f, 0.71f, 0.10f },    // human_farmer.glb (from its skeleton: tools/unit_convert prints them)
            new[] { 0.00f, 0.90f, 0.00f,   0.03f, 1.16f, 0.01f,   0.19f, 1.17f, -0.20f,   -0.08f, 1.20f, 0.24f,   0.00f, 0.73f, -0.11f,   0.00f, 0.73f, 0.10f },    // orc_brute.glb (from its skeleton: tools/unit_convert prints them)
            new[] { 0.01f, 0.91f, 0.00f,   0.03f, 1.18f, 0.00f,   0.04f, 1.14f, -0.15f,   -0.01f, 1.14f, 0.16f,   0.00f, 0.74f, -0.07f,   0.00f, 0.74f, 0.07f },    // elf_dancer.glb (from its skeleton: tools/unit_convert prints them)
            new[] { 0.01f, 0.86f, 0.00f,   0.02f, 1.13f, 0.00f,   0.19f, 1.09f, -0.08f,   -0.13f, 1.10f, 0.12f,   0.00f, 0.69f, -0.09f,   0.00f, 0.69f, 0.08f },    // human_bowman.glb (from its skeleton: tools/unit_convert prints them)
            new[] { 0.01f, 0.87f, 0.00f,   0.03f, 1.13f, 0.00f,   0.10f, 1.08f, -0.18f,   -0.09f, 1.08f, 0.15f,   0.00f, 0.70f, -0.09f,   0.00f, 0.70f, 0.09f },    // orc_thrower.glb (from its skeleton: tools/unit_convert prints them)
            new[] { 0.01f, 0.88f, 0.00f,   0.02f, 1.15f, 0.01f,   0.15f, 1.12f, -0.06f,   -0.11f, 1.10f, 0.09f,   0.00f, 0.70f, -0.07f,   0.00f, 0.70f, 0.07f },    // elf_bowman.glb (from its skeleton: tools/unit_convert prints them)
            new[] { 0.01f, 0.88f, 0.00f,   0.04f, 1.13f, 0.01f,   0.12f, 1.10f, -0.19f,   -0.12f, 1.10f, 0.14f,   0.00f, 0.71f, -0.10f,   0.00f, 0.71f, 0.10f },    // human_rider (fallback)
            new[] { 0.01f, 0.88f, 0.00f,   0.04f, 1.13f, 0.01f,   0.12f, 1.10f, -0.19f,   -0.12f, 1.10f, 0.14f,   0.00f, 0.71f, -0.10f,   0.00f, 0.71f, 0.10f },    // orc_rider (fallback)
            new[] { 0.01f, 0.88f, 0.00f,   0.04f, 1.13f, 0.01f,   0.12f, 1.10f, -0.19f,   -0.12f, 1.10f, 0.14f,   0.00f, 0.71f, -0.10f,   0.00f, 0.71f, 0.10f },    // elf_rider (fallback)
            new[] { 0.01f, 0.88f, 0.00f,   0.04f, 1.13f, 0.01f,   0.12f, 1.10f, -0.19f,   -0.12f, 1.10f, 0.14f,   0.00f, 0.71f, -0.10f,   0.00f, 0.71f, 0.10f },    // goblin (fallback)
            new[] { 0.01f, 0.88f, 0.00f,   0.04f, 1.13f, 0.01f,   0.12f, 1.10f, -0.19f,   -0.12f, 1.10f, 0.14f,   0.00f, 0.71f, -0.10f,   0.00f, 0.71f, 0.10f },    // goblin_shaman (fallback)
            new[] { 0.01f, 0.91f, 0.00f,   0.02f, 1.20f, 0.00f,   0.04f, 1.15f, -0.20f,   -0.03f, 1.14f, 0.20f,   0.00f, 0.73f, -0.10f,   0.00f, 0.73f, 0.09f },    // human_guard.glb (from its skeleton: tools/unit_convert prints them)
            new[] { -0.01f, 1.12f, 0.00f,  0.03f, 1.63f, 0.00f,   0.31f, 1.55f, -0.34f,   -0.13f, 1.65f, 0.38f,   0.00f, 0.84f, -0.18f,   0.00f, 0.84f, 0.18f },    // orc_ogre.glb (from its skeleton: tools/unit_convert prints them)
            new[] { 0.01f, 0.96f, 0.00f,   0.05f, 1.22f, 0.00f,   0.14f, 1.18f, -0.14f,   -0.04f, 1.21f, 0.15f,   0.00f, 0.78f, -0.08f,   0.00f, 0.78f, 0.08f },    // elf_warden.glb (from its skeleton: tools/unit_convert prints them)
        };
    }
}
