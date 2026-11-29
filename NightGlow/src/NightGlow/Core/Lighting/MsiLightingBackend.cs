using Microsoft.Win32.SafeHandles;

namespace NightGlow.Core.Lighting;

/// <summary>
/// Packets of the MSI notebook keyboard controller "MysticLight MS-1609" (1462:1609, also
/// 0DB0:1604), a 4-zone RGB keyboard. The format was read from what MSI Center S sends to this
/// controller (facts only; no MSI code is used). Every change is two 64-byte feature reports,
/// report id 2: "select keys" (01) then "effect" (02). Commands NightGlow never sends: 02 A0
/// (save to firmware) and 02 FF (reset the microcontroller). There is no brightness command;
/// colors are scaled instead.
/// </summary>
internal static class MysticLightNb
{
    public const int Length = 64;
    public const int Zones = 4;

    public const byte EffectOff = 0, EffectStatic = 1, EffectBreathe = 2, EffectCycle = 3, EffectWave = 4;

    /// <summary>MSI's own rainbow: 7 color stops.</summary>
    private static readonly (byte Pos, Rgb C)[] Rainbow =
    {
        (0, new Rgb(0xFF, 0x00, 0x00)), (17, new Rgb(0xFF, 0xFF, 0x00)), (33, new Rgb(0x00, 0xFF, 0x00)),
        (50, new Rgb(0x00, 0xFF, 0xFF)), (67, new Rgb(0x00, 0x00, 0xFF)), (83, new Rgb(0xFF, 0x00, 0xFF)),
        (100, new Rgb(0xFF, 0x00, 0x00)),
    };

    /// <summary>Speeds MSI sends (seconds x 100): slow, medium, fast.</summary>
    public static ushort Speed(byte effect, int level /* 0 slow .. 2 fast */)
    {
        level = Math.Clamp(level, 0, 2);
        return effect switch
        {
            EffectBreathe or EffectCycle => (ushort)(800 - 200 * level),
            EffectWave => (ushort)(700 - 200 * level),
            _ => 0,
        };
    }

    /// <summary>Select keys: null = the whole keyboard, else zone 0..3.</summary>
    public static byte[] Select(int? zone)
    {
        var r = new byte[Length];
        r[0] = 0x02; r[1] = 0x01;
        if (zone is int z) r[2] = (byte)(1 << z);
        else for (int i = 2; i < 34; i++) r[i] = 0xFF;
        return r;
    }

    /// <summary>Effect for the selected keys.</summary>
    public static byte[] Effect(byte effect, ushort speed, bool leftToRight, IReadOnlyList<(byte Pos, Rgb C)> stops)
    {
        var r = new byte[Length];
        r[0] = 0x02; r[1] = 0x02;
        r[2] = effect;
        r[3] = (byte)(speed & 0xFF); r[4] = (byte)(speed >> 8);
        // [5], [6] = 0 (MSI always sends 0)
        r[7] = effect == EffectWave ? (byte)0x0F : (byte)0; // wavelength 1.5
        r[8] = 1;                                          // horizontal (MSI always sends 1)
        r[9] = effect == EffectWave && leftToRight ? (byte)1 : (byte)0;
        for (int i = 0; i < stops.Count && 10 + 4 * i + 3 < Length; i++)
        {
            int o = 10 + 4 * i;
            r[o] = stops[i].Pos; r[o + 1] = stops[i].C.R; r[o + 2] = stops[i].C.G; r[o + 3] = stops[i].C.B;
        }
        return r;
    }

    /// <summary>Stops for N custom colors, as MSI lays them out: (100/N)*k, then (100, first color).</summary>
    public static (byte Pos, Rgb C)[] CustomStops(IReadOnlyList<Rgb> colors)
    {
        int n = Math.Max(1, colors.Count);
        var stops = new (byte, Rgb)[n + 1];
        for (int k = 0; k < n; k++) stops[k] = ((byte)(100 / n * k), colors[k]);
        stops[n] = (100, colors[0]);
        return stops;
    }

    public static (byte Pos, Rgb C)[] RainbowStops(byte brightness) =>
        Rainbow.Select(s => (s.Pos, Scale(s.C, brightness))).ToArray();

    public static Rgb Scale(Rgb c, byte brightness) =>
        brightness >= 255 ? c : new Rgb((byte)(c.R * brightness / 255), (byte)(c.G * brightness / 255), (byte)(c.B * brightness / 255));
}

/// <summary>
/// MSI laptop keyboards with a "MysticLight" USB HID controller, driven with plain HID feature
/// reports from managed code, so it runs natively on Windows on Arm (the MSI RTX Spark laptops)
/// where the Alienware core library is not available.
/// </summary>
public sealed class MsiLightingBackend : ILightingBackend
{
    /// <summary>Controllers whose packet format is confirmed (see <see cref="MysticLightNb"/>).</summary>
    private static readonly (ushort Vid, ushort Pid)[] Known = { (0x1462, 0x1609), (0x0DB0, 0x1604) };

    /// <summary>Software effects: at most one frame per this many ms (MSI itself never streams frames).</summary>
    private const int ZoneFrameMs = 40;

    private enum Program { None, Zones, Custom, Rainbow, Off }

    private sealed class Dev
    {
        public required string Path;
        public SafeFileHandle? Handle;
        public Program Program = Program.None;
        public byte Effect = MysticLightNb.EffectStatic;
        public int SpeedLevel = 1;
        public bool LeftToRight = true;
        public Rgb[] Custom = { Rgb.White };
        public readonly Rgb[] Zone = new Rgb[MysticLightNb.Zones];
        public readonly Rgb?[] Sent = new Rgb?[MysticLightNb.Zones];
        public byte Brightness = 255;
        public long LastFrame;
    }

    private readonly object _gate = new();
    private readonly List<Dev> _devs = new();

    public bool IsSimulated => false;

    private static IEnumerable<Hid.Info> FindKnown()
    {
        foreach (var vid in Known.Select(k => k.Vid).Distinct())
            foreach (var info in Hid.Find(vid))
                if (Known.Contains((info.Vid, info.Pid)) && info.FeatureLength >= MysticLightNb.Length)
                    yield return info;
    }

    /// <summary>True when a supported MSI keyboard controller is present.</summary>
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
                    Index = _devs.Count - 1, Vid = info.Vid, Pid = info.Pid, Api = LightApi.Msi,
                    Name = string.IsNullOrWhiteSpace(info.Product) ? $"MSI Mystic Light {info.Pid:X4}" : info.Product,
                    HasHardwareEffects = true, WholeFrameMs = ZoneFrameMs,
                };
                // zone order left to right is assumed (bit 0 = left); the Lights page can reorder them
                ld.Zones.Add(new LightZone { Id = 0, Name = "键盘 左区" });
                ld.Zones.Add(new LightZone { Id = 1, Name = "键盘 左中区" });
                ld.Zones.Add(new LightZone { Id = 2, Name = "键盘 右中区" });
                ld.Zones.Add(new LightZone { Id = 3, Name = "键盘 右区" });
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

    private Dev? Get(int device) => device >= 0 && device < _devs.Count ? _devs[device] : null;

    /// <summary>Stages one zone (all zones for the whole-device id); sent by <see cref="Update"/>.</summary>
    public bool SetColor(int device, ushort lightId, Rgb color)
    {
        lock (_gate)
        {
            if (Get(device) is not { } d) return false;
            StageZone(d, lightId, color);
            return true;
        }
    }

    /// <summary>Zone colors, sent now (software effects call this every frame; unchanged zones are skipped).</summary>
    public bool SetColors(int device, IReadOnlyList<(ushort Id, Rgb Color)> items)
    {
        lock (_gate)
        {
            if (Get(device) is not { } d) return false;
            foreach (var (id, c) in items) StageZone(d, id, c);
            long now = Environment.TickCount64;
            if (now - d.LastFrame < ZoneFrameMs) return true; // too soon: the next frame carries newer colors
            d.LastFrame = now;
            return Send(d, onlyChanged: true);
        }
    }

    private static void StageZone(Dev d, ushort lightId, Rgb color)
    {
        if (d.Program != Program.Zones) { Array.Clear(d.Sent); d.Program = Program.Zones; }
        if (lightId < MysticLightNb.Zones) d.Zone[lightId] = color;
        else Array.Fill(d.Zone, color); // whole keyboard
    }

    public bool SetAction(int device, ushort lightId, IReadOnlyList<LightAction> actions) =>
        actions.Count > 0 && SetColors(device, new[] { (lightId, actions[0].Color) });

    /// <summary>Firmware effects, mapped onto the ones MSI Center S offers for this keyboard.</summary>
    public bool SetHardwareEffect(int device, HardwareEffect effect, byte tempo, ColorMode mode, Rgb c1, Rgb c2)
    {
        lock (_gate)
        {
            if (Get(device) is not { } d) return false;
            // NightGlow tempo 1 (fast) .. 10 (slow) -> MSI slow / medium / fast
            d.SpeedLevel = tempo <= 3 ? 2 : tempo <= 7 ? 1 : 0;
            d.LeftToRight = true;
            (d.Program, d.Effect, d.Custom) = effect switch
            {
                HardwareEffect.Off => (Program.Off, MysticLightNb.EffectOff, d.Custom),
                HardwareEffect.Breathing or HardwareEffect.Pulse => (Program.Custom, MysticLightNb.EffectBreathe, new[] { c1 }),
                HardwareEffect.Morph => (Program.Custom, MysticLightNb.EffectBreathe, new[] { c1, c2 }),
                HardwareEffect.Rainbow => (Program.Rainbow, MysticLightNb.EffectCycle, d.Custom),
                HardwareEffect.SideWave when mode == ColorMode.Spectrum => (Program.Rainbow, MysticLightNb.EffectWave, d.Custom),
                HardwareEffect.SideWave or HardwareEffect.Bounce or HardwareEffect.Laser => (Program.Custom, MysticLightNb.EffectWave, new[] { c1 }),
                HardwareEffect.DualWave => (Program.Custom, MysticLightNb.EffectWave, new[] { c1, c2 }),
                _ => (Program.Custom, MysticLightNb.EffectStatic, new[] { c1 }),
            };
            return Send(d, onlyChanged: false);
        }
    }

    /// <summary>No brightness command on this controller: the current program is re-sent with scaled colors.</summary>
    public bool SetBrightness(int device, byte brightness, bool includePower)
    {
        lock (_gate)
        {
            if (Get(device) is not { } d) return false;
            if (d.Brightness == brightness) return true;
            d.Brightness = brightness;
            return d.Program == Program.None || Send(d, onlyChanged: false);
        }
    }

    public bool Update(int device)
    {
        lock (_gate)
            return Get(device) is { } d && (d.Program == Program.None || Send(d, onlyChanged: d.Program == Program.Zones));
    }

    public bool SetLightName(int device, ushort lightId, string name, ushort flags) => true; // names live in NightGlow's settings

    /// <summary>The reports for the current program, in the order MSI Center S sends them.</summary>
    private static List<byte[]> Build(Dev d, bool onlyChanged)
    {
        var reports = new List<byte[]>();
        var speed = MysticLightNb.Speed(d.Effect, d.SpeedLevel);
        switch (d.Program)
        {
            case Program.Off:
                reports.Add(MysticLightNb.Select(null));
                reports.Add(MysticLightNb.Effect(MysticLightNb.EffectOff, 0, false, Array.Empty<(byte, Rgb)>()));
                break;
            case Program.Custom:
                reports.Add(MysticLightNb.Select(null));
                reports.Add(MysticLightNb.Effect(d.Effect, speed, d.LeftToRight,
                    MysticLightNb.CustomStops(d.Custom.Select(c => MysticLightNb.Scale(c, d.Brightness)).ToList())));
                break;
            case Program.Rainbow:
                // MSI sends its rainbow zone by zone, each with the same 7 stops
                var rainbow = MysticLightNb.RainbowStops(d.Brightness);
                for (int z = 0; z < MysticLightNb.Zones; z++)
                {
                    reports.Add(MysticLightNb.Select(z));
                    reports.Add(MysticLightNb.Effect(d.Effect, speed, d.LeftToRight, rainbow));
                }
                break;
            case Program.Zones:
                for (int z = 0; z < MysticLightNb.Zones; z++)
                {
                    var c = MysticLightNb.Scale(d.Zone[z], d.Brightness);
                    if (onlyChanged && d.Sent[z] == c) continue;
                    reports.Add(MysticLightNb.Select(z));
                    reports.Add(MysticLightNb.Effect(MysticLightNb.EffectStatic, 0, false, MysticLightNb.CustomStops(new[] { c })));
                    d.Sent[z] = c;
                }
                break;
        }
        return reports;
    }

    private static bool Send(Dev d, bool onlyChanged)
    {
        var reports = Build(d, onlyChanged);
        if (reports.Count == 0) return true;
        d.Handle ??= Hid.OpenReadWrite(d.Path);
        if (d.Handle.IsInvalid) { d.Handle.Dispose(); d.Handle = null; return false; }
        bool ok = true;
        var ack = new byte[MysticLightNb.Length];
        foreach (var report in reports)
        {
            ok &= Hid.SetFeature(d.Handle, report);
            // MSI reads report 1 after every write (result unused); do the same
            Array.Clear(ack); ack[0] = 0x01;
            Hid.GetFeature(d.Handle, ack);
        }
        if (!ok)
        {
            d.Handle.Dispose(); d.Handle = null; // reopen next time (sleep, USB reset)
            Array.Clear(d.Sent);
        }
        return ok;
    }
}
