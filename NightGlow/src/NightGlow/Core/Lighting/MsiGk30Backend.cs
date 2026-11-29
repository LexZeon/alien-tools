using Microsoft.Win32.SafeHandles;

namespace NightGlow.Core.Lighting;

/// <summary>
/// Packets of the MSI Vigor GK30 keyboard (0DB0:0B30): one 8-byte feature report, id 7, on the
/// vendor collection (usage page FF01, usage 01) of interface 1. Format from the public OpenRGB
/// device captures (issue #2490); facts only, no OpenRGB code is used.
/// Bytes: [0] 07, [1] FF, [2] mode, [3] color, [4] direction, [5] speed 1..3, [6] brightness 1..3.
/// The keyboard has 6 zones and only 7 colors, and keeps every setting it receives.
/// </summary>
internal static class VigorGk30
{
    public const int Length = 8;
    public const int Zones = 6;
    public const byte ReportId = 0x07;

    public const byte Off = 0x00, Static = 0x10, Breathing = 0x20, Rainbow = 0x30,
        Meteor = 0x40, Ripple = 0x50, Dimming = 0x60, Custom = 0x70;

    /// <summary>The keyboard's color palette, by index.</summary>
    public static readonly Rgb[] Palette =
    {
        new(0xFF, 0x00, 0x00), new(0xFF, 0xFF, 0x00), new(0x00, 0xFF, 0x00), new(0x00, 0xFF, 0xFF),
        new(0x00, 0x00, 0xFF), new(0xFF, 0x00, 0xFF), new(0xFF, 0xFF, 0xFF),
    };

    /// <summary>Darker than this (largest channel) counts as black.</summary>
    public const int DarkLimit = 16;

    /// <summary>
    /// Palette index of the closest color: channels at least half as bright as the brightest one
    /// count as lit (red + green = yellow, all three = white). Null for black.
    /// </summary>
    public static byte? ColorIndex(Rgb c)
    {
        int max = Math.Max(c.R, Math.Max(c.G, c.B));
        if (max < DarkLimit) return null;
        bool r = c.R * 2 >= max, g = c.G * 2 >= max, b = c.B * 2 >= max;
        return (r, g, b) switch
        {
            (true, false, false) => 0,
            (true, true, false) => 1,
            (false, true, false) => 2,
            (false, true, true) => 3,
            (false, false, true) => 4,
            (true, false, true) => 5,
            _ => 6,
        };
    }

    /// <summary>Brightness 1..3 for a color shown at a device brightness (0 = dark).</summary>
    public static byte Level(Rgb c, byte deviceBrightness)
    {
        int v = Math.Max(c.R, Math.Max(c.G, c.B)) * deviceBrightness / 255;
        return v < DarkLimit ? (byte)0 : v < 96 ? (byte)1 : v < 176 ? (byte)2 : (byte)3;
    }

    public static byte[] Report(byte mode, byte color = 0, byte direction = 0, byte speed = 0, byte brightness = 0) =>
        new byte[] { ReportId, 0xFF, mode, color, direction, speed, brightness, 0 };

    /// <summary>Custom mode: one palette index per zone, two zones per byte (first zone in the high half).</summary>
    public static byte[] CustomReport(IReadOnlyList<byte> zones, byte brightness)
    {
        var r = Report(Custom, brightness: brightness);
        for (int z = 0; z < Zones; z++)
            r[3 + z / 2] |= (byte)((zones[z] & 0x0F) << (z % 2 == 0 ? 4 : 0));
        return r;
    }
}

/// <summary>
/// MSI Vigor GK30 external keyboard, driven with plain HID feature reports from managed code
/// (x64 and ARM64). It runs next to the main backend (see <see cref="CompositeLightingBackend"/>).
/// The keyboard stores every setting it receives, so by default it gets no software-effect
/// frames (<see cref="LightDevice.AcceptsFrames"/> is false) unless the user opts in with
/// <see cref="LiveFrames"/>: NightGlow writes when the user changes something, never the same
/// report twice, and at most every <see cref="MinGapMs"/>.
/// What its modes look like (checked on the keyboard): rainbow and meteor move in rainbow
/// colors by themselves; breathing uses one color, or changes color each breath ("random");
/// ripple (rainbow) and dimming (one color) light only the keys being pressed.
/// </summary>
public sealed class MsiGk30Backend : ILightingBackend, ISoftwareStandIn
{
    public const ushort Vid = 0x0DB0, Pid = 0x0B30;

    /// <summary>Device numbers of this backend start here, so they never collide with the main backend's.</summary>
    public const int IndexBase = 1000;

    /// <summary>Shortest time between two writes.</summary>
    private const int MinGapMs = 250;

    private enum Program { None, Off, Effect, Zones }

    private sealed class Dev
    {
        public required string Path;
        public SafeFileHandle? Handle;
        public Program Program = Program.None;
        public byte Mode = VigorGk30.Static;
        public Rgb Color = Rgb.White;
        public bool RandomColors;      // breathing: a new color each breath
        public byte Direction = 1;     // rainbow, meteor: 1 = left to right
        public byte Speed = 2;
        public readonly Rgb[] Zone = Enumerable.Repeat(Rgb.White, VigorGk30.Zones).ToArray();
        public byte Brightness = 255;
        public byte[]? Sent;
        public long LastWrite;
    }

    private readonly object _gate = new();
    private readonly List<Dev> _devs = new();

    public bool IsSimulated => false;

    /// <summary>
    /// The user's opt-in: take software-effect frames (at most one write per <see cref="MinGapMs"/>,
    /// unchanged frames skipped). Off: software effects run a firmware stand-in instead.
    /// </summary>
    public bool LiveFrames { get; set; }

    private static IEnumerable<Hid.Info> FindKnown() =>
        Hid.Find(Vid).Where(i => i.Pid == Pid && i.UsagePage == 0xFF01 && i.Usage == 0x01 && i.FeatureLength >= VigorGk30.Length);

    /// <summary>True when a GK30 is plugged in.</summary>
    public static bool IsPresent
    {
        get
        {
            try { return FindKnown().Any(); }
            catch { return false; }
        }
    }

    public IReadOnlyList<LightDevice> Open()
    {
        lock (_gate)
        {
            CloseHandles();
            _devs.Clear();
            var result = new List<LightDevice>();
            foreach (var info in FindKnown())
            {
                _devs.Add(new Dev { Path = info.Path });
                var ld = new LightDevice
                {
                    Index = IndexBase + _devs.Count - 1, Vid = info.Vid, Pid = info.Pid, Api = LightApi.MsiGk30,
                    Name = string.IsNullOrWhiteSpace(info.Product) ? "MSI GK30" : info.Product.Trim(),
                    HasHardwareEffects = true, AcceptsFrames = LiveFrames,
                };
                for (ushort z = 0; z < VigorGk30.Zones; z++)
                    ld.Zones.Add(new LightZone { Id = z, Name = $"GK30 {z + 1}区" });
                result.Add(ld);
            }
            return result;
        }
    }

    public void Close()
    {
        lock (_gate) CloseHandles();
    }

    private void CloseHandles()
    {
        foreach (var d in _devs) { d.Handle?.Dispose(); d.Handle = null; }
    }

    private Dev? Get(int device)
    {
        int i = device - IndexBase;
        return i >= 0 && i < _devs.Count ? _devs[i] : null;
    }

    /// <summary>Stages one zone (all zones for an id past the last zone); sent by <see cref="Update"/>.</summary>
    public bool SetColor(int device, ushort lightId, Rgb color)
    {
        lock (_gate)
        {
            if (Get(device) is not { } d) return false;
            Stage(d, lightId, color);
            return true;
        }
    }

    public bool SetColors(int device, IReadOnlyList<(ushort Id, Rgb Color)> items)
    {
        lock (_gate)
        {
            if (Get(device) is not { } d) return false;
            foreach (var (id, c) in items) Stage(d, id, c);
            return Send(d);
        }
    }

    /// <summary>A live software-effect frame: dropped (zones staged) while the last write is too recent.</summary>
    public bool SetFrame(int device, IReadOnlyList<(ushort Id, Rgb Color)> items)
    {
        lock (_gate)
        {
            if (Get(device) is not { } d) return false;
            foreach (var (id, c) in items) Stage(d, id, c);
            if (Environment.TickCount64 - d.LastWrite < MinGapMs) return true; // the next frame carries newer colors
            return Send(d);
        }
    }

    private static void Stage(Dev d, ushort lightId, Rgb color)
    {
        if (d.Program != Program.Zones)
        {
            // zones nobody set yet start from what the keyboard shows now (one color, or white)
            Array.Fill(d.Zone, d.Program == Program.Effect && d.Mode == VigorGk30.Static ? d.Color : Rgb.White);
            d.Program = Program.Zones;
        }
        if (lightId < VigorGk30.Zones) d.Zone[lightId] = color;
        else Array.Fill(d.Zone, color);
    }

    public bool SetAction(int device, ushort lightId, IReadOnlyList<LightAction> actions) =>
        actions.Count > 0 && SetColors(device, new[] { (lightId, actions[0].Color) });

    /// <summary>NightGlow tempo 1 (fast) .. 10 (slow) -> keyboard speed 3 .. 1 (3 assumed fastest).</summary>
    private static byte SpeedOf(byte tempo) => tempo <= 3 ? (byte)3 : tempo <= 7 ? (byte)2 : (byte)1;

    private static int Value(Rgb c) => Math.Max(c.R, Math.Max(c.G, c.B));

    /// <summary>NightGlow's firmware effects, mapped onto the keyboard's own.</summary>
    public bool SetHardwareEffect(int device, HardwareEffect effect, byte tempo, ColorMode mode, Rgb c1, Rgb c2)
    {
        lock (_gate)
        {
            if (Get(device) is not { } d) return false;
            d.Speed = SpeedOf(tempo);
            d.RandomColors = false;
            d.Direction = 1;
            if (effect == HardwareEffect.DualWave)
            {
                // two colors side by side (the keyboard has no two-color animation)
                for (int z = 0; z < VigorGk30.Zones; z++) d.Zone[z] = z % 2 == 0 ? c1 : c2;
                d.Program = Program.Zones;
                return Send(d);
            }
            // two-color effects: the keyboard shows one color, take the brighter one
            var bright = Value(c2) > Value(c1) ? c2 : c1;
            (d.Program, d.Mode, d.Color) = effect switch
            {
                HardwareEffect.Off => (Program.Off, VigorGk30.Off, d.Color),
                HardwareEffect.Breathing or HardwareEffect.Pulse => (Program.Effect, VigorGk30.Breathing, c1),
                HardwareEffect.SideWave when mode == ColorMode.Spectrum => (Program.Effect, VigorGk30.Rainbow, d.Color),
                // single-color moving effects: no such mode, so breathe in that color
                HardwareEffect.SideWave or HardwareEffect.Bounce => (Program.Effect, VigorGk30.Breathing, c1),
                HardwareEffect.Morph => (Program.Effect, VigorGk30.Breathing, bright),
                HardwareEffect.Laser => (Program.Effect, VigorGk30.Meteor, d.Color),
                _ => (Program.Effect, VigorGk30.Static, c1),
            };
            // spectrum cycle: every key changes color together, like breathing in a new color each time
            if (effect == HardwareEffect.Rainbow) (d.Program, d.Mode, d.RandomColors) = (Program.Effect, VigorGk30.Breathing, true);
            return Send(d);
        }
    }

    /// <summary>
    /// Closest moving firmware effect for a software effect. Rainbow palettes (four or more hue
    /// families) run the keyboard's rainbow or meteor; color cycle and effects with three or more
    /// hue families (nebula) breathe in a new color each time; the rest (aurora, fire, stars,
    /// two-color palettes) breathe in their main color. The keyboard has no moving effect in
    /// chosen colors other than breathing.
    /// </summary>
    public bool RunStandIn(int device, EffectDefinition fx, EffectParameters p)
    {
        lock (_gate)
        {
            if (Get(device) is not { } d) return false;
            d.Speed = SpeedOf(p.KeyboardTempo);
            d.RandomColors = false;
            d.Direction = p.Direction == WaveDirection.RightToLeft ? (byte)0 : (byte)1;

            var samples = Enumerable.Range(0, 12).Select(i => ColorAt(fx, p, i / 12.0)).ToArray();
            var families = samples.Where(c => Value(c) >= 48)
                .GroupBy(c => VigorGk30.ColorIndex(c)!.Value)
                .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max(Value))
                .ToList();
            bool rainbow = families.Count >= 4;
            var main = families.Count > 0 ? families[0].MaxBy(Value) : p.Color1;

            void Effect(byte mode, Rgb color, bool random = false) =>
                (d.Program, d.Mode, d.Color, d.RandomColors) = (Program.Effect, mode, color, random);

            // three or more hue families (nebula, sunset, ...): a new color each breath; fewer: the main color
            bool multi = families.Count >= 3;
            switch (fx.Id)
            {
                case "sw-breath":
                    Effect(VigorGk30.Breathing, Value(p.Color2) > Value(p.Color1) ? p.Color2 : p.Color1);
                    break;
                case "sw-cycle":
                    Effect(VigorGk30.Breathing, main, random: families.Count >= 2);
                    break;
                case "sp-wave":
                    if (rainbow) Effect(VigorGk30.Rainbow, main); else Effect(VigorGk30.Breathing, main, random: multi);
                    break;
                case "sp-plasma":
                case "sp-laser":
                    if (rainbow) Effect(VigorGk30.Meteor, main); else Effect(VigorGk30.Breathing, main, random: multi);
                    break;
                default:
                    Effect(VigorGk30.Breathing, main, random: multi);
                    break;
            }
            return Send(d);
        }
    }

    /// <summary>The colors a software effect is made of, at position u (0..1).</summary>
    private static Rgb ColorAt(EffectDefinition fx, EffectParameters p, double u)
    {
        if (fx.HasPalette || fx.FixedPalette is not null) return p.GetPalette(fx).Sample(u);
        if (fx.ColorCount > 0) return fx.ColorCount == 1 || u < 0.5 ? p.Color1 : p.Color2;
        var hex = fx.PreviewColors;
        return hex.Length > 0 && Rgb.TryParse(hex[(int)(u * hex.Length) % hex.Length], out var c) ? c : p.Color1;
    }

    /// <summary>Three brightness steps on the keyboard; 0 turns it off. The current program is sent again.</summary>
    public bool SetBrightness(int device, byte brightness, bool includePower)
    {
        lock (_gate)
        {
            if (Get(device) is not { } d) return false;
            d.Brightness = brightness;
            return d.Program == Program.None || Send(d);
        }
    }

    public bool Update(int device)
    {
        lock (_gate)
            return Get(device) is { } d && (d.Program == Program.None || Send(d));
    }

    public bool SetLightName(int device, ushort lightId, string name, ushort flags) => true; // names live in NightGlow's settings

    /// <summary>The report for the current program.</summary>
    private static byte[] Build(Dev d)
    {
        var off = VigorGk30.Report(VigorGk30.Off);
        switch (d.Program)
        {
            case Program.Effect:
            {
                // effects whose colors come from the keyboard itself: full color for the brightness step
                bool ownColors = d.Mode is VigorGk30.Rainbow or VigorGk30.Meteor or VigorGk30.Ripple
                    || (d.Mode == VigorGk30.Breathing && d.RandomColors);
                byte level = VigorGk30.Level(ownColors ? Rgb.White : d.Color, d.Brightness);
                if (level == 0) return off;
                byte color = ownColors ? (byte)0 : VigorGk30.ColorIndex(d.Color) ?? 0;
                return d.Mode switch
                {
                    VigorGk30.Static => VigorGk30.Report(VigorGk30.Static, color, brightness: level),
                    // breathing numbers its colors from 1 (0 = a new color each breath)
                    VigorGk30.Breathing => VigorGk30.Report(VigorGk30.Breathing, d.RandomColors ? (byte)0 : (byte)(color + 1), speed: d.Speed, brightness: level),
                    // direction 1 = left to right (checked on the keyboard)
                    VigorGk30.Rainbow or VigorGk30.Meteor => VigorGk30.Report(d.Mode, direction: d.Direction, speed: d.Speed, brightness: level),
                    VigorGk30.Ripple => VigorGk30.Report(VigorGk30.Ripple, speed: d.Speed, brightness: level),
                    _ => VigorGk30.Report(d.Mode, color, speed: d.Speed, brightness: level), // dimming: one color
                };
            }
            case Program.Zones:
            {
                var idx = d.Zone.Select(VigorGk30.ColorIndex).ToArray();
                if (idx.All(i => i is null)) return off;
                byte level = VigorGk30.Level(d.Zone.MaxBy(c => Math.Max(c.R, Math.Max(c.G, c.B))), d.Brightness);
                if (level == 0) return off;
                if (idx.Distinct().Count() == 1)
                    return VigorGk30.Report(VigorGk30.Static, idx[0]!.Value, brightness: level);
                // the keyboard cannot turn a single zone off: a black zone takes its neighbour's color
                var filled = new byte[VigorGk30.Zones];
                for (int z = 0; z < VigorGk30.Zones; z++)
                    filled[z] = idx[z] ?? Neighbour(idx, z);
                return VigorGk30.CustomReport(filled, level);
            }
            default:
                return off;
        }
    }

    private static byte Neighbour(byte?[] idx, int z)
    {
        for (int k = 1; k < VigorGk30.Zones; k++)
        {
            if (z - k >= 0 && idx[z - k] is byte l) return l;
            if (z + k < VigorGk30.Zones && idx[z + k] is byte r) return r;
        }
        return 6;
    }

    private static bool Send(Dev d)
    {
        var report = Build(d);
        if (d.Sent is not null && report.AsSpan().SequenceEqual(d.Sent)) return true; // the keyboard already has it
        d.Handle ??= Hid.OpenReadWrite(d.Path);
        if (d.Handle.IsInvalid) { d.Handle.Dispose(); d.Handle = null; return false; }
        long wait = d.LastWrite + MinGapMs - Environment.TickCount64;
        if (wait > 0) Thread.Sleep((int)wait);
        bool ok = Hid.SetFeature(d.Handle, report);
        d.LastWrite = Environment.TickCount64;
        if (ok) d.Sent = report;
        else
        {
            d.Handle.Dispose(); d.Handle = null; // reopen next time (sleep, USB reset)
            d.Sent = null;
        }
        return ok;
    }
}
