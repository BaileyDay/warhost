using Godot;

namespace Warhost.View
{
    /// <summary>
    /// Lightweight polyphonic UI sound player powered by Cyberleaf Studio's Modern UI SFX (v2).
    /// Handles button clicks, subtle hovers, toggles, slider ticks, menu open/close, and
    /// confirmation/error cues without ever cutting off rapid clicks. View-only.
    /// </summary>
    public partial class UiAudio : Node
    {
        private const string AudioRoot = "res://assets/audio/ui/CyberleafStudio-ModernUISFX(v2)/";
        private const int PoolSize = 4;

        private readonly AudioStreamPlayer[] _pool = new AudioStreamPlayer[PoolSize];
        private int _cursor;
        private ulong _lastSliderMs;

        private AudioStream? _click;
        private AudioStream? _hover;
        private AudioStream? _toggleOn;
        private AudioStream? _toggleOff;
        private AudioStream? _sliderTick;
        private AudioStream? _menuOpen;
        private AudioStream? _menuClose;
        private AudioStream? _confirm;
        private AudioStream? _error;

        public override void _Ready()
        {
            for (int i = 0; i < PoolSize; i++)
            {
                AudioStreamPlayer p = new AudioStreamPlayer { Name = "UiVoice" + i };
                AddChild(p);
                _pool[i] = p;
            }

            _click = Load("01 Controls/Button Presses/button_press_snappy_01.wav");
            _hover = Load("01 Controls/Other Controls/tab_switch_01.wav");
            _toggleOn = Load("01 Controls/Other Controls/toggle_on_01.wav");
            _toggleOff = Load("01 Controls/Other Controls/toggle_off_01.wav");
            _sliderTick = Load("01 Controls/Scroll & Sliders/drag_handle_tick_01.wav");
            _menuOpen = Load("03 Navigation & Transitions/maximize_or_open_01.wav");
            _menuClose = Load("03 Navigation & Transitions/minimize_or_close_01.wav");
            _confirm = Load("02 Feeback & Communication/Errors & Success/success_generic_03.wav");
            _error = Load("02 Feeback & Communication/Errors & Success/error_generic_01.wav");
        }

        private static AudioStream? Load(string rel)
        {
            string path = AudioRoot + rel;
            return ResourceLoader.Exists(path) ? GD.Load<AudioStream>(path) : null;
        }

        private void Play(AudioStream? stream, float volumeDb = -4f, float pitch = 1f)
        {
            if (stream == null || _pool[0] == null) return;
            AudioStreamPlayer voice = _pool[_cursor];
            _cursor = (_cursor + 1) % PoolSize;
            voice.Stream = stream;
            voice.VolumeDb = volumeDb;
            voice.PitchScale = pitch;
            voice.Play();
        }

        public void PlayClick() { Play(_click, -4f); }
        public void PlayHover() { Play(_hover, -14f, 1.08f); }
        public void PlayToggle(bool on) { Play(on ? _toggleOn : _toggleOff, -5f); }
        public void PlayMenuOpen() { Play(_menuOpen, -5f); }
        public void PlayMenuClose() { Play(_menuClose, -5f); }
        public void PlayConfirm() { Play(_confirm, -4f); }
        public void PlayError() { Play(_error, -5f); }

        public void PlaySliderTick()
        {
            ulong now = Time.GetTicksMsec();
            if (now - _lastSliderMs < 45) return;
            _lastSliderMs = now;
            Play(_sliderTick, -10f);
        }

        // No sound on hover: with a panel of buttons under the cursor all match long, a
        // tick for every one the mouse crosses is noise. Sounds are for things you did.
        public void WireButton(BaseButton button, bool confirm = false)
        {
            button.Pressed += () => { if (confirm) PlayConfirm(); else PlayClick(); };
        }

        public void WireToggle(BaseButton toggle)
        {
            toggle.Toggled += on => PlayToggle(on);
        }

        public void WireSlider(Godot.Range slider)
        {
            slider.ValueChanged += _ => PlaySliderTick();
        }

        public void WireOption(OptionButton option)
        {
            option.Pressed += PlayClick;
            option.ItemSelected += _ => PlayClick();
        }
    }
}
