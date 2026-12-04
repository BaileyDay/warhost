using Godot;

namespace Warhost.View
{
    /// <summary>
    /// The studio's card, shown before anything else: Regular Human Co.'s mark (the face on
    /// a white disc, the name in white beside it) on black, faded in and out. Any key or
    /// click skips it. The same card, with the same timings, as on the studio's other games.
    ///
    /// The game loads while the card is up, so there is no wait after it. The nature kit,
    /// which is most of the load, is read on the loader's own threads from the first
    /// frame. Once that is in and the logo is standing still, the game itself is built
    /// underneath the card (a pause of about half a second that nobody sees, because
    /// nothing on the card is moving much) and kept from running. When the card has faded
    /// to black it lets the game go and removes itself, and the main menu fades up out of
    /// the same black. If the load is not done in time, or the card is skipped, the rest
    /// of it happens under black instead.
    ///
    /// Runs with no window (`--headless`) and runs given `-- --no-splash` pass straight
    /// through. `-- --splash-shot=PATH` saves a screenshot once the logo is in, and quits.
    /// </summary>
    public partial class Splash : Control
    {
        private const string Next = "res://view/Main.tscn";
        private const string LogoPath = "res://assets/ui/rhc_logo.svg";

        private const float FadeIn = 0.6f, LogoIn = 1.1f, Hold = 1.8f, FadeOut = 0.7f, SkipFade = 0.25f;

        /// <summary>When the logo has finished arriving, and when the card starts to fade out, in seconds.</summary>
        private const float LogoStands = FadeIn * 0.5f + LogoIn * 0.7f, FadeOutStarts = FadeIn * 0.5f + LogoIn + Hold;
        /// <summary>Building the game stops the picture for a moment: not this close to the fade out.</summary>
        private const float BuildMargin = 0.9f;
        /// <summary>The card draws above everything in the game. The game's own black curtain is on layer 50.</summary>
        private const int CardLayer = 100;
        /// <summary>Frames the game runs under the card before it is stopped.</summary>
        private const int FramesBeforeHold = 3;

        private TextureRect _logo = null!;
        private ColorRect _fade = null!;
        private Tween? _tween;
        private bool _leaving;
        private bool _buildsGame;       // false when only passing through or taking the card's picture
        private double _shown;          // seconds the card has been up
        private Node? _game;            // Main, built under the card and held still until the card is done
        private int _gameFrames;        // frames the game has run since it was built
        private bool _handedOver;

        public override void _Ready()
        {
            // The window takes its saved shape (fullscreen or not) now, while the screen is
            // black and nothing is loading. Left to Main, the switch landed in the middle of
            // its long load, and the window sat resized but unpainted until that finished.
            GameSettings.Load().ApplyDisplay();

            // Changing scene leaves one frame with nothing in the tree, and that frame then
            // stays on screen for the seconds Main takes to load. An empty frame is painted
            // in the engine's clear colour, which is gray unless told otherwise.
            RenderingServer.SetDefaultClearColor(Colors.Black);

            SceneryLayer.Preload();

            string shot = "";
            bool skip = DisplayServer.GetName() == "headless";
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--splash-shot=")) shot = argument.Substring("--splash-shot=".Length);
                if (argument == "--no-splash" || argument.StartsWith("--world=") || argument.StartsWith("--connect=")) skip = true;
            }
            if (skip && shot.Length == 0)
            {
                Callable.From(Go).CallDeferred();
                return;
            }

            SetAnchorsPreset(LayoutPreset.FullRect);
            _buildsGame = shot.Length == 0;

            CanvasLayer layer = new CanvasLayer { Name = "CardLayer", Layer = CardLayer };
            AddChild(layer);
            Control frame = new Control { Name = "Frame", MouseFilter = MouseFilterEnum.Ignore };
            frame.SetAnchorsPreset(LayoutPreset.FullRect);
            layer.AddChild(frame);

            // The card takes the mouse: the main menu will be underneath it, and nothing
            // there should light up or be pressed through it.
            ColorRect card = new ColorRect { Name = "Card", Color = Colors.Black, MouseFilter = MouseFilterEnum.Stop };
            card.SetAnchorsPreset(LayoutPreset.FullRect);
            frame.AddChild(card);

            // The middle band of the screen, the logo kept in proportion inside it.
            _logo = new TextureRect
            {
                Name = "Logo",
                Texture = ResourceLoader.Exists(LogoPath) ? GD.Load<Texture2D>(LogoPath) : null,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TextureFilter = TextureFilterEnum.LinearWithMipmaps,
                MouseFilter = MouseFilterEnum.Ignore,
                AnchorLeft = 0f, AnchorRight = 1f, AnchorTop = 0.35f, AnchorBottom = 0.65f,
            };
            frame.AddChild(_logo);
            _logo.Resized += () => _logo.PivotOffset = _logo.Size * 0.5f;
            _logo.PivotOffset = _logo.Size * 0.5f;

            _fade = new ColorRect { Name = "Fade", Color = Colors.Black, MouseFilter = MouseFilterEnum.Ignore };
            _fade.SetAnchorsPreset(LayoutPreset.FullRect);
            frame.AddChild(_fade);

            Input.MouseMode = Input.MouseModeEnum.Visible;
            _logo.Modulate = new Color(1f, 1f, 1f, 0f);
            _logo.Scale = Vector2.One * 0.94f;

            _tween = CreateTween().SetParallel().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
            _tween.TweenProperty(_fade, "color:a", 0.0f, FadeIn).SetEase(Tween.EaseType.InOut);
            _tween.TweenProperty(_logo, "modulate:a", 1.0f, LogoIn * 0.7f).SetDelay(FadeIn * 0.5f);
            _tween.TweenProperty(_logo, "scale", Vector2.One, LogoIn + Hold).SetDelay(FadeIn * 0.5f);
            _tween.Chain().TweenProperty(_fade, "color:a", 1.0f, FadeOut).SetEase(Tween.EaseType.In);
            _tween.Finished += () =>
            {
                _leaving = true;
                HandOver();
            };

            if (shot.Length > 0) Shoot(shot);
        }

        public override void _Process(double delta)
        {
            if (_tween == null) return;     // passing straight through
            _shown += delta;
            // Build the game while the logo stands still, with time left before the fade out.
            if (_buildsGame && _game == null && !_leaving
                && _shown >= LogoStands && _shown <= FadeOutStarts - BuildMargin
                && SceneryLayer.PreloadFinished)
            {
                BuildGame();
            }
            else if (_game != null && !_handedOver && _game.ProcessMode != ProcessModeEnum.Disabled && ++_gameFrames > FramesBeforeHold)
            {
                // This is what tells the music and the battle it has started to wait.
                _game.ProcessMode = ProcessModeEnum.Disabled;
            }
        }

        public override void _Input(InputEvent @event)
        {
            // (No tween when the card is being passed straight through.)
            if (_tween == null) return;
            if (!(@event is InputEventKey || @event is InputEventMouseButton || @event is InputEventJoypadButton)) return;
            // Every key and button stops here while the card is up, or it would reach the
            // main menu underneath: Enter would press its "Begin".
            GetViewport().SetInputAsHandled();
            if (_leaving || !@event.IsPressed() || @event.IsEcho()) return;

            _tween.Kill();
            _leaving = true;
            Tween away = CreateTween();
            away.TweenProperty(_fade, "color:a", 1.0f, SkipFade * (1.0f - _fade.Color.A));
            away.Finished += HandOver;
        }

        /// <summary>
        /// Makes the game underneath the card. It is left to run for a few frames and then
        /// stopped (in _Process): no battle, no music, and its curtain stays down, until
        /// <see cref="HandOver"/> lets it go. It has to run those few frames first, because
        /// its camera is only put in place by running: stopped at once, it sat at the
        /// corner of the map looking at every tree there is, and each frame took a second.
        /// The first frames are also the slow ones, and this way they are spent here.
        /// </summary>
        private void BuildGame()
        {
            _game = GD.Load<PackedScene>(Next).Instantiate();
            GetTree().Root.AddChild(_game);
            // Ahead of the card in the tree, so that the card hears every key first.
            GetTree().Root.MoveChild(_game, 0);
        }

        /// <summary>The card is on black. The game takes over from here and the card goes.</summary>
        private async void HandOver()
        {
            if (!_buildsGame)
            {
                Go();
                return;
            }
            if (_game == null)
            {
                // Not built in time, or the card was skipped. Let the black frame reach the
                // screen first, because this is what will be looked at until it is done.
                await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
                BuildGame();
            }
            _handedOver = true;
            _game!.ProcessMode = ProcessModeEnum.Inherit;
            GetTree().CurrentScene = _game;
            QueueFree();
        }

        /// <summary>Straight to the game, with no card: for runs with no window and for `--no-splash`.</summary>
        private void Go()
        {
            GetTree().ChangeSceneToFile(Next);
        }

        private async void Shoot(string path)
        {
            await ToSignal(GetTree().CreateTimer(FadeIn + LogoIn), SceneTreeTimer.SignalName.Timeout);
            await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng(path);
            GD.Print("Saved screenshot to ", path);
            GetTree().Quit();
        }
    }
}
