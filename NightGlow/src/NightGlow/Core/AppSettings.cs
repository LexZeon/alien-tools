using System.Text.Json;

namespace NightGlow.Core;

/// <summary>User preferences, stored as JSON in %LOCALAPPDATA%\NightGlow\settings.json.</summary>
public sealed class AppSettings
{
    public string Theme { get; set; } = "Dark";          // Dark | Light | System
    public string EffectId { get; set; } = "rainbow-wave";
    public string Color1 { get; set; } = "#35D6E8";
    public string Color2 { get; set; } = "#8B5CF6";
    public int Speed { get; set; } = 5;
    public int Brightness { get; set; } = 255;
    public int Duration { get; set; } = 4;               // 1..10, chassis per-light action length
    public Dictionary<string, string> ZoneColors { get; set; } = new(); // "VID:PID/id" -> #RRGGBB

    // spatial effects
    public List<string> SelectedRegions { get; set; } = new() { "Keyboard", "Ring", "Logo", "Other" };
    public string Direction { get; set; } = "LeftToRight";
    public string Palette { get; set; } = "rainbow";
    public bool AutoRain { get; set; } = true;

    /// <summary>"VID:PID/id" -> region assignment ("ring:3", "logo", "other", "keyboard:1", "none").</summary>
    public Dictionary<string, string> LightRegions { get; set; } = new();

    /// <summary>
    /// "VID:PID" -> row boundaries of a per-key keyboard from row calibration: the first key id
    /// of every row, then (last key id + 1). Ids run left to right, top to bottom.
    /// </summary>
    public Dictionary<string, List<int>> KeyRows { get; set; } = new();

    /// <summary>"VID:PID/id" -> light name. The shared alien-tools store keeps only the ANSI code page.</summary>
    public Dictionary<string, string> ZoneNames { get; set; } = new();

    /// <summary>"VID:PID/id" -> key scan code (extended keys + 0xE000), from key calibration.</summary>
    public Dictionary<string, int> KeyMap { get; set; } = new();

    /// <summary>Zones the user made from any lights (box-selected on the effects page), each with its own color.</summary>
    public List<CustomZone> CustomZones { get; set; } = new();

    // background running
    /// <summary>Closing the window keeps NightGlow in the notification area, so software effects keep running.</summary>
    public bool CloseToTray { get; set; } = true;
    public bool TrayHintShown { get; set; }

    /// <summary>The effect of every region ("Keyboard") and user zone ("zone:id"); restored on launch.</summary>
    public Dictionary<string, SavedEffect> AreaEffects { get; set; } = new();

    /// <summary>0.1.2 and older: the one software effect (now <see cref="AreaEffects"/>).</summary>
    public SavedEffect? LastEffect { get; set; }

    /// <summary>Normal / Dim / Off on top of the effect, restored with it.</summary>
    public int LastMode { get; set; }

    /// <summary>"VID:PID" of every built-in light controller found on this computer -> its regions; to notice when one is gone.</summary>
    public Dictionary<string, List<string>> BuiltInDevices { get; set; } = new();

    private static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NightGlow");
    private static string FilePath => Path.Combine(Dir, "settings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch { /* corrupt file: start fresh */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch { /* settings are a convenience */ }
    }
}

/// <summary>A user zone: any set of lights, from any devices, with its own color.</summary>
public sealed class CustomZone
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#35D6E8";

    /// <summary>"VID:PID/id" of every light in the zone.</summary>
    public List<string> Lights { get; set; } = new();
}

/// <summary>An applied effect with its regions and parameters (stored in settings.json).</summary>
public sealed class SavedEffect
{
    public string EffectId { get; set; } = "";
    public List<string> Regions { get; set; } = new();
    public string Color1 { get; set; } = "#FFFFFF";
    public string Color2 { get; set; } = "#FFFFFF";
    public int Speed { get; set; } = 5;
    public int Brightness { get; set; } = 255;
    public string Direction { get; set; } = "LeftToRight";
    public string Palette { get; set; } = "rainbow";
    public bool AutoRain { get; set; }
    public int Duration { get; set; } = 4;
}
