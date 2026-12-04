using System;
using Godot;
using Warhost.Sim;

namespace Warhost.View
{
    /// <summary>
    /// Pooled, distance-aware battlefield sound effects and dynamic ambience player.
    /// View-only: reads sim state via ReadOnlySpan and never mutates the simulation.
    ///
    /// Two kinds of sound live under <c>res://assets/audio/sfx/</c>. Weapons, impacts and gore
    /// come from two bought packs: Case Portman Audio's "Forge &amp; Fantasy" in <c>weapons/</c>
    /// and "GoreSFX" in <c>gore/</c>, each with only the files loaded here. Everything else
    /// (ambience, voices, orders, match cues) was generated with ElevenLabs and sits in the
    /// folder itself. Where a pack has a sound for something, the pack's is used: that is the
    /// owner's rule.
    ///
    /// Nothing here plays once per event. A melee lands hundreds of blows a second, so each
    /// kind of sound has a shortest gap between plays, picks one of several takes
    /// (<see cref="Bank"/>) at a slightly different pitch, and gets quieter as the camera
    /// pulls back.
    /// </summary>
    public partial class BattleAudio : Node
    {
        private const string SfxRoot = "res://assets/audio/sfx/";
        private const string WeaponPack = "weapons/";
        private const string GorePack = "gore/";
        private const int PoolSize = 32;
        private const int CueVoices = 4;
        private const int MaxWaiting = 24;
        private const float SilentDb = -60f;

        /// <summary>
        /// Several takes of one kind of sound, so nothing repeats obviously. Each take has
        /// the volume it is played at up close. That is set from measurement: ffmpeg's
        /// <c>volumedetect</c> gives a file's mean volume, and the play volume is chosen so
        /// that mean plus play volume comes to about -34 dB for a weapon striking (where
        /// the generated sword clashes sat), -36 for bows and arrows landing, and -40 for
        /// swings, gore and bodies falling. To add a take, put the file beside the others,
        /// add it to the bank in <see cref="_Ready"/> and give it a volume worked out the same way.
        /// </summary>
        private sealed class Bank
        {
            private AudioStream[] _takes = Array.Empty<AudioStream>();
            private float[] _volumeDb = Array.Empty<float>();
            private int _last = -1;

            public void Add(AudioStream? take, float volumeDb)
            {
                if (take == null) return;
                int n = _takes.Length;
                Array.Resize(ref _takes, n + 1);
                Array.Resize(ref _volumeDb, n + 1);
                _takes[n] = take;
                _volumeDb[n] = volumeDb;
            }

            /// <summary>A take at random, never the one played last. Null if the bank is empty.</summary>
            public AudioStream? Pick(Random rng, out float volumeDb)
            {
                volumeDb = 0f;
                int n = _takes.Length;
                if (n == 0) return null;
                int i = rng.Next(n);
                if (n > 1 && i == _last) i = (i + 1 + rng.Next(n - 1)) % n;
                _last = i;
                volumeDb = _volumeDb[i];
                return _takes[i];
            }
        }

        /// <summary>A sound that has been decided on but is not due yet: an arrow still in the air, a body still falling.</summary>
        private struct Waiting
        {
            public AudioStream? Stream;
            public float VolumeDb, Pitch, Delay;
        }

        private readonly AudioStreamPlayer[] _pool = new AudioStreamPlayer[PoolSize];
        private readonly ulong[] _voiceStarted = new ulong[PoolSize];
        /// <summary>Voices of their own for the sounds that tell the player something (a mine taken, the match won), so no battle cuts them short.</summary>
        private readonly AudioStreamPlayer[] _cues = new AudioStreamPlayer[CueVoices];
        private int _nextCue;
        private readonly Waiting[] _waiting = new Waiting[MaxWaiting];
        private int _waitingCount;

        /// <summary>
        /// Whether the wet sounds play. Follows the Blood setting, like the droplets and the
        /// stains. With it off, blows and kills still sound, as weapon on body.
        /// </summary>
        public bool Gore = true;

        // Continuous seamless looping ambient beds.
        private AudioStreamPlayer _meleeLoop = null!;
        private AudioStreamPlayer _windLoop = null!;
        private AudioStreamPlayer _forestLoop = null!;
        private AudioStreamPlayer _marchLoop = null!;
        private AudioStreamPlayer _humanLoop = null!;
        private AudioStreamPlayer _orcLoop = null!;
        private AudioStreamPlayer _elfLoop = null!;

        // Pack sounds, several takes of each.
        // A weapon landing in a melee: blade on blade, a heavier clash, weapon on body, a dull knock.
        private readonly Bank _clashLight = new Bank();
        private readonly Bank _clashStrong = new Bank();
        private readonly Bank _bodyBlow = new Bank();
        private readonly Bank _dullBlow = new Bank();
        // The weapon through the air, by people (see PeopleOf): pitchfork, cleaver, twin blades.
        private readonly Bank[] _swing = { new Bank(), new Bank(), new Bank() };
        private readonly Bank _bowRelease = new Bank();
        private readonly Bank _spearThrow = new Bank();
        private readonly Bank _arrowFlesh = new Bank();
        private readonly Bank _arrowMetal = new Bank();
        private readonly Bank _arrowWood = new Bank();
        // Gore: only with Gore on, and lower in the mix than the weapons.
        private readonly Bank _arrowWet = new Bank();
        private readonly Bank _blowWet = new Bank();
        private readonly Bank _killWet = new Bank();
        private readonly Bank _killSevered = new Bank();
        // A body reaching the ground (a thud with no blood in it, so it plays either way),
        // a building coming down, and the smith's anvil for a training order.
        private readonly Bank _bodyFall = new Bank();
        private readonly Bank _collapse = new Bank();
        private readonly Bank _anvil = new Bank();

        // One-shot SFX.
        private AudioStream? _soldierDeath;
        // Orders, as the soldiers answering them: blades put up to march, drawn to attack,
        // and set down heavily to hold.
        private readonly Bank _orderMove = new Bank();
        private readonly Bank _orderAttack = new Bank();
        private readonly Bank _orderHold = new Bank();
        private AudioStream? _barracksBuild;
        /// <summary>Two takes of the same sound (a banner planted, a horn), played turn about so it does not wear.</summary>
        private readonly AudioStream?[] _mineCaptured = new AudioStream?[2];
        private int _nextMineCaptured;
        /// <summary>One of your mines taken by somebody else: a war drum and a low horn.</summary>
        private AudioStream? _mineLost;
        private AudioStream? _victoryFanfare;
        private AudioStream? _defeatHorn;
        private AudioStream? _windGustTrees;
        private AudioStream? _birdsCrow;
        private AudioStream? _birdsForest;

        private readonly Random _rng = new Random();
        private ulong _lastClashMs;
        private ulong _lastSwingMs;
        private ulong _lastWetMs;
        private ulong _lastDeathMs;
        private ulong _lastShotMs;
        private ulong _lastLandingMs;
        private ulong _lastBuildingHitMs;
        private ulong _lastOrderMs;

        // Smoothed environmental & presence intensities (0..1).
        private float _combatIntensity;
        private float _forestDensity;
        private float _marchIntensity;
        private float _humanPresence;
        private float _orcPresence;
        private float _elfPresence;
        private double _sampleTimer;
        private double _birdTimer = 7.0;
        private double _gustTimer = 11.0;

        // Cached unit-type indices by faction name.
        private int _humanUnit = -1;
        private int _orcUnit = -1;
        private int _elfUnit = -1;

        // Per unit type: which people it is (0 human, 1 orc, 2 elf, -1 none of them),
        // whether it shoots, and whether what it shoots is a spear.
        private int[] _unitPeople = Array.Empty<int>();
        private bool[] _unitRanged = Array.Empty<bool>();
        private bool[] _unitSpear = Array.Empty<bool>();

        // What each building had left last tick, and whether it stood last frame.
        private int[] _buildingHp = Array.Empty<int>();
        private int _buildingsHeard;
        private bool[] _buildingStood = Array.Empty<bool>();
        private int _buildingsSeen;

        private int[] _mineOwners = Array.Empty<int>();
        private bool _matchEndPlayed;

        public override void _Ready()
        {
            for (int i = 0; i < PoolSize; i++)
            {
                AudioStreamPlayer p = new AudioStreamPlayer { Name = "SfxVoice" + i };
                AddChild(p);
                _pool[i] = p;
            }
            for (int i = 0; i < CueVoices; i++)
            {
                AudioStreamPlayer p = new AudioStreamPlayer { Name = "CueVoice" + i };
                AddChild(p);
                _cues[i] = p;
            }

            // Weapon pack. The number after each run is its play volume up close (see Bank).
            AddRun(_clashLight, "IMPACTS/Metal/Impact_Clash_Light", 10, -11f);
            AddRun(_clashStrong, "IMPACTS/Metal/Impact_Clash_Strong", 10, -14f);
            AddRun(_bodyBlow, "IMPACTS/Body/Impact_Body", 10, -11.5f);
            AddRun(_dullBlow, "IMPACTS/Dull/Impact_Dull", 10, -14f);
            AddRun(_swing[0], "Spear/Spear_Swing", 5, -21f);
            AddRun(_swing[1], "Axe/Axe_Swing", 5, -23f);
            AddRun(_swing[2], "Sword/Sword_Swing_Short", 5, -19f);
            AddRun(_swing[2], "Dagger/Dagger_Swing", 5, -15f);
            AddRun(_bowRelease, "Bow/Bow_Release", 10, -13.5f);
            AddRun(_spearThrow, "Lance/Lance_Swing", 5, -17f);
            AddRun(_arrowFlesh, "IMPACTS/Juicy/Arrow_Impact_Flesh", 10, -9.5f);
            AddRun(_arrowMetal, "IMPACTS/Metal/Arrow_Impact_Metal", 10, -12.5f);
            AddRun(_arrowWood, "IMPACTS/Wood/Arrow_Impact_Wood", 10, -13f);
            AddRun(_killWet, "IMPACTS/Juicy/Impact_Juicy", 10, -16f);
            AddRun(_collapse, "IMPACTS/Powerful/Impact_Powerful", 10, -10f);
            AddRun(_anvil, "Anvil/Anvil_Strike_Light", 5, -9f);
            // Set level with the generated order sounds they replace (those sat near -33 dB).
            AddRun(_orderMove, "Sheathes/Sheathe_Light", 5, -6f);
            AddRun(_orderAttack, "Sheathes/Unsheathe_Medium", 5, -4f);
            AddRun(_orderHold, "Sheathes/Sheathe_Heavy", 5, -8f);

            // Gore pack. Short and wet, nothing drawn out: "a spatter, not a fountain".
            AddGore(_blowWet, -18.5f, "Hits01/SFX_PunchBloodOnlyv1wav.wav", "Hits01/SFX_PunchBloodOnlyv2wav.wav",
                "Stabbed05/SFX_StabbedStabOnlyv1wav.wav");
            AddGore(_blowWet, -15f, "Stabbed02/SFX_StabbedNoKnifev1wav.wav", "Stabbed02/SFX_StabbedNoKnifev2wav.wav",
                "Stabbed03/SFX_StabbedGoreOnlyv1wav.wav", "Smashed06/SFX_SmashedBloodOnlyv1wav.wav",
                "Smashed06/SFX_SmashedBloodOnlyv2wav.wav", "Smashed02/SFX_SmashedBloodOnlyv3wav.wav");
            AddGore(_killWet, -16f, "Stabbed02/SFX_StabbedCompletev1wav.wav", "Stabbed04/SFX_StabbedCompletev2wav.wav",
                "Stabbed04/SFX_StabbedCompletev4wav.wav", "Stabbed05/SFX_StabbedCompletev1wav.wav");
            AddGore(_killSevered, -15f, "CutHead01/SFX_CutHeadNoTailv1wav.wav");
            AddGore(_killSevered, -13f, "CutHead01/SFX_CutHeadGoreOnlyv1wav.wav");
            AddGore(_arrowWet, -16f, "Hits01/SFX_ArrowCompletev1wav.wav", "Hits01/SFX_ArrowCompletev2wav.wav",
                "Hits01/SFX_ArrowCompletev3wav.wav", "Hits01/SFX_ArrowCompletev4wav.wav");
            AddGore(_bodyFall, -16f, "GroundImpact02/SFX_GroundImpactOnlyv1wav.wav");
            AddGore(_bodyFall, -18f, "GroundImpact02/SFX_GroundImpactOnlyv2wav.wav");
            AddGore(_bodyFall, -21f, "Bonus/SFX_LowImpactv1wav.wav");

            // Generated. Neither pack has a voice in it, so the death cry stays.
            _soldierDeath = Load("soldier_death_01.mp3");
            _barracksBuild = Load("barracks_build.mp3");
            _mineCaptured[0] = Load("mine_captured_01.mp3");
            _mineCaptured[1] = Load("mine_captured_02.mp3");
            _mineLost = Load("mine_lost.mp3");
            _victoryFanfare = Load("victory_fanfare.mp3");
            _defeatHorn = Load("defeat_horn.mp3");
            _windGustTrees = Load("wind_gust_trees.mp3");
            _birdsCrow = Load("battlefield_birds_01.mp3");
            _birdsForest = Load("battlefield_birds_02.mp3");

            _meleeLoop = CreateLoopPlayer("MeleeAmbience", "melee_crowd_loop.mp3");
            _windLoop = CreateLoopPlayer("WindAmbience", "wind_ambience_loop.mp3");
            _forestLoop = CreateLoopPlayer("ForestAmbience", "forest_trees_loop.mp3");
            _marchLoop = CreateLoopPlayer("MarchAmbience", "army_march_loop.mp3");
            _humanLoop = CreateLoopPlayer("HumanChatter", "human_chatter_loop.mp3");
            _orcLoop = CreateLoopPlayer("OrcGrunts", "orc_grunts_loop.mp3");
            _elfLoop = CreateLoopPlayer("ElfPresence", "elf_presence_loop.mp3");
        }

        private AudioStreamPlayer CreateLoopPlayer(string name, string file)
        {
            AudioStreamPlayer player = new AudioStreamPlayer
            {
                Name = name,
                VolumeDb = SilentDb,
            };
            AddChild(player);

            AudioStream? stream = Load(file);
            if (stream is AudioStreamMP3 mp3)
            {
                mp3.Loop = true;
            }
            if (stream != null)
            {
                player.Stream = stream;
                player.Play();
            }
            return player;
        }

        private static AudioStream? Load(string file)
        {
            string path = SfxRoot + file;
            if (ResourceLoader.Exists(path)) return GD.Load<AudioStream>(path);
            // Otherwise it would simply never be heard, and nobody would know why.
            GD.PushWarning("BattleAudio: no sound at " + path);
            return null;
        }

        /// <summary>A numbered run of takes from the weapon pack: stem_01.ogg up to stem_NN.ogg.</summary>
        private static void AddRun(Bank bank, string stem, int count, float volumeDb)
        {
            for (int n = 1; n <= count; n++)
            {
                bank.Add(Load(WeaponPack + stem + "_" + n.ToString("00") + ".ogg"), volumeDb);
            }
        }

        private static void AddGore(Bank bank, float volumeDb, params string[] files)
        {
            for (int i = 0; i < files.Length; i++) bank.Add(Load(GorePack + files[i]), volumeDb);
        }

        /// <summary>Snapshots scenario state so loading a map never fires stale capture or end cues.</summary>
        public void Reset(Simulation sim)
        {
            _combatIntensity = 0f;
            _forestDensity = 0f;
            _marchIntensity = 0f;
            _humanPresence = 0f;
            _orcPresence = 0f;
            _elfPresence = 0f;
            _sampleTimer = 0.25; // sample immediately on first frame
            _matchEndPlayed = false;

            _humanUnit = -1;
            _orcUnit = -1;
            _elfUnit = -1;
            var units = sim.Config.Units;
            _unitPeople = new int[units.Length];
            _unitRanged = new bool[units.Length];
            _unitSpear = new bool[units.Length];
            for (int i = 0; i < units.Length; i++)
            {
                string name = units[i].Name;
                if (name == "human") _humanUnit = i;
                else if (name == "orc") _orcUnit = i;
                else if (name == "elf") _elfUnit = i;

                // "human_archer" is a human too.
                _unitPeople[i] = name.StartsWith("human", StringComparison.Ordinal) ? 0
                    : name.StartsWith("orc", StringComparison.Ordinal) ? 1
                    : name.StartsWith("elf", StringComparison.Ordinal) ? 2 : -1;
                _unitRanged[i] = units[i].Range > 0;
                _unitSpear[i] = name == "orc_archer";       // as ArrowLayer decides it
            }

            // Nothing left over from the last battle is still to come.
            for (int i = 0; i < _waitingCount; i++) _waiting[i].Stream = null;
            _waitingCount = 0;

            var buildings = sim.Buildings;
            RoomForBuildings(buildings.Length);
            for (int i = 0; i < buildings.Length; i++)
            {
                _buildingHp[i] = buildings[i].Hp;
                _buildingStood[i] = buildings[i].Alive;
            }
            _buildingsHeard = buildings.Length;
            _buildingsSeen = buildings.Length;

            var points = sim.CapturePoints;
            _mineOwners = new int[points.Length];
            for (int i = 0; i < points.Length; i++)
            {
                _mineOwners[i] = points[i].Owner;
            }
        }

        /// <summary>
        /// Collects per-tick combat events from the sim before the next tick overwrites them.
        /// Scales clangs and ambient melee intensity by distance to camera focus and zoom level.
        /// </summary>
        public void CollectCombat(Simulation sim, Vector3 focus, float cameraDistance, bool backdrop)
        {
            int nearbyHits = 0;
            int nearbyMelee = 0;
            int nearbyDeaths = 0;
            int meleePeople = -1;        // whose weapon is heard: the attacker of one nearby blow, picked at random
            const float RadiusSq = 60f * 60f;

            var hx = sim.HitX;
            var hy = sim.HitY;
            var attackers = sim.HitAttacker;
            var unitType = sim.UnitType;
            for (int h = 0; h < sim.HitCount; h++)
            {
                float dx = FixView.ToFloat(hx[h]) - focus.X;
                float dz = FixView.ToFloat(hy[h]) - focus.Z;
                if (dx * dx + dz * dz >= RadiusSq) continue;
                nearbyHits++;

                // The sim counts an arrow as landed the moment it is loosed. Its sound comes
                // when the arrow in the picture arrives, so it is not a blow here.
                int a = attackers[h];
                int unit = a >= 0 && a < unitType.Length ? unitType[a] : -1;
                if (unit >= 0 && unit < _unitRanged.Length && _unitRanged[unit]) continue;
                nearbyMelee++;
                if (_rng.Next(nearbyMelee) == 0) meleePeople = PeopleOf(unit);
            }

            var dxSpan = sim.DeathX;
            var dySpan = sim.DeathY;
            for (int d = 0; d < sim.DeathCount; d++)
            {
                float dx = FixView.ToFloat(dxSpan[d]) - focus.X;
                float dz = FixView.ToFloat(dySpan[d]) - focus.Z;
                if (dx * dx + dz * dz < RadiusSq) nearbyDeaths++;
            }

            // Shots: how many were loosed near the camera, and up to two that will land near it.
            int bows = 0;
            int spears = 0;
            int landings = 0;
            int landA = -1, landB = -1;
            int shotsAtBuildings = 0;
            var sfx = sim.ShotFromX;
            var sfy = sim.ShotFromY;
            var stx = sim.ShotToX;
            var sty = sim.ShotToY;
            var shotUnit = sim.ShotUnit;
            var shotTarget = sim.ShotTarget;
            for (int s = 0; s < sim.ShotCount; s++)
            {
                if (shotTarget[s] < 0) shotsAtBuildings++;

                float dx = FixView.ToFloat(sfx[s]) - focus.X;
                float dz = FixView.ToFloat(sfy[s]) - focus.Z;
                if (dx * dx + dz * dz < RadiusSq)
                {
                    int unit = shotUnit[s];
                    if (unit < _unitSpear.Length && _unitSpear[unit]) spears++;
                    else bows++;
                }

                dx = FixView.ToFloat(stx[s]) - focus.X;
                dz = FixView.ToFloat(sty[s]) - focus.Z;
                if (dx * dx + dz * dz < RadiusSq)
                {
                    landings++;
                    if (_rng.Next(landings) == 0) landA = s;
                    if (_rng.Next(landings) == 0) landB = s;
                }
            }

            int buildingsStruck = BuildingsStruckNear(sim, focus, shotsAtBuildings);

            // Feed smoothed melee crowd intensity (0..1) for the looping battlefield roar.
            float tickSignal = Mathf.Clamp((nearbyHits + nearbyDeaths * 3f) / 18f, 0f, 1f);
            if (tickSignal > _combatIntensity)
            {
                _combatIntensity = Mathf.Lerp(_combatIntensity, tickSignal, 0.25f);
            }

            // Individual close-range melee hits and falls only play when camera is reasonably close.
            if (cameraDistance > 170f) return;

            float zoomAttenDb = ZoomAttenDb(cameraDistance);
            if (backdrop) zoomAttenDb -= 8f;
            bool closeUp = cameraDistance < 110f;       // the small sounds: a weapon through the air, a wet blow

            ulong now = Time.GetTicksMsec();

            if (nearbyMelee > 0 && now - _lastClashMs >= (ulong)(nearbyMelee > 4 ? 85 : 140))
            {
                _lastClashMs = now;
                PlayMeleeBlow(meleePeople, zoomAttenDb + Mathf.Min(nearbyMelee * 0.4f, 3f));
            }

            if (nearbyMelee > 0 && closeUp && meleePeople >= 0 && now - _lastSwingMs >= 170)
            {
                _lastSwingMs = now;
                PlayFrom(_swing[meleePeople], zoomAttenDb, Between(0.92f, 1.10f));
            }

            // A wet blow now and then, under the weapons. Three droplets a blow, not a fountain.
            if (Gore && nearbyMelee > 0 && closeUp && now - _lastWetMs >= 240)
            {
                _lastWetMs = now;
                if (_rng.Next(2) == 0) PlayFrom(_blowWet, zoomAttenDb, Between(0.90f, 1.15f));
            }

            if (nearbyDeaths > 0 && cameraDistance < 135f && now - _lastDeathMs >= 260)
            {
                _lastDeathMs = now;
                float pitch = 0.90f + (float)_rng.NextDouble() * 0.20f;
                Play(_soldierDeath, -12f + zoomAttenDb, pitch);

                // The blow that did it. GoreLayer takes something off about one kill in three;
                // one in four here sounds worse than the rest, which is near enough and wears
                // the two takes less. Then the body reaches the ground, about half a second
                // later: that is how long SoldierLayer's topple takes.
                Bank kill = !Gore ? _bodyBlow : _rng.Next(4) == 0 ? _killSevered : _killWet;
                PlayFrom(kill, zoomAttenDb, Between(0.90f, 1.10f));
                PlayFrom(_bodyFall, zoomAttenDb, Between(0.85f, 1.05f), Between(0.40f, 0.60f));
            }

            // A volley is many shots on one tick: up to three bows are heard, a moment apart, and louder for more.
            if ((bows > 0 || spears > 0) && now - _lastShotMs >= 90)
            {
                _lastShotMs = now;
                float volley = zoomAttenDb + Mathf.Min((bows + spears) * 0.25f, 3f);
                int bowVoices = bows == 0 ? 0 : bows < 4 ? 1 : bows < 12 ? 2 : 3;
                for (int k = 0; k < bowVoices; k++)
                {
                    PlayFrom(_bowRelease, volley - k * 1.5f, Between(0.92f, 1.10f), k * Between(0.03f, 0.07f));
                }
                int spearVoices = spears == 0 ? 0 : spears < 5 ? 1 : 2;
                for (int k = 0; k < spearVoices; k++)
                {
                    PlayFrom(_spearThrow, volley - k * 1.5f, Between(0.82f, 0.98f), k * Between(0.04f, 0.09f));
                }
            }

            // Arrows land when the ones in the picture do.
            if (landings > 0 && now - _lastLandingMs >= 80)
            {
                _lastLandingMs = now;
                ScheduleLanding(sim, landA, zoomAttenDb);
                if (landings >= 6 && landB != landA) ScheduleLanding(sim, landB, zoomAttenDb - 1.5f);
            }

            // Soldiers hacking at a wall: the dull knock, pitched down for something that size.
            if (buildingsStruck > 0 && now - _lastBuildingHitMs >= 200)
            {
                _lastBuildingHitMs = now;
                PlayFrom(_dullBlow, zoomAttenDb + 1f, Between(0.72f, 0.88f));
            }
        }

        private static float ZoomAttenDb(float cameraDistance)
        {
            return Mathf.Lerp(0f, -14f, Mathf.Clamp((cameraDistance - 35f) / 135f, 0f, 1f));
        }

        private int PeopleOf(int unit)
        {
            return unit >= 0 && unit < _unitPeople.Length ? _unitPeople[unit] : -1;
        }

        private float Between(float low, float high)
        {
            return low + (float)_rng.NextDouble() * (high - low);
        }

        /// <summary>
        /// One landed blow, by whose weapon it was. Humans thrust pitchforks: as often into
        /// a body as against metal. Orcs swing cleavers: heavy clashes and dull knocks,
        /// pitched down. Elves have two light blades: mostly ringing, pitched up.
        /// </summary>
        private void PlayMeleeBlow(int people, float offsetDb)
        {
            double roll = _rng.NextDouble();
            switch (people)
            {
                case 1:
                    PlayFrom(roll < 0.50 ? _clashStrong : roll < 0.80 ? _dullBlow : _bodyBlow, offsetDb, Between(0.84f, 1.02f));
                    break;
                case 2:
                    PlayFrom(roll < 0.65 ? _clashLight : _bodyBlow, offsetDb, Between(0.98f, 1.16f));
                    break;
                default:
                    PlayFrom(roll < 0.40 ? _clashLight : roll < 0.75 ? _bodyBlow : _dullBlow, offsetDb, Between(0.90f, 1.12f));
                    break;
            }
        }

        /// <summary>
        /// Queues the sound of one shot arriving, for when ArrowLayer's arrow does: the same
        /// speeds and limits as there. What it sounds like depends on what it hits.
        /// </summary>
        private void ScheduleLanding(Simulation sim, int shot, float offsetDb)
        {
            if (shot < 0 || shot >= sim.ShotCount) return;
            int unit = sim.ShotUnit[shot];
            bool spear = unit < _unitSpear.Length && _unitSpear[unit];
            float dx = FixView.ToFloat(sim.ShotToX[shot]) - FixView.ToFloat(sim.ShotFromX[shot]);
            float dz = FixView.ToFloat(sim.ShotToY[shot]) - FixView.ToFloat(sim.ShotFromY[shot]);
            float flight = Mathf.Clamp(Mathf.Sqrt(dx * dx + dz * dz) / (spear ? 27f : 38f), 0.14f, 1.45f);

            // A spear is the same sounds, lower and a little louder.
            float pitch = spear ? Between(0.74f, 0.88f) : Between(0.94f, 1.10f);
            if (spear) offsetDb += 2f;

            int target = sim.ShotTarget[shot];
            Bank bank;
            if (target < 0)
            {
                bank = _arrowWood;      // a building
            }
            else
            {
                // The peasants are the armoured ones: half of what hits them rings.
                var unitType = sim.UnitType;
                int victim = target < unitType.Length ? unitType[target] : -1;
                bool armoured = victim >= 0 && victim == _humanUnit;
                if (armoured && _rng.Next(2) == 0) bank = _arrowMetal;
                else if (!Gore) bank = armoured ? _arrowMetal : _bodyBlow;
                else bank = _rng.Next(3) == 0 ? _arrowWet : _arrowFlesh;
            }
            PlayFrom(bank, offsetDb, pitch, flight);
        }

        private void RoomForBuildings(int count)
        {
            if (_buildingHp.Length < count) Array.Resize(ref _buildingHp, count);
            if (_buildingStood.Length < count) Array.Resize(ref _buildingStood, count);
        }

        /// <summary>
        /// How many buildings near the camera were struck by hand this tick. The sim has no
        /// event for that, so it is read off what each building has left. Arrows and spears
        /// take theirs off on the tick they are loosed and make their own sound on landing,
        /// so what this tick's shots account for is taken out first.
        /// </summary>
        private int BuildingsStruckNear(Simulation sim, Vector3 focus, int shotsAtBuildings)
        {
            var buildings = sim.Buildings;
            RoomForBuildings(buildings.Length);
            if (_buildingsHeard > buildings.Length) _buildingsHeard = 0;      // another battle, and nobody said
            const float RadiusSq = 70f * 70f;
            float cell = sim.Map.CellSizeUnits;
            int struck = 0;

            for (int i = 0; i < buildings.Length; i++)
            {
                ref readonly Building b = ref buildings[i];
                int before = i < _buildingsHeard ? _buildingHp[i] : b.Hp;
                _buildingHp[i] = b.Hp;
                if (!b.Alive || b.Hp >= before) continue;       // untouched, or down: that is the collapse's sound

                float x = (b.CellX + b.CellW * 0.5f) * cell;
                float z = (b.CellY + b.CellH * 0.5f) * cell;
                float dx = x - focus.X, dz = z - focus.Z;
                if (dx * dx + dz * dz >= RadiusSq) continue;

                int byShots = 0;
                if (shotsAtBuildings > 0)
                {
                    var units = sim.Config.Units;
                    var tx = sim.ShotToX;
                    var ty = sim.ShotToY;
                    var target = sim.ShotTarget;
                    var shooter = sim.ShotUnit;
                    for (int s = 0; s < sim.ShotCount; s++)
                    {
                        // A shot at a building is aimed at its middle.
                        if (target[s] >= 0) continue;
                        if (Mathf.Abs(FixView.ToFloat(tx[s]) - x) > 0.75f || Mathf.Abs(FixView.ToFloat(ty[s]) - z) > 0.75f) continue;
                        int blow = shooter[s] < units.Length ? units[shooter[s]].Attack - sim.Config.BuildingDefense : 0;
                        byShots += blow < UnitStats.MinimumDamage ? UnitStats.MinimumDamage : blow;
                    }
                }
                if (before - b.Hp > byShots) struck++;
            }
            _buildingsHeard = buildings.Length;
            return struck;
        }

        /// <summary>Updates dynamic ambience layers, occasional wildlife/wind gusts, and match cues.</summary>
        public void UpdateFrame(Simulation sim, double delta, bool running, bool backdrop, Vector3 focus, float cameraDistance, int humanTeam)
        {
            float dt = (float)delta;

            // Sample nearby trees, marching soldiers, and close-up faction presence at ~4 Hz.
            _sampleTimer += delta;
            if (_sampleTimer >= 0.25)
            {
                _sampleTimer = 0.0;
                SampleEnvironmentAndPresence(sim, focus, cameraDistance);
            }

            // Decay combat intensity smoothly when fighting pauses or slows.
            float decayRate = running ? 1.4f : 5.0f;
            _combatIntensity = Mathf.Max(0f, _combatIntensity - decayRate * dt);

            float backdropDuck = backdrop ? 7f : 0f;
            float zoomNear = 1f - Mathf.Clamp((cameraDistance - 35f) / 200f, 0f, 0.88f);
            float closeUp = 1f - Mathf.Clamp((cameraDistance - 20f) / 100f, 0f, 1f);

            // 1. Open wind bed: always gently present, slightly stronger higher up / over open fields.
            float windTarget = -21f + (1f - zoomNear) * 4f - _forestDensity * 3f - backdropDuck;
            UpdateLoop(_windLoop, windTarget, dt * 2f);

            // 2. Forest foliage & creaking trees: swells when camera is over or beside woods.
            float forestTarget = _forestDensity > 0.05f
                ? Mathf.Lerp(-30f, -13f, _forestDensity) - (1f - zoomNear) * 6f - backdropDuck
                : SilentDb;
            UpdateLoop(_forestLoop, forestTarget, dt * 2.5f);

            // 3. Melee battle roar: swells with nearby hits and deaths.
            float meleeTarget = running && _combatIntensity > 0.02f
                ? Mathf.Lerp(-26f, -8f, _combatIntensity) - (1f - zoomNear) * 10f - backdropDuck
                : SilentDb;
            UpdateLoop(_meleeLoop, meleeTarget, dt * 4f);

            // 4. Marching boots & armor clatter: swells when regiments move near camera.
            float marchTarget = running && _marchIntensity > 0.05f && cameraDistance < 185f
                ? Mathf.Lerp(-28f, -12f, _marchIntensity) - (1f - zoomNear) * 9f - backdropDuck
                : SilentDb;
            UpdateLoop(_marchLoop, marchTarget, dt * 3f);

            // 5. Close-up faction voices / chatter / grunts: audible when zoomed in near soldiers,
            //    and ducked during heavy melee so combat clangs stay clear.
            float combatDuck = _combatIntensity * 10f;

            float humanTarget = running && closeUp > 0.05f && _humanPresence > 0.05f
                ? Mathf.Lerp(-28f, -12f, _humanPresence * closeUp) - combatDuck - backdropDuck
                : SilentDb;
            UpdateLoop(_humanLoop, humanTarget, dt * 3f);

            float orcTarget = running && closeUp > 0.05f && _orcPresence > 0.05f
                ? Mathf.Lerp(-27f, -11f, _orcPresence * closeUp) - combatDuck - backdropDuck
                : SilentDb;
            UpdateLoop(_orcLoop, orcTarget, dt * 3f);

            float elfTarget = running && closeUp > 0.05f && _elfPresence > 0.05f
                ? Mathf.Lerp(-29f, -13f, _elfPresence * closeUp) - combatDuck - backdropDuck
                : SilentDb;
            UpdateLoop(_elfLoop, elfTarget, dt * 3f);

            // 6. Occasional natural one-shots: sweeping wind gusts in trees & distant crows/songbirds.
            if (running)
            {
                _gustTimer -= delta;
                if (_gustTimer <= 0.0)
                {
                    _gustTimer = 14.0 + _rng.NextDouble() * 16.0;
                    if (_forestDensity > 0.15f && _combatIntensity < 0.45f)
                    {
                        float vol = Mathf.Lerp(-22f, -13f, _forestDensity) - backdropDuck;
                        Play(_windGustTrees, vol, 0.92f + (float)_rng.NextDouble() * 0.16f);
                    }
                }

                _birdTimer -= delta;
                if (_birdTimer <= 0.0)
                {
                    _birdTimer = 11.0 + _rng.NextDouble() * 15.0;
                    if (_combatIntensity < 0.35f)
                    {
                        // Woodland songbirds near forests; crows across open fields / battlegrounds.
                        bool useForestBirds = _forestDensity > 0.35f && _rng.NextDouble() < 0.65;
                        AudioStream? bird = useForestBirds ? _birdsForest : _birdsCrow;
                        float vol = -16f - backdropDuck - (float)_rng.NextDouble() * 4f;
                        Play(bird, vol, 0.90f + (float)_rng.NextDouble() * 0.20f);
                    }
                }
            }

            HearBuildingsFall(sim, backdrop, focus, cameraDistance, humanTeam);

            if (backdrop) return;

            // A mine changing hands: the player's side taking one, or losing one of its own.
            var points = sim.CapturePoints;
            if (_mineOwners.Length == points.Length)
            {
                for (int i = 0; i < points.Length; i++)
                {
                    int owner = points[i].Owner;
                    if (owner != _mineOwners[i])
                    {
                        bool wasOurs = _mineOwners[i] == humanTeam;
                        _mineOwners[i] = owner;
                        // Quieter than the capture: this take was recorded hotter, and the two should sit level.
                        if (wasOurs) PlayCue(_mineLost, -9f);
                        if (owner == humanTeam)
                        {
                            // The other take each time; if one file is missing, the one there is.
                            AudioStream? take = _mineCaptured[_nextMineCaptured] ?? _mineCaptured[1 - _nextMineCaptured];
                            _nextMineCaptured = 1 - _nextMineCaptured;
                            PlayCue(take, -5f);
                        }
                    }
                }
            }

            // Play victory or defeat cue once when the match concludes.
            if (!_matchEndPlayed && sim.TeamInfo(humanTeam).HasTown)
            {
                if (sim.Winner >= 0)
                {
                    _matchEndPlayed = true;
                    PlayCue(sim.Winner == humanTeam ? _victoryFanfare : _defeatHorn, -3f);
                }
                else if (sim.IsDefeated(humanTeam))
                {
                    _matchEndPlayed = true;
                    PlayCue(_defeatHorn, -3f);
                }
            }
        }

        /// <summary>
        /// A building coming down: the heaviest impact in the pack, pitched well down, and a
        /// second knock as it settles. Heard near the camera, and faintly from anywhere when
        /// the building was the player's own.
        /// </summary>
        private void HearBuildingsFall(Simulation sim, bool backdrop, Vector3 focus, float cameraDistance, int humanTeam)
        {
            var buildings = sim.Buildings;
            RoomForBuildings(buildings.Length);
            if (_buildingsSeen > buildings.Length) _buildingsSeen = 0;        // another battle, and nobody said
            const float RadiusSq = 90f * 90f;
            float cell = sim.Map.CellSizeUnits;

            for (int i = 0; i < buildings.Length; i++)
            {
                ref readonly Building b = ref buildings[i];
                bool stood = i < _buildingsSeen && _buildingStood[i];
                _buildingStood[i] = b.Alive;
                if (!stood || b.Alive) continue;

                float dx = (b.CellX + b.CellW * 0.5f) * cell - focus.X;
                float dz = (b.CellY + b.CellH * 0.5f) * cell - focus.Z;
                float offsetDb;
                if (dx * dx + dz * dz < RadiusSq && cameraDistance < 220f) offsetDb = ZoomAttenDb(cameraDistance) - (backdrop ? 8f : 0f);
                else if (b.Team == humanTeam && !backdrop) offsetDb = -12f;
                else continue;

                PlayFrom(_collapse, offsetDb, Between(0.55f, 0.66f));
                PlayFrom(_dullBlow, offsetDb, Between(0.60f, 0.75f), 0.18f);
            }
            _buildingsSeen = buildings.Length;
        }

        private void SampleEnvironmentAndPresence(Simulation sim, Vector3 focus, float cameraDistance)
        {
            // Sample a 9x9 patch of map cells (step 2) around camera focus for forest density.
            MapGrid map = sim.Map;
            int centerCx = (int)(focus.X / map.CellSizeUnits);
            int centerCy = (int)(focus.Z / map.CellSizeUnits);
            int forestCells = 0;
            int totalCells = 0;
            for (int dy = -8; dy <= 8; dy += 2)
            {
                for (int dx = -8; dx <= 8; dx += 2)
                {
                    totalCells++;
                    if (map.KindAt(centerCx + dx, centerCy + dy) == TerrainKind.Forest) forestCells++;
                }
            }
            _forestDensity = totalCells > 0 ? Mathf.Clamp((float)forestCells / (totalCells * 0.55f), 0f, 1f) : 0f;

            // Sample nearby soldiers for marching and close-up faction chatter/grunts.
            int highWater = sim.HighWater;
            if (highWater <= 0 || cameraDistance > 190f)
            {
                _marchIntensity = 0f;
                _humanPresence = 0f;
                _orcPresence = 0f;
                _elfPresence = 0f;
                return;
            }

            int stride = highWater > 2500 ? highWater / 1200 : 1;
            const float MarchRadiusSq = 65f * 65f;
            const float VoiceRadiusSq = 42f * 42f;
            const int MinMoveVel = 800; // ~0.012 units/tick in Q16.16 Fix

            var alive = sim.Alive;
            var posX = sim.PosX;
            var posY = sim.PosY;
            var velX = sim.VelX;
            var velY = sim.VelY;
            var unitType = sim.UnitType;

            int moving = 0;
            int humans = 0;
            int orcs = 0;
            int elves = 0;

            for (int i = 0; i < highWater; i += stride)
            {
                if (!alive[i]) continue;
                float dx = FixView.ToFloat(posX[i]) - focus.X;
                float dz = FixView.ToFloat(posY[i]) - focus.Z;
                float distSq = dx * dx + dz * dz;
                if (distSq > MarchRadiusSq) continue;

                int vx = velX[i];
                int vy = velY[i];
                if (vx > MinMoveVel || vx < -MinMoveVel || vy > MinMoveVel || vy < -MinMoveVel)
                {
                    moving += stride;
                }

                if (distSq <= VoiceRadiusSq)
                {
                    int ut = unitType[i];
                    if (ut == _humanUnit) humans += stride;
                    else if (ut == _orcUnit) orcs += stride;
                    else if (ut == _elfUnit) elves += stride;
                }
            }

            _marchIntensity = Mathf.Clamp(moving / 90f, 0f, 1f);
            _humanPresence = Mathf.Clamp(humans / 35f, 0f, 1f);
            _orcPresence = Mathf.Clamp(orcs / 30f, 0f, 1f);
            _elfPresence = Mathf.Clamp(elves / 35f, 0f, 1f);
        }

        private static void UpdateLoop(AudioStreamPlayer player, float targetDb, float weight)
        {
            if (player.Stream == null) return;
            if (!player.Playing) player.Play();
            player.VolumeDb = Mathf.Lerp(player.VolumeDb, targetDb, Mathf.Clamp(weight, 0f, 1f));
        }

        public void PlayOrderMove()
        {
            if (!TryOrderDebounce()) return;
            PlayFrom(_orderMove, 0f, Between(0.96f, 1.04f));
        }

        public void PlayOrderAttack()
        {
            if (!TryOrderDebounce()) return;
            PlayFrom(_orderAttack, 0f, Between(0.97f, 1.03f));
        }

        public void PlayOrderHold()
        {
            if (!TryOrderDebounce()) return;
            PlayFrom(_orderHold, 0f, Between(0.95f, 1.05f));
        }

        public void PlayBuildBarracks()
        {
            Play(_barracksBuild, -5f, 0.97f + (float)_rng.NextDouble() * 0.06f);
        }

        /// <summary>Soldiers ordered at a barracks or a range: the smith starts on their arms.</summary>
        public void PlayTrain()
        {
            if (!TryOrderDebounce()) return;
            PlayFrom(_anvil, 0f, Between(0.95f, 1.05f));
        }

        private bool TryOrderDebounce()
        {
            ulong now = Time.GetTicksMsec();
            if (now - _lastOrderMs < 110) return false;
            _lastOrderMs = now;
            return true;
        }

        /// <summary>
        /// Brings on the sounds that are waiting for something in the picture to happen. It
        /// is given the time the arrows fly by, so they keep step at any game speed and stop
        /// with the game.
        /// </summary>
        public void Advance(float seconds)
        {
            for (int i = _waitingCount - 1; i >= 0; i--)
            {
                _waiting[i].Delay -= seconds;
                if (_waiting[i].Delay > 0f) continue;
                Play(_waiting[i].Stream, _waiting[i].VolumeDb, _waiting[i].Pitch);
                _waitingCount--;
                _waiting[i] = _waiting[_waitingCount];
                _waiting[_waitingCount].Stream = null;
            }
        }

        /// <summary>
        /// One take from a bank, at the bank's own volume plus an offset (distance, how much
        /// is going on), now or after a delay. If too much is already waiting it goes unheard.
        /// </summary>
        private void PlayFrom(Bank bank, float offsetDb, float pitch, float delay = 0f)
        {
            AudioStream? take = bank.Pick(_rng, out float volumeDb);
            if (take == null) return;
            if (delay <= 0f)
            {
                Play(take, volumeDb + offsetDb, pitch);
                return;
            }
            if (_waitingCount >= MaxWaiting) return;
            _waiting[_waitingCount++] = new Waiting { Stream = take, VolumeDb = volumeDb + offsetDb, Pitch = pitch, Delay = delay };
        }

        private void PlayCue(AudioStream? stream, float volumeDb)
        {
            if (stream == null || _cues[0] == null) return;
            AudioStreamPlayer voice = _cues[_nextCue];
            _nextCue = (_nextCue + 1) % CueVoices;
            voice.Stream = stream;
            voice.VolumeDb = volumeDb;
            voice.PitchScale = 1f;
            voice.Play();
        }

        private void Play(AudioStream? stream, float volumeDb = -6f, float pitch = 1f)
        {
            if (stream == null || _pool[0] == null) return;
            // A voice that has finished, if there is one. If all are busy, the one that
            // started longest ago is cut short: by then there is only its tail left.
            int pick = -1, oldest = 0;
            for (int i = 0; i < PoolSize; i++)
            {
                if (!_pool[i].Playing) { pick = i; break; }
                if (_voiceStarted[i] < _voiceStarted[oldest]) oldest = i;
            }
            if (pick < 0) pick = oldest;
            _voiceStarted[pick] = Time.GetTicksMsec();
            AudioStreamPlayer voice = _pool[pick];
            voice.Stream = stream;
            voice.VolumeDb = volumeDb;
            voice.PitchScale = pitch;
            voice.Play();
        }
    }
}
