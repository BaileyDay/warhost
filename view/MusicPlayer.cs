using Godot;

namespace Warhost.View
{
    /// <summary>
    /// The game's music. View only.
    ///
    ///  - On the main menu: the menu theme ("The Gathering Feast"), looping.
    ///  - In a match: the calm pieces ("Camp at Dusk", two takes), one after another in
    ///    no fixed order with a short silence between, quieter than the menu so the
    ///    sounds of the fighting stay on top.
    ///
    ///  - In a fight: when the player's soldiers are properly in battle (not a skirmish
    ///    of a few), the calm piece gives way to a battle piece ("Iron March", "The
    ///    Unbroken March"), and comes back a while after the fighting stops.
    ///
    /// All of it was made with Suno to the owner's briefs.
    /// </summary>
    public partial class MusicPlayer : Node
    {
        private const string Folder = "res://assets/audio/music/";
        private const string MenuTheme = "main_menu.mp3";
        private static readonly string[] MatchPieces = { "match_calm_1.mp3", "match_calm_2.mp3" };
        private static readonly string[] BattlePieces = { "battle_1.mp3", "battle_2.mp3" };

        // When is it a battle? Blows a second landed by or on the player's soldiers.
        // Thirty men fighting land about sixty. It must stay above the first figure for
        // a moment to start the battle music, and below the second for a good while to
        // end it, so the music does not flap in and out with every lull.
        private const float BattleStartsAt = 14f, BattleEndsBelow = 3f;
        private const float BattleStartsAfter = 1.5f, BattleEndsAfter = 9f;
        private const float BattleDb = -10f, BattleFadeIn = 1.8f, BattleFadeOut = 4.5f;

        private const float SilentDb = -60f;
        /// <summary>Levels with the volume setting at full. The menu theme sits just under the GUI's clicks; match music well under the battle.</summary>
        private const float MenuDb = -7f, MatchDb = -13f;
        private const float MenuFadeIn = 1.6f, MatchFadeIn = 3.0f, FadeOutSeconds = 1.2f;
        /// <summary>Silence between one match piece and the next, in seconds.</summary>
        private const float GapMin = 5f, GapMax = 11f;

        private enum Mode { Silent, Menu, Match }

        private AudioStreamPlayer _menu = null!, _match = null!, _battle = null!;
        private AudioStream?[] _pieces = System.Array.Empty<AudioStream?>();
        private AudioStream?[] _battlePieces = System.Array.Empty<AudioStream?>();
        private Tween? _menuFade, _matchFade, _battleFade;
        private bool _inBattle;
        private int _hits, _lastBattlePiece = -1;
        private double _window, _hotFor, _quietFor;
        private readonly System.Random _random = new System.Random();
        private Mode _mode = Mode.Silent;
        private float _volume = 0.7f;       // the player's setting, 0 to 1
        private int _lastPiece = -1;
        private double _gapLeft = -1;       // counting down to the next match piece, or -1

        public override void _Ready()
        {
            _menu = new AudioStreamPlayer { Name = "MenuTheme", VolumeDb = SilentDb };
            _match = new AudioStreamPlayer { Name = "MatchMusic", VolumeDb = SilentDb };
            _battle = new AudioStreamPlayer { Name = "BattleMusic", VolumeDb = SilentDb };
            AddChild(_menu);
            AddChild(_match);
            AddChild(_battle);

            AudioStream? theme = Load(MenuTheme);
            if (theme is AudioStreamMP3 mp3) mp3.Loop = true;
            _menu.Stream = theme;

            _pieces = new AudioStream?[MatchPieces.Length];
            for (int i = 0; i < MatchPieces.Length; i++) _pieces[i] = Load(MatchPieces[i]);
            // A piece ends: leave a silence, then play another.
            _match.Finished += () =>
            {
                if (_mode == Mode.Match && !_inBattle) _gapLeft = GapMin + _random.NextDouble() * (GapMax - GapMin);
            };

            _battlePieces = new AudioStream?[BattlePieces.Length];
            for (int i = 0; i < BattlePieces.Length; i++) _battlePieces[i] = Load(BattlePieces[i]);
            // A battle piece ends with the fight still on: straight into the other one.
            _battle.Finished += () =>
            {
                if (_mode == Mode.Match && _inBattle) StartBattlePiece(fadeIn: 0.3f);
            };
        }

        private static AudioStream? Load(string file)
        {
            string path = Folder + file;
            return ResourceLoader.Exists(path) ? GD.Load<AudioStream>(path) : null;
        }

        /// <summary>
        /// Called once a tick during a match with the number of blows the player's
        /// soldiers landed or took. This is all the music knows about the fighting.
        /// </summary>
        public void ReportBlows(int blows)
        {
            _hits += blows;
        }

        /// <summary>Twice a second: is this a battle, and has that been so (or not so) for long enough?</summary>
        private void JudgeTheFighting(double delta)
        {
            _window += delta;
            if (_window < 0.5) return;
            float rate = (float)(_hits / _window);
            double span = _window;
            _hits = 0;
            _window = 0;

            if (!_inBattle)
            {
                _hotFor = rate >= BattleStartsAt ? _hotFor + span : 0;
                if (_hotFor >= BattleStartsAfter) EnterBattle();
            }
            else
            {
                _quietFor = rate < BattleEndsBelow ? _quietFor + span : 0;
                if (_quietFor >= BattleEndsAfter) LeaveBattle();
            }
        }

        private void EnterBattle()
        {
            _inBattle = true;
            _quietFor = 0;
            _gapLeft = -1;
            if (_match.Playing) Fade(ref _matchFade, _match, SilentDb, BattleFadeIn, stopAfter: true);
            StartBattlePiece(BattleFadeIn);
        }

        private void LeaveBattle()
        {
            _inBattle = false;
            _hotFor = 0;
            if (_battle.Playing) Fade(ref _battleFade, _battle, SilentDb, BattleFadeOut, stopAfter: true);
            // The calm music returns once the battle piece has gone, with a breath of quiet first.
            if (_mode == Mode.Match) _gapLeft = BattleFadeOut + 2.0;
        }

        private void StartBattlePiece(float fadeIn)
        {
            int count = 0;
            for (int i = 0; i < _battlePieces.Length; i++) if (_battlePieces[i] != null) count++;
            if (count == 0) return;
            int pick;
            do pick = _random.Next(_battlePieces.Length);
            while (_battlePieces[pick] == null || (count > 1 && pick == _lastBattlePiece));
            _lastBattlePiece = pick;

            _battleFade?.Kill();
            _battle.Stream = _battlePieces[pick];
            _battle.VolumeDb = SilentDb;
            _battle.Play();
            Fade(ref _battleFade, _battle, Level(BattleDb), fadeIn, stopAfter: false);
        }

        public override void _Process(double delta)
        {
            if (_mode == Mode.Match) JudgeTheFighting(delta);
            if (_mode != Mode.Match || _gapLeft < 0 || _inBattle) return;
            _gapLeft -= delta;
            if (_gapLeft <= 0)
            {
                _gapLeft = -1;
                StartNextPiece(fadeIn: 0.4f);
            }
        }

        private float Level(float fullDb)
        {
            return _volume <= 0.001f ? SilentDb : fullDb + Mathf.LinearToDb(_volume);
        }

        /// <summary>The player's music volume, 0 (off) to 1.</summary>
        public void SetVolume(float volume)
        {
            _volume = Mathf.Clamp(volume, 0f, 1f);
            // Follow the slider at once for whatever is meant to be heard.
            if (_mode == Mode.Menu && _menu.Playing) Fade(ref _menuFade, _menu, Level(MenuDb), 0.15f, stopAfter: false);
            if (_mode == Mode.Match && _match.Playing && !_inBattle) Fade(ref _matchFade, _match, Level(MatchDb), 0.15f, stopAfter: false);
            if (_mode == Mode.Match && _battle.Playing && _inBattle) Fade(ref _battleFade, _battle, Level(BattleDb), 0.15f, stopAfter: false);
        }

        /// <summary>The main menu is up: bring in its theme, and let any match music go.</summary>
        public void PlayMenuTheme()
        {
            _mode = Mode.Menu;
            _gapLeft = -1;
            EndBattleQuietly();
            if (_match.Playing) Fade(ref _matchFade, _match, SilentDb, FadeOutSeconds, stopAfter: true);
            if (_menu.Stream == null) return;
            if (!_menu.Playing)
            {
                _menu.VolumeDb = SilentDb;
                _menu.Play();
            }
            Fade(ref _menuFade, _menu, Level(MenuDb), MenuFadeIn, stopAfter: false);
        }

        /// <summary>A match has begun: the menu theme dies away and, after a breath, the calm pieces start.</summary>
        public void PlayMatchMusic()
        {
            if (_mode == Mode.Match) return;
            _mode = Mode.Match;
            if (_menu.Playing) Fade(ref _menuFade, _menu, SilentDb, FadeOutSeconds, stopAfter: true);
            _gapLeft = FadeOutSeconds + 1.0;        // the first piece comes in once the menu theme has gone
        }

        /// <summary>Everything dies away.</summary>
        public void FadeOut()
        {
            _mode = Mode.Silent;
            _gapLeft = -1;
            EndBattleQuietly();
            if (_menu.Playing) Fade(ref _menuFade, _menu, SilentDb, FadeOutSeconds, stopAfter: true);
            if (_match.Playing) Fade(ref _matchFade, _match, SilentDb, FadeOutSeconds, stopAfter: true);
        }

        /// <summary>Leaving the match altogether: no battle is on any more, whatever was happening.</summary>
        private void EndBattleQuietly()
        {
            _inBattle = false;
            _hits = 0;
            _hotFor = 0;
            _quietFor = 0;
            if (_battle.Playing) Fade(ref _battleFade, _battle, SilentDb, FadeOutSeconds, stopAfter: true);
        }

        private void StartNextPiece(float fadeIn)
        {
            int count = 0;
            for (int i = 0; i < _pieces.Length; i++) if (_pieces[i] != null) count++;
            if (count == 0) return;

            // Any piece but the one just heard, if there is another.
            int pick;
            do pick = _random.Next(_pieces.Length);
            while (_pieces[pick] == null || (count > 1 && pick == _lastPiece));
            _lastPiece = pick;

            _matchFade?.Kill();
            _match.Stream = _pieces[pick];
            _match.VolumeDb = SilentDb;
            _match.Play();
            Fade(ref _matchFade, _match, Level(MatchDb), Mathf.Max(fadeIn, MatchFadeIn), stopAfter: false);
        }

        private void Fade(ref Tween? fade, AudioStreamPlayer player, float db, float seconds, bool stopAfter)
        {
            fade?.Kill();
            fade = CreateTween();
            fade.TweenProperty(player, "volume_db", db, seconds).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
            if (stopAfter) fade.Finished += player.Stop;
        }
    }
}
