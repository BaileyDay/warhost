using Godot;
using Warhost.Sim;

namespace Warhost.View
{
    /// <summary>
    /// Fix-to-float conversion, and the mapping from the sim's flat map to the 3D world.
    /// Lives in the view on purpose: floats are for drawing only and must never flow
    /// back into the sim.
    ///
    /// The sim is 2D. Sim (x, y) is drawn at world (x, 0, y): the ground is the XZ plane,
    /// Y is up, and one sim unit is one metre.
    /// </summary>
    public static class FixView
    {
        public const float RawToUnits = 1f / Fix.OneRaw;

        public static float ToFloat(int raw)
        {
            return raw * RawToUnits;
        }

        /// <summary>A sim position as a point on the ground.</summary>
        public static Vector3 ToGround(int rawX, int rawY, float height = 0f)
        {
            return new Vector3(rawX * RawToUnits, height, rawY * RawToUnits);
        }

        /// <summary>World distance to Fix, for building commands from a mouse click.</summary>
        public static Fix ToFix(float units)
        {
            return Fix.FromRaw(Mathf.RoundToInt(units * Fix.OneRaw));
        }
    }

    public static class TeamColors
    {
        public static readonly Color[] Body =
        {
            new Color(0.22f, 0.48f, 1.00f),
            new Color(1.00f, 0.27f, 0.22f),
            new Color(0.10f, 0.95f, 0.60f),     // a cool, bright green: plain green vanishes against the grass
            new Color(0.95f, 0.78f, 0.25f),
            new Color(0.66f, 0.38f, 0.96f),
            new Color(1.00f, 0.55f, 0.12f),
            new Color(1.00f, 0.48f, 0.76f),
            new Color(0.92f, 0.92f, 0.92f),
            new Color(0.86f, 0.36f, 0.10f),     // CreepTeam (Goblins): warm tribal jungle-orange
        };

        // One per side the simulation can hold (Simulation.MaxTeams).
        public static readonly string[] Name = { "Blue", "Red", "Green", "Yellow", "Purple", "Orange", "Pink", "White", "Goblins" };
    }
}
