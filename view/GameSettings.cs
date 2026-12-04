using Godot;

namespace Warhost.View
{
    /// <summary>
    /// Player preferences. View-only: nothing here reaches the sim, so two players with
    /// different settings still run identical matches. Saved to user://settings.cfg.
    /// </summary>
    public sealed class GameSettings
    {
        private const string FilePath = "user://settings.cfg";

        public static readonly int[] FpsChoices = { 0, 30, 60, 120, 144, 240 };

        public bool Fullscreen;
        public bool VSync = true;
        /// <summary>0 means no limit.</summary>
        public int MaxFps;
        /// <summary>Multiplier on keyboard pan speed, 0.25 to 3.</summary>
        public float PanSpeed = 1f;
        /// <summary>Music volume, 0 (off) to 1.</summary>
        public float MusicVolume = 0.7f;
        public bool ShowKeyHelp = true;
        public bool ShowDeathMarks = true;
        public bool Blood = true;
        /// <summary>With blood on: heads and limbs come off, stumps bleed, and there is more blood all round.</summary>
        public bool HeavyGore = true;
        public bool Shadows = true;
        public bool AntiAliasing = true;
        /// <summary>Which look the game wears: a name from view/Looks.cs.</summary>
        public string Look = Looks.DefaultName;

        public static GameSettings Load()
        {
            GameSettings s = new GameSettings();
            ConfigFile file = new ConfigFile();
            if (file.Load(FilePath) != Error.Ok) return s;     // first run: defaults

            s.Fullscreen = (bool)file.GetValue("display", "fullscreen", s.Fullscreen);
            s.VSync = (bool)file.GetValue("display", "vsync", s.VSync);
            s.MaxFps = (int)file.GetValue("display", "max_fps", s.MaxFps);
            s.PanSpeed = Mathf.Clamp((float)file.GetValue("camera", "pan_speed", s.PanSpeed), 0.25f, 3f);
            s.MusicVolume = Mathf.Clamp((float)file.GetValue("audio", "music", s.MusicVolume), 0f, 1f);
            s.ShowKeyHelp = (bool)file.GetValue("hud", "key_help", s.ShowKeyHelp);
            s.ShowDeathMarks = (bool)file.GetValue("hud", "death_marks", s.ShowDeathMarks);
            s.Blood = (bool)file.GetValue("graphics", "blood", s.Blood);
            s.HeavyGore = (bool)file.GetValue("graphics", "heavy_gore", s.HeavyGore);
            s.Shadows = (bool)file.GetValue("graphics", "shadows", s.Shadows);
            s.AntiAliasing = (bool)file.GetValue("graphics", "anti_aliasing", s.AntiAliasing);
            s.Look = Looks.ByName((string)file.GetValue("graphics", "look", s.Look)).Name;
            if (System.Array.IndexOf(FpsChoices, s.MaxFps) < 0) s.MaxFps = 0;
            return s;
        }

        public void Save()
        {
            ConfigFile file = new ConfigFile();
            file.SetValue("display", "fullscreen", Fullscreen);
            file.SetValue("display", "vsync", VSync);
            file.SetValue("display", "max_fps", MaxFps);
            file.SetValue("camera", "pan_speed", PanSpeed);
            file.SetValue("audio", "music", MusicVolume);
            file.SetValue("hud", "key_help", ShowKeyHelp);
            file.SetValue("hud", "death_marks", ShowDeathMarks);
            file.SetValue("graphics", "blood", Blood);
            file.SetValue("graphics", "heavy_gore", HeavyGore);
            file.SetValue("graphics", "shadows", Shadows);
            file.SetValue("graphics", "anti_aliasing", AntiAliasing);
            file.SetValue("graphics", "look", Look);
            Error result = file.Save(FilePath);
            if (result != Error.Ok) GD.PushWarning("Could not save settings to " + FilePath + ": " + result);
        }

        /// <summary>
        /// True when the game is running inside the editor's Game tab, where the editor
        /// owns the window and fullscreen cannot be applied.
        /// </summary>
        public static bool WindowIsEmbedded
        {
            get { return Engine.IsEmbeddedInEditor(); }
        }

        /// <summary>Pushes the display settings to the window and the engine.</summary>
        public void ApplyDisplay()
        {
            if (!WindowIsEmbedded)
            {
                DisplayServer.WindowMode current = DisplayServer.WindowGetMode();
                bool isFullscreen = current == DisplayServer.WindowMode.Fullscreen
                    || current == DisplayServer.WindowMode.ExclusiveFullscreen;
                if (Fullscreen != isFullscreen)
                {
                    DisplayServer.WindowSetMode(Fullscreen ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed);
                }
            }

            DisplayServer.WindowSetVsyncMode(VSync ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled);
            Engine.MaxFps = MaxFps;
        }
    }
}
