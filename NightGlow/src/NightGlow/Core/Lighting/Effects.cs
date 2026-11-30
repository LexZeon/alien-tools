namespace NightGlow.Core.Lighting;

public enum EffectKind { Hardware, Software, Off }

/// <summary>
/// One entry of the effect gallery. Hardware effects run inside the light controller
/// (no CPU use, keep running after the app exits); software effects are computed by
/// <see cref="EffectEngine"/> while NightGlow runs.
/// </summary>
public sealed record EffectDefinition(
    string Id,
    string Name,
    string Description,
    EffectKind Kind,
    string Glyph,
    int ColorCount,            // 0, 1 or 2 user colors
    bool HasSpeed,
    // keyboard (API v5) whole-device effect, if any
    HardwareEffect? KeyboardEffect,
    ColorMode KeyboardColorMode,
    // per-light action for chassis lights (API v4 and older), if any
    LightActionType? ZoneAction,
    string[] PreviewColors,
    bool HasDirection = false,
    bool HasPalette = false,
    bool Interactive = false)
{
    /// <summary>Preset entries (such as the default blue) use this color instead of the user's colors.</summary>
    public Rgb? FixedColor { get; init; }

    /// <summary>Effects with their own look (nebula, aurora) always use this palette.</summary>
    public string? FixedPalette { get; init; }

    /// <summary>
    /// Chassis lights (API v4) run this as a per-light hardware action whose phase length
    /// (the action's "time" byte) can be set. Keyboards (API v5) have no such setting.
    /// </summary>
    public bool HasDuration => Kind == EffectKind.Hardware &&
        ZoneAction is LightActionType.Pulse or LightActionType.Morph or LightActionType.Breathing;

    public string KindText => Kind switch
    {
        EffectKind.Hardware => "硬件",
        EffectKind.Software => Interactive ? "互动" : "软件",
        _ => "",
    };
}

public sealed record EffectParameters(Rgb Color1, Rgb Color2, int Speed /* 1..10 */, byte Brightness /* 0..255 */)
{
    public const int DefaultDuration = 4;

    public WaveDirection Direction { get; init; } = WaveDirection.LeftToRight;
    public string PaletteId { get; init; } = "rainbow";
    public bool AutoRain { get; init; } = true;
    public int Duration { get; init; } = DefaultDuration; // 1..10

    public Palette GetPalette() => Palette.Resolve(PaletteId, Color1, Color2);

    /// <summary>The palette an effect really uses (its own fixed palette, if it has one).</summary>
    public Palette GetPalette(EffectDefinition fx) => Palette.Resolve(fx.FixedPalette ?? PaletteId, Color1, Color2);

    /// <summary>Hardware tempo byte for API v5 whole-device effects. Smaller = faster (to be verified on hardware).</summary>
    public byte KeyboardTempo => (byte)Math.Clamp(11 - Speed, 1, 10);

    /// <summary>Tempo byte for per-light actions (API v4). Smaller = faster (to be verified on hardware).</summary>
    public byte ZoneTempo => (byte)Math.Clamp(255 - Speed * 22, 20, 255);

    /// <summary>
    /// Phase length byte for per-light actions (API v4). The default duration (4) gives 7,
    /// the value NightGlow used before this was adjustable. Scale to be verified on hardware.
    /// </summary>
    public byte ZoneTime => (byte)Math.Clamp(Duration * 2 - 1, 1, 19);

    /// <summary>Parameters as the effect will use them (preset colors replace the user's colors).</summary>
    public EffectParameters For(EffectDefinition fx) =>
        fx.FixedColor is { } c ? this with { Color1 = c, Color2 = c } : this;
}

public static class EffectCatalog
{
    /// <summary>Every user zone in its own color (see <see cref="CustomZone"/>).</summary>
    public const string ZoneColorsId = "zone-colors";

    private static readonly string[] Rainbow = { "#FF3B3B", "#FFB13B", "#F5FF3B", "#3BFF6E", "#3BD8FF", "#5B3BFF", "#E23BFF" };

    /// <summary>NightGlow's own default blue for the one-click "default color" preset.</summary>
    public static readonly Rgb DefaultBlue = new(0x0A, 0x5C, 0xFF);

    public static readonly IReadOnlyList<EffectDefinition> All = new EffectDefinition[]
    {
        new("sp-wave", "彩虹波", "选中的区域连成一片，彩虹按方向流过键盘和灯环，节奏一致（软件）", EffectKind.Software, "", 0, true,
            null, ColorMode.One, null, Rainbow, HasDirection: true, HasPalette: true),
        new("sp-ripple", "水滴涟漪", "点击预览图放出波纹，像水滴落入水面；也可以自动下雨（软件）", EffectKind.Software, "", 0, true,
            null, ColorMode.One, null, new[] { "#05070D", "#35D6E8", "#05070D", "#8B5CF6", "#05070D" }, HasPalette: true, Interactive: true),
        new("sp-nebula", "星云", "紫蓝粉色的云团缓慢漂移，偶尔有星星闪烁（软件）", EffectKind.Software, "", 0, true,
            null, ColorMode.One, null, new[] { "#1B0A66", "#6A1BFF", "#FF2FB4", "#00B7FF" }) { FixedPalette = "nebula" },
        new("sp-aurora", "极光", "一道道光幕左右飘动（软件）", EffectKind.Software, "", 0, true,
            null, ColorMode.One, null, new[] { "#021A12", "#00FFA3", "#00C8FF", "#6A5CFF" }) { FixedPalette = "aurora" },
        new("sp-laser", "激光扫描", "一道光束带着拖影扫过选中区域，方向可选（软件）", EffectKind.Software, "", 0, true,
            null, ColorMode.One, null, new[] { "#05070D", "#FF2A2A", "#FF8A8A", "#05070D" }, HasDirection: true, HasPalette: true),
        new("sp-stars", "星空", "深蓝夜空，每颗灯随机闪烁（软件）", EffectKind.Software, "", 0, true,
            null, ColorMode.One, null, new[] { "#020617", "#0B1A4A", "#C8D8FF", "#0B1A4A" }),
        new("sp-fire", "火焰", "火苗从前沿往上窜（软件）", EffectKind.Software, "", 0, true,
            null, ColorMode.One, null, new[] { "#000000", "#AA0A00", "#FF6E00", "#FFD228" }),
        new("sp-plasma", "等离子", "流动的彩色等离子纹理（软件）", EffectKind.Software, "", 0, true,
            null, ColorMode.One, null, Rainbow, HasPalette: true),

        new("static", "静态", "所有灯区保持同一个颜色", EffectKind.Hardware, "", 1, false,
            HardwareEffect.Static, ColorMode.One, LightActionType.Color, new[] { "#35D6E8", "#35D6E8" }),
        new("default-blue", "默认蓝", "一键恢复成蓝色静态灯光，不需要选颜色", EffectKind.Hardware, "", 0, false,
            HardwareEffect.Static, ColorMode.One, LightActionType.Color, new[] { "#0A5CFF", "#0A5CFF" })
            { FixedColor = DefaultBlue },
        new(ZoneColorsId, "分区配色", "分区亮自己的颜色。用在分区上：只改那个分区；用在整个区域上：区域里不属于任何分区的灯会熄灭", EffectKind.Hardware, "", 0, false,
            null, ColorMode.One, null, new[] { "#FF3B3B", "#FF3B3B", "#35D6E8", "#35D6E8", "#8B5CF6", "#8B5CF6" }),
        new("rainbow-wave", "硬件彩虹波", "关掉 NightGlow 也保持。颜色和方向由键盘固件决定，不能改；要换配色、方向或更丝滑，请用软件的彩虹波", EffectKind.Hardware, "", 0, true,
            HardwareEffect.SideWave, ColorMode.Spectrum, LightActionType.Morph, Rainbow),
        new("breathing", "呼吸", "颜色缓慢亮起再熄灭", EffectKind.Hardware, "", 1, true,
            HardwareEffect.Breathing, ColorMode.One, LightActionType.Breathing, new[] { "#101018", "#8B5CF6", "#101018" }),
        new("spectrum", "光谱循环", "所有灯区一起在全色谱中循环（硬件）", EffectKind.Hardware, "", 0, true,
            HardwareEffect.Rainbow, ColorMode.Spectrum, LightActionType.Rainbow, Rainbow),
        new("side-wave", "单色波", "单一颜色的波浪（固件动画，较生硬；要丝滑请用软件的彩虹波 + 自定义配色）", EffectKind.Hardware, "", 1, true,
            HardwareEffect.SideWave, ColorMode.One, LightActionType.Pulse, new[] { "#101018", "#35D6E8", "#101018", "#35D6E8" }),
        new("dual-wave", "双色波", "两种颜色交替的波浪（固件动画，较生硬；要丝滑请用软件的彩虹波 + 自定义配色）", EffectKind.Hardware, "", 2, true,
            HardwareEffect.DualWave, ColorMode.Two, LightActionType.Morph, new[] { "#35D6E8", "#8B5CF6", "#35D6E8", "#8B5CF6" }),
        new("pulse", "脉冲", "颜色快速闪烁", EffectKind.Hardware, "", 1, true,
            HardwareEffect.Pulse, ColorMode.One, LightActionType.Pulse, new[] { "#FF4D6D", "#101018", "#FF4D6D", "#101018" }),
        new("morph", "渐变", "在两种颜色之间来回过渡", EffectKind.Hardware, "", 2, true,
            HardwareEffect.Morph, ColorMode.Two, LightActionType.Morph, new[] { "#FF7A18", "#AF002D" }),
        new("bounce", "弹跳", "光点来回弹跳（键盘）", EffectKind.Hardware, "", 1, true,
            HardwareEffect.Bounce, ColorMode.One, null, new[] { "#101018", "#3BFF6E", "#101018" }),

        new("sw-cycle", "颜色循环", "所有选中区域一起平滑变换颜色（软件）", EffectKind.Software, "", 0, true,
            null, ColorMode.One, null, Rainbow, HasPalette: true),
        new("sw-breath", "柔和呼吸", "在两种颜色之间柔和呼吸（软件）", EffectKind.Software, "", 2, true,
            null, ColorMode.One, null, new[] { "#0B1E3F", "#35D6E8", "#0B1E3F" }),

        new("off", "关闭", "关闭选中区域的灯光", EffectKind.Off, "", 0, false,
            HardwareEffect.Static, ColorMode.One, LightActionType.Color, new[] { "#000000", "#000000" }),
    };

    public static EffectDefinition? Find(string? id) => All.FirstOrDefault(e => e.Id == id);
}
