using System;
using Godot;
using Warhost.Sim;

namespace Warhost.View
{
    /// <summary>
    /// Pooled, distance-aware battlefield sound effects and dynamic ambience player powered by
    /// ElevenLabs-generated audio assets in <c>res://assets/audio/sfx/</c>.
    /// View-only: reads sim state via ReadOnlySpan and never mutates the simulation.
    /// </summary>
    public partial class BattleAudio : Node
    {
        private const string SfxRoot = "res://assets/audio/sfx/";
        private const int PoolSize = 12;
        private const float SilentDb = -60f;

        private readonly AudioStreamPlayer[] _pool = new AudioStreamPlayer[PoolSize];
        private int _cursor;

        // Continuous seamless looping ambient beds.
        private AudioStreamPlayer _meleeLoop = null!;
        private AudioStreamPlayer _windLoop = null!;
        private AudioStreamPlayer _forestLoop = null!;
        private AudioStreamPlayer _marchLoop = null!;
        private AudioStreamPlayer _humanLoop = null!;
        private AudioStreamPlayer _orcLoop = null!;
        private AudioStreamPlayer _elfLoop = null!;

        // One-shot SFX.
        private AudioStream? _swordClash1;
        private AudioStream? _swordClash2;
        private AudioStream? _soldierDeath;
        private AudioStream? _orderMove;
        private AudioStream? _orderAttack;
        private AudioStream? _formationChange;
        private AudioStream? _barracksBuild;
        private AudioStream? _mineCaptured;
        private AudioStream? _victoryFanfare;
        private AudioStream? _defeatHorn;
        private AudioStream? _windGustTrees;
        private AudioStream? _birdsCrow;
        private AudioStream? _birdsForest;

        private readonly Random _rng = new Random();
        private ulong _lastClashMs;
        private ulong _lastDeathMs;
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

            _swordClash1 = Load("sword_clash_01.mp3");
            _swordClash2 = Load("sword_clash_02.mp3");
            _soldierDeath = Load("soldier_death_01.mp3");
            _orderMove = Load("order_move.mp3");
            _orderAttack = Load("order_attack.mp3");
            _formationChange = Load("formation_change.mp3");
            _barracksBuild = Load("barracks_build.mp3");
            _mineCaptured = Load("mine_captured.mp3");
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
            return ResourceLoader.Exists(path) ? GD.Load<AudioStream>(path) : null;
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
            for (int i = 0; i < units.Length; i++)
            {
                string name = units[i].Name;
                if (name == "human") _humanUnit = i;
                else if (name == "orc") _orcUnit = i;
                else if (name == "elf") _elfUnit = i;
            }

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
            int nearbyDeaths = 0;
            const float RadiusSq = 60f * 60f;

            var hx = sim.HitX;
            var hy = sim.HitY;
            for (int h = 0; h < sim.HitCount; h++)
            {
                float dx = FixView.ToFloat(hx[h]) - focus.X;
                float dz = FixView.ToFloat(hy[h]) - focus.Z;
                if (dx * dx + dz * dz < RadiusSq) nearbyHits++;
            }

            var dxSpan = sim.DeathX;
            var dySpan = sim.DeathY;
            for (int d = 0; d < sim.DeathCount; d++)
            {
                float dx = FixView.ToFloat(dxSpan[d]) - focus.X;
                float dz = FixView.ToFloat(dySpan[d]) - focus.Z;
                if (dx * dx + dz * dz < RadiusSq) nearbyDeaths++;
            }

            // Feed smoothed melee crowd intensity (0..1) for the looping battlefield roar.
            float tickSignal = Mathf.Clamp((nearbyHits + nearbyDeaths * 3f) / 18f, 0f, 1f);
            if (tickSignal > _combatIntensity)
            {
                _combatIntensity = Mathf.Lerp(_combatIntensity, tickSignal, 0.25f);
            }

            // Individual close-range melee hits and falls only play when camera is reasonably close.
            if (cameraDistance > 170f) return;

            float zoomAttenDb = Mathf.Lerp(0f, -14f, Mathf.Clamp((cameraDistance - 35f) / 135f, 0f, 1f));
            if (backdrop) zoomAttenDb -= 8f;

            ulong now = Time.GetTicksMsec();

            if (nearbyHits > 0 && now - _lastClashMs >= (ulong)(nearbyHits > 4 ? 85 : 140))
            {
                _lastClashMs = now;
                AudioStream? clash = _rng.Next(2) == 0 ? _swordClash1 : _swordClash2;
                float pitch = 0.88f + (float)_rng.NextDouble() * 0.26f;
                float vol = -11f + zoomAttenDb + Mathf.Min(nearbyHits * 0.4f, 3f);
                Play(clash, vol, pitch);
            }

            if (nearbyDeaths > 0 && cameraDistance < 135f && now - _lastDeathMs >= 260)
            {
                _lastDeathMs = now;
                float pitch = 0.90f + (float)_rng.NextDouble() * 0.20f;
                Play(_soldierDeath, -12f + zoomAttenDb, pitch);
            }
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

            if (backdrop) return;

            // Detect gold mine captures by the player's side.
            var points = sim.CapturePoints;
            if (_mineOwners.Length == points.Length)
            {
                for (int i = 0; i < points.Length; i++)
                {
                    int owner = points[i].Owner;
                    if (owner != _mineOwners[i])
                    {
                        _mineOwners[i] = owner;
                        if (owner == humanTeam) Play(_mineCaptured, -5f);
                    }
                }
            }

            // Play victory or defeat cue once when the match concludes.
            if (!_matchEndPlayed && sim.TeamInfo(humanTeam).HasTown)
            {
                if (sim.Winner >= 0)
                {
                    _matchEndPlayed = true;
                    Play(sim.Winner == humanTeam ? _victoryFanfare : _defeatHorn, -3f);
                }
                else if (sim.IsDefeated(humanTeam))
                {
                    _matchEndPlayed = true;
                    Play(_defeatHorn, -3f);
                }
            }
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
            Play(_orderMove, -7f, 0.96f + (float)_rng.NextDouble() * 0.08f);
        }

        public void PlayOrderAttack()
        {
            if (!TryOrderDebounce()) return;
            Play(_orderAttack, -6f, 0.97f + (float)_rng.NextDouble() * 0.06f);
        }

        public void PlayFormationChange()
        {
            if (!TryOrderDebounce()) return;
            Play(_formationChange, -7f, 0.95f + (float)_rng.NextDouble() * 0.10f);
        }

        public void PlayBuildBarracks()
        {
            Play(_barracksBuild, -5f, 0.97f + (float)_rng.NextDouble() * 0.06f);
        }

        private bool TryOrderDebounce()
        {
            ulong now = Time.GetTicksMsec();
            if (now - _lastOrderMs < 110) return false;
            _lastOrderMs = now;
            return true;
        }

        private void Play(AudioStream? stream, float volumeDb = -6f, float pitch = 1f)
        {
            if (stream == null || _pool[0] == null) return;
            AudioStreamPlayer voice = _pool[_cursor];
            _cursor = (_cursor + 1) % PoolSize;
            voice.Stream = stream;
            voice.VolumeDb = volumeDb;
            voice.PitchScale = pitch;
            voice.Play();
        }
    }
}
