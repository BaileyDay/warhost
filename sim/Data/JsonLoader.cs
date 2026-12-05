using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Warhost.Sim
{
    /// <summary>
    /// Turns the JSON in /data into integer structs. Decimal numbers are read as text
    /// and converted with <see cref="Fix.TryParse"/>, so a tunable written as 0.4
    /// becomes the same bits on every machine.
    ///
    /// Takes JSON text, not file paths: the caller decides how files are read (Godot's
    /// resource system in the game, plain file IO in tests).
    /// </summary>
    public static class JsonLoader
    {
        /// <summary>The unit a scenario regiment gets when it does not name one.</summary>
        public const string DefaultUnit = "human";

        private static readonly JsonDocumentOptions Options = new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };

        public static SimConfig LoadConfig(string simJson, string unitsJson)
        {
            SimConfig c = new SimConfig();

            using (JsonDocument doc = JsonDocument.Parse(simJson, Options))
            {
                JsonElement root = doc.RootElement;
                c.TickRate = Int(root, "tickRate");
                c.HashInterval = Int(root, "hashInterval");
                c.MapWidthUnits = Int(root, "mapWidth");
                c.MapHeightUnits = Int(root, "mapHeight");
                c.CellSizeUnits = Int(root, "cellSize");
                c.SoldierCapacity = Int(root, "soldierCapacity");
                c.RegimentCapacity = Int(root, "regimentCapacity");
                c.FlowFieldCacheSize = Int(root, "flowFieldCacheSize");

                c.SoldierRadius = Number(root, "soldierRadius").Raw;
                c.ContactRange = Number(root, "contactRange").Raw;
                c.SeparationStiffness = Number(root, "separationStiffness").Raw;
                c.Acceleration = Number(root, "acceleration").Raw;
                c.SlideFactor = Number(root, "slideFactor").Raw;
                c.FriendPushFactor = Number(root, "friendPushFactor").Raw;

                string style = Text(root, "formationStyle");
                if (style == "slots") c.FormationStyle = FormationStyle.Slots;
                else if (style == "fluid") c.FormationStyle = FormationStyle.Fluid;
                else throw new FormatException("formationStyle must be \"slots\" or \"fluid\"");
                c.FluidComfort = Number(root, "fluidComfort").Raw;
                c.FluidSpread = Number(root, "fluidSpread").Raw;
                c.SlotSpacing = Number(root, "slotSpacing").Raw;
                c.WideRanks = Int(root, "wideRanks");
                c.DeepFiles = Int(root, "deepFiles");
                c.MarchSpeedFactor = Number(root, "marchSpeedFactor").Raw;
                c.AnchorLeadLimit = Number(root, "anchorLeadLimit").Raw;
                c.RegimentTurnPerTick = Number(root, "regimentTurnPerTick").Raw;

                c.EngageRange = Number(root, "engageRange").Raw;
                c.HoldEngageRange = Number(root, "holdEngageRange").Raw;
                c.PursueRange = Number(root, "pursueRange").Raw;
                c.HoldLeash = Number(root, "holdLeash").Raw;

                c.AwarenessRange = Number(root, "awarenessRange").Raw;
                c.SoldierTurnPerTick = Number(root, "soldierTurnPerTick").Raw;
                c.AttackArcCos = Number(root, "attackArcCos").Raw;
                c.FlankArcCos = Number(root, "flankArcCos").Raw;
                c.FlankDamagePercent = Int(root, "flankDamagePercent");

                c.MarchBoost = Number(root, "marchBoost").Raw;
                c.MarchSafeRange = Number(root, "marchSafeRange").Raw;
                c.JoinRadius = Number(root, "joinRadius").Raw;
                c.MusterRegimentSize = Int(root, "musterRegimentSize");
                c.MaxRegimentSize = Int(root, "maxRegimentSize");

                c.HqHealth = Int(root, "hqHealth");
                c.BarracksHealth = Int(root, "barracksHealth");
                c.BuildingDefense = Int(root, "buildingDefense");
                c.BuildingReach = Number(root, "buildingReach").Raw;
                c.HqIncome = Int(root, "hqIncomePerSecond");
                c.MineIncome = Int(root, "mineIncomePerSecond");
                c.SoldierCost = Int(root, "soldierCost");
                c.BarracksCost = Int(root, "barracksCost");
                c.BarracksBuildTicks = Int(root, "barracksBuildTicks");
                c.BarracksSpawnTicks = Int(root, "barracksSpawnTicks");
                c.BarracksTier2Cost = root.TryGetProperty("barracksTier2Cost", out _) ? Int(root, "barracksTier2Cost") : 400;
                c.BarracksTier2BuildTicks = root.TryGetProperty("barracksTier2BuildTicks", out _) ? Int(root, "barracksTier2BuildTicks") : 350;
                c.GuardCost = root.TryGetProperty("guardCost", out _) ? Int(root, "guardCost") : 18;
                c.GuardSpawnTicks = root.TryGetProperty("guardSpawnTicks", out _) ? Int(root, "guardSpawnTicks") : 8;
                c.ArcheryRangeHealth = Int(root, "archeryRangeHealth");
                c.ArcheryRangeCost = Int(root, "archeryRangeCost");
                c.ArcheryRangeBuildTicks = Int(root, "archeryRangeBuildTicks");
                c.StablesHealth = root.TryGetProperty("stablesHealth", out _) ? Int(root, "stablesHealth") : c.BarracksHealth;
                c.StablesCost = root.TryGetProperty("stablesCost", out _) ? Int(root, "stablesCost") : 500;
                c.StablesBuildTicks = root.TryGetProperty("stablesBuildTicks", out _) ? Int(root, "stablesBuildTicks") : c.BarracksBuildTicks;
                c.StablesSpawnTicks = root.TryGetProperty("stablesSpawnTicks", out _) ? Int(root, "stablesSpawnTicks") : c.BarracksSpawnTicks;
                c.RiderCost = root.TryGetProperty("riderCost", out _) ? Int(root, "riderCost") : c.SoldierCost * 2;
                c.CaptureRadius = Number(root, "captureRadius").Raw;
                c.CaptureThreshold = Int(root, "captureThreshold");
                c.CaptureRateCap = Int(root, "captureRateCap");
                c.HqFood = Int(root, "hqFood");
                c.FarmFood = Int(root, "farmFood");
                c.FarmCost = Int(root, "farmCost");
                c.FarmBuildTicks = Int(root, "farmBuildTicks");
                c.FarmHealth = Int(root, "farmHealth");
                c.FarmMaxUpgrades = root.TryGetProperty("farmMaxUpgrades", out _) ? Int(root, "farmMaxUpgrades") : 3;
                c.FarmUpgradeCost = root.TryGetProperty("farmUpgradeCost", out _) ? Int(root, "farmUpgradeCost") : 250;
                c.FarmUpgradeBuildTicks = root.TryGetProperty("farmUpgradeBuildTicks", out _) ? Int(root, "farmUpgradeBuildTicks") : 250;
                c.FarmUpgradeFood = root.TryGetProperty("farmUpgradeFood", out _) ? Int(root, "farmUpgradeFood") : c.FarmFood;
                c.GoblinCampIncome = root.TryGetProperty("goblinCampIncomePerSecond", out _) ? Int(root, "goblinCampIncomePerSecond") : 10;
                c.GoblinInitialCount = root.TryGetProperty("goblinInitialCount", out _) ? Int(root, "goblinInitialCount") : 20;
                c.GoblinWaveStep = root.TryGetProperty("goblinWaveStep", out _) ? Int(root, "goblinWaveStep") : 8;
                c.GoblinSpawnTicks = root.TryGetProperty("goblinSpawnTicks", out _) ? Int(root, "goblinSpawnTicks") : 900;
                c.GoblinMaxAlive = root.TryGetProperty("goblinMaxAlive", out _) ? Int(root, "goblinMaxAlive") : 120;
                c.GoblinWanderRadius = root.TryGetProperty("goblinWanderRadius", out _) ? Int(root, "goblinWanderRadius") : 34;
            }

            if (c.TickRate <= 0) throw new FormatException("tickRate must be positive");
            if (c.HashInterval <= 0) throw new FormatException("hashInterval must be positive");
            if (c.WideRanks <= 0 || c.DeepFiles <= 0) throw new FormatException("wideRanks and deepFiles must be positive");
            if (c.SoldierRadius <= 0) throw new FormatException("soldierRadius must be positive");
            if (c.RegimentCapacity > short.MaxValue) throw new FormatException("regimentCapacity is too large");
            if (c.BarracksSpawnTicks <= 0 || c.CaptureThreshold <= 0 || c.MusterRegimentSize <= 0)
                throw new FormatException("barracksSpawnTicks, captureThreshold and musterRegimentSize must be positive");

            using (JsonDocument doc = JsonDocument.Parse(unitsJson, Options))
            {
                JsonElement units = Required(doc.RootElement, "units");
                List<UnitStats> list = new List<UnitStats>();
                for (int i = 0; i < units.GetArrayLength(); i++)
                {
                    JsonElement u = units[i];
                    UnitStats s = default;
                    s.Name = Text(u, "name");
                    s.MaxHp = Int(u, "health");
                    s.Attack = Int(u, "attack");
                    s.Defense = Int(u, "defense");
                    s.CooldownTicks = Int(u, "cooldownTicks");
                    // Speed is written in units per second.
                    s.SpeedPerTick = (Number(u, "speed") / c.TickRate).Raw;
                    s.Range = u.TryGetProperty("range", out _) ? Number(u, "range").Raw : 0;
                    s.Food = u.TryGetProperty("food", out _) ? Int(u, "food") : 1;
                    s.Faction = u.TryGetProperty("faction", out JsonElement faction) ? faction.GetString() ?? s.Name : s.Name;
                    s.Title = u.TryGetProperty("title", out JsonElement title) ? title.GetString() ?? s.Faction : s.Faction;
                    s.DrawWidth = u.TryGetProperty("width", out _) ? Number(u, "width").Raw : Fix.OneRaw;
                    s.DrawHeight = u.TryGetProperty("height", out _) ? Number(u, "height").Raw : Fix.OneRaw;
                    if (s.MaxHp <= 0 || s.CooldownTicks <= 0) throw new FormatException("unit '" + s.Name + "' needs positive health and cooldownTicks");
                    if (s.Food < 0) throw new FormatException("unit '" + s.Name + "' cannot eat less than nothing");
                    if (s.Attack < 0 || s.Defense < 0) throw new FormatException("unit '" + s.Name + "' cannot have negative attack or defense");
                    list.Add(s);
                }
                c.Units = list.ToArray();
            }
            if (c.HqFood < 0 || c.FarmFood < 0) throw new FormatException("hqFood and farmFood cannot be negative");
            if (c.Units.Length == 0) throw new FormatException("units.json defines no units");
            if (c.Units.Length > 255) throw new FormatException("too many unit types");

            return c;
        }

        public static ScenarioDef LoadScenario(string json)
        {
            ScenarioDef s = new ScenarioDef();
            using JsonDocument doc = JsonDocument.Parse(json, Options);
            JsonElement root = doc.RootElement;

            s.Name = Text(root, "name");
            if (root.TryGetProperty("description", out JsonElement description)) s.Description = description.GetString() ?? "";
            if (root.TryGetProperty("seed", out JsonElement seed)) s.Seed = seed.GetUInt64();
            if (root.TryGetProperty("teams", out JsonElement teams)) s.TeamCount = teams.GetInt32();
            if (root.TryGetProperty("mapWidth", out _)) s.MapWidth = Int(root, "mapWidth");
            if (root.TryGetProperty("mapHeight", out _)) s.MapHeight = Int(root, "mapHeight");

            if (root.TryGetProperty("towns", out JsonElement towns))
            {
                s.Towns = new TownDef[towns.GetArrayLength()];
                for (int i = 0; i < s.Towns.Length; i++)
                {
                    JsonElement t = towns[i];
                    TownDef town = default;
                    town.Team = (byte)Int(t, "team");
                    town.Unit = t.TryGetProperty("unit", out JsonElement townUnit) ? townUnit.GetString() ?? DefaultUnit : DefaultUnit;
                    town.X = Number(t, "x");
                    town.Y = Number(t, "y");
                    town.FaceX = Int(t, "faceX");
                    town.FaceY = Int(t, "faceY");
                    if (town.FaceX * town.FaceX + town.FaceY * town.FaceY != 1)
                        throw new FormatException("a town must face straight along one axis: faceX, faceY one of (1,0), (-1,0), (0,1), (0,-1)");
                    town.Gold = t.TryGetProperty("gold", out _) ? Int(t, "gold") : 0;
                    town.Barracks = t.TryGetProperty("barracks", out _) ? Int(t, "barracks") : 0;
                    town.Ai = t.TryGetProperty("ai", out JsonElement ai) && ai.GetBoolean();
                    s.Towns[i] = town;
                    if (town.Team + 1 > s.TeamCount) s.TeamCount = town.Team + 1;
                }
            }

            if (root.TryGetProperty("mines", out JsonElement mines))
            {
                s.MineX = new Fix[mines.GetArrayLength()];
                s.MineY = new Fix[s.MineX.Length];
                for (int i = 0; i < s.MineX.Length; i++)
                {
                    JsonElement m = mines[i];
                    if (m.GetArrayLength() != 2 || !Fix.TryParse(m[0].GetRawText(), out s.MineX[i]) || !Fix.TryParse(m[1].GetRawText(), out s.MineY[i]))
                        throw new FormatException("mines entries are [x, y] in world units");
                }
                s.MineIsGoblinCamp = new bool[s.MineX.Length];
                if (root.TryGetProperty("goblinCampIndices", out JsonElement camps))
                {
                    for (int i = 0; i < camps.GetArrayLength(); i++)
                    {
                        int idx = camps[i].GetInt32();
                        if (idx >= 0 && idx < s.MineIsGoblinCamp.Length) s.MineIsGoblinCamp[idx] = true;
                    }
                }
            }

            List<CellRect> blockedRects = new List<CellRect>();
            if (root.TryGetProperty("blockedCells", out JsonElement blocked))
            {
                for (int i = 0; i < blocked.GetArrayLength(); i++)
                {
                    JsonElement b = blocked[i];
                    int n = b.GetArrayLength();
                    if (n != 4 && n != 5) throw new FormatException("blockedCells entries are [x, y, width, height] in cells, with an optional kind");
                    TerrainKind kind = n == 5 ? ParseKind(b[4].GetString()) : TerrainKind.Rock;
                    blockedRects.Add(new CellRect(b[0].GetInt32(), b[1].GetInt32(), b[2].GetInt32(), b[3].GetInt32(), kind));
                }
            }
            if (root.TryGetProperty("blockedBlobs", out JsonElement blobs))
            {
                for (int i = 0; i < blobs.GetArrayLength(); i++)
                {
                    JsonElement b = blobs[i];
                    int rx = Int(b, "rx");
                    int ry = b.TryGetProperty("ry", out _) ? Int(b, "ry") : rx;
                    TerrainKind kind = b.TryGetProperty("kind", out JsonElement k) ? ParseKind(k.GetString()) : TerrainKind.Rock;
                    AddEllipse(blockedRects, Int(b, "x"), Int(b, "y"), rx, ry, kind);
                }
            }
            s.Blocked = blockedRects.ToArray();

            JsonElement regiments = Required(root, "regiments");
            s.Regiments = new RegimentSpawn[regiments.GetArrayLength()];
            for (int i = 0; i < s.Regiments.Length; i++)
            {
                JsonElement r = regiments[i];
                RegimentSpawn spawn = default;
                spawn.Team = (byte)Int(r, "team");
                spawn.Unit = r.TryGetProperty("unit", out JsonElement unit) ? unit.GetString() ?? DefaultUnit : DefaultUnit;
                spawn.X = Number(r, "x");
                spawn.Y = Number(r, "y");
                spawn.FaceX = r.TryGetProperty("faceX", out _) ? Number(r, "faceX") : Fix.One;
                spawn.FaceY = r.TryGetProperty("faceY", out _) ? Number(r, "faceY") : Fix.Zero;
                spawn.Count = Int(r, "count");
                spawn.Formation = r.TryGetProperty("formation", out JsonElement f) ? ParseFormation(f.GetString()) : Formation.Wide;
                spawn.Mode = r.TryGetProperty("mode", out JsonElement m) ? ParseMode(m.GetString()) : RegimentMode.Hold;
                s.Regiments[i] = spawn;
            }

            if (root.TryGetProperty("orders", out JsonElement orders))
            {
                s.Orders = new ScenarioOrder[orders.GetArrayLength()];
                for (int i = 0; i < s.Orders.Length; i++)
                {
                    JsonElement o = orders[i];
                    ScenarioOrder order = default;
                    order.Tick = o.TryGetProperty("tick", out JsonElement tick) ? tick.GetInt32() : 1;
                    order.Regiment = Int(o, "regiment");
                    string type = Text(o, "type");
                    switch (type)
                    {
                        case "move": order.Type = CommandType.Move; break;
                        case "attackMove": order.Type = CommandType.AttackMove; break;
                        case "hold": order.Type = CommandType.Hold; break;
                        case "formation": order.Type = CommandType.SetFormation; break;
                        default: throw new FormatException("unknown order type '" + type + "'");
                    }
                    if (order.Type == CommandType.Move || order.Type == CommandType.AttackMove)
                    {
                        order.X = Number(o, "x");
                        order.Y = Number(o, "y");
                    }
                    if (order.Type == CommandType.SetFormation) order.Formation = ParseFormation(Text(o, "formation"));
                    s.Orders[i] = order;
                }
            }

            return s;
        }

        /// <summary>
        /// Turns an ellipse (centre and radii in cells) into one row of cells per line,
        /// using whole-number arithmetic only so every machine blocks the same cells.
        /// </summary>
        public static void AddEllipse(List<CellRect> rects, int cx, int cy, int rx, int ry, TerrainKind kind)
        {
            if (rx < 0 || ry < 0) throw new FormatException("blob radii must not be negative");
            long rx2 = (long)rx * rx, ry2 = (long)ry * ry;
            for (int dy = -ry; dy <= ry; dy++)
            {
                // Largest half-width w with (w / rx)^2 + (dy / ry)^2 <= 1.
                int half = ry == 0 ? rx : (int)Fix.SqrtFloor((ulong)((ry2 - (long)dy * dy) * rx2 / ry2));
                rects.Add(new CellRect(cx - half, cy + dy, 2 * half + 1, 1, kind));
            }
        }

        public static TerrainKind ParseKind(string? text)
        {
            switch (text)
            {
                case "rock": return TerrainKind.Rock;
                case "forest": return TerrainKind.Forest;
                default: throw new FormatException("unknown terrain kind '" + text + "' (rock or forest)");
            }
        }

        public static Formation ParseFormation(string? text)
        {
            switch (text)
            {
                case "wide": return Formation.Wide;
                case "deep": return Formation.Deep;
                case "wedge": return Formation.Wedge;
                case "mob": return Formation.Mob;
                default: throw new FormatException("unknown formation '" + text + "' (wide, deep, wedge or mob)");
            }
        }

        public static RegimentMode ParseMode(string? text)
        {
            switch (text)
            {
                case "hold": return RegimentMode.Hold;
                case "attackMove": return RegimentMode.AttackMove;
                case "move": return RegimentMode.Move;
                default: throw new FormatException("unknown mode '" + text + "' (hold, attackMove or move)");
            }
        }

        private static JsonElement Required(JsonElement parent, string name)
        {
            if (!parent.TryGetProperty(name, out JsonElement value)) throw new FormatException("missing \"" + name + "\"");
            return value;
        }

        private static int Int(JsonElement parent, string name)
        {
            JsonElement value = Required(parent, name);
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int result))
                throw new FormatException("\"" + name + "\" must be a whole number");
            return result;
        }

        private static string Text(JsonElement parent, string name)
        {
            JsonElement value = Required(parent, name);
            if (value.ValueKind != JsonValueKind.String) throw new FormatException("\"" + name + "\" must be text");
            return value.GetString() ?? "";
        }

        /// <summary>Reads a JSON number through its text, never through a float.</summary>
        private static Fix Number(JsonElement parent, string name)
        {
            JsonElement value = Required(parent, name);
            if (value.ValueKind != JsonValueKind.Number || !Fix.TryParse(value.GetRawText(), out Fix result))
                throw new FormatException("\"" + name + "\" must be a plain decimal number (no exponent, at most 9 decimals)");
            return result;
        }
    }
}
