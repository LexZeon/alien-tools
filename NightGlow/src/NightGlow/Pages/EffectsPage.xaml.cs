using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using NightGlow.Core;
using NightGlow.Core.Lighting;

namespace NightGlow.Pages;

public static class EffectVisuals
{
    public static Brush MakeBrush(string[] colors)
    {
        var b = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 0) };
        for (int i = 0; i < colors.Length; i++)
            if (Rgb.TryParse(colors[i], out var c))
                b.GradientStops.Add(new GradientStop { Color = c.ToColor(), Offset = colors.Length > 1 ? (double)i / (colors.Length - 1) : 0 });
        return b;
    }
}

/// <summary>One selectable region (keyboard, ring, logo, other) or user zone.</summary>
public sealed partial class RegionChip : ObservableObject
{
    public RegionKind? Kind { get; init; }
    public CustomZone? Zone { get; init; }
    public bool IsRegion => Kind is not null;
    public bool IsZone => Zone is not null;
    public string Glyph => Kind is { } k ? Regions.Glyph(k) : "";

    /// <summary>Selection key: the region name, or "zone:id".</summary>
    public string Key => Kind is { } k ? k.ToString() : LightingService.ZonePrefix + Zone!.Id;

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private Brush? _swatch;
    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private bool _isAvailable = true;
    [ObservableProperty] private string _note = "";

    public event EventHandler? CheckedChanged;
    partial void OnIsCheckedChanged(bool value) => CheckedChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>A user zone in the "my zones" list.</summary>
public sealed partial class UserZoneRow : ObservableObject
{
    public required CustomZone Zone { get; init; }
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private Brush? _swatch;
    [ObservableProperty] private string _countText = "";
}

public sealed partial class EffectsPage : Page, IRefreshable
{
    private readonly System.Collections.ObjectModel.ObservableCollection<RegionChip> _chips = new();
    private readonly System.Collections.ObjectModel.ObservableCollection<UserZoneRow> _zoneRows = new();
    private readonly HashSet<string> _picked = new();   // lights picked with box selection ("VID:PID/id")
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    // changes are applied right away (like a vendor control center), debounced so slider drags stay smooth
    private readonly DispatcherTimer _applyTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Dictionary<int, LayoutPoint> _centers = new();
    private EffectDefinition? _fx;
    private Rgb _c1, _c2;
    private bool _loading = true;

    public EffectsPage()
    {
        InitializeComponent();
        _previewTimer.Tick += (_, _) => RenderPreview();
        _applyTimer.Tick += async (_, _) => { _applyTimer.Stop(); await ApplyNowAsync(); };
        EffectGrid.ItemsSource = EffectCatalog.All;
        PaletteGrid.ItemsSource = Palette.All;
        foreach (var (_, name, glyph) in WaveDirections.All) DirectionBox.Items.Add($"{glyph}   {name}");
        foreach (var k in Regions.All)
        {
            var chip = new RegionChip { Kind = k, Name = Regions.Name(k) };
            chip.CheckedChanged += Chip_CheckedChanged;
            _chips.Add(chip);
        }
        RegionList.ItemsSource = _chips;
        ZoneList.ItemsSource = _zoneRows;
        LaptopView.RegionTapped += (_, kind) =>
        {
            var chip = _chips.First(c => c.Kind == kind);
            if (chip.IsAvailable) chip.IsChecked = !chip.IsChecked;
        };
        LaptopView.SurfaceTapped += (_, pos) => App.Lighting.Ripples.Add(pos.X, pos.Y);
        LaptopView.LightsPicked += LaptopView_LightsPicked;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _loading = true;
        var s = App.Settings;
        _c1 = Rgb.TryParse(s.Color1, out var c1) ? c1 : new Rgb(0x35, 0xD6, 0xE8);
        _c2 = Rgb.TryParse(s.Color2, out var c2) ? c2 : new Rgb(0x8B, 0x5C, 0xF6);
        SpeedSlider.Value = Math.Clamp(s.Speed, 1, 10);
        BrightSlider.Value = Math.Clamp(Math.Round(s.Brightness / 2.55), 10, 100);
        var dir = Enum.TryParse<WaveDirection>(s.Direction, out var d) ? d : WaveDirection.LeftToRight;
        DirectionBox.SelectedIndex = Math.Max(0, Array.FindIndex(WaveDirections.All, x => x.Dir == dir));
        PaletteGrid.SelectedItem = Palette.All.FirstOrDefault(p => p.Id == s.Palette) ?? Palette.All[0];
        RainSwitch.IsOn = s.AutoRain;
        DurationSlider.Value = Math.Clamp(s.Duration, 1, 10);
        ModeButtons.SelectedIndex = (int)App.Lighting.Mode;
        RebuildZones();
        foreach (var chip in _chips) chip.IsChecked = s.SelectedRegions.Contains(chip.Key);
        UpdateSwatches();

        App.Lighting.LayoutChanged += Lighting_LayoutChanged;
        // opening the page shows the last effect but does not send anything to the lights
        EffectGrid.SelectedItem = EffectCatalog.Find(s.EffectId) ?? EffectCatalog.All[0];
        _loading = false;
        Refresh();
        MainWindow.TrayHiddenChanged += Window_TrayHiddenChanged;
        if (!MainWindow.IsHiddenInTray) _previewTimer.Start();
        MaybeAutoStartDemo();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        StopDemo();
        _previewTimer.Stop();
        MainWindow.TrayHiddenChanged -= Window_TrayHiddenChanged;
        if (_applyTimer.IsEnabled) { _applyTimer.Stop(); _ = ApplyNowAsync(); }
        App.Lighting.LayoutChanged -= Lighting_LayoutChanged;
    }

    // nobody sees the preview while NightGlow sits in the tray (the lights keep running)
    private void Window_TrayHiddenChanged(object? sender, bool hidden)
    {
        if (hidden) _previewTimer.Stop();
        else _previewTimer.Start();
    }

    private void ScheduleApply()
    {
        if (_loading) return;
        _applyTimer.Stop();
        _applyTimer.Start();
    }

    private void Lighting_LayoutChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Refresh);

    public void Refresh()
    {
        var layout = App.Lighting.Layout;
        LaptopView.SetLayout(layout);
        _centers.Clear();
        UpdateRegions();
    }

    private IEnumerable<RegionKind> SelectedKinds => _chips.Where(c => c.IsChecked && c.IsAvailable && c.Kind is not null).Select(c => c.Kind!.Value);

    /// <summary>Selected regions and zones as selection keys ("Keyboard", "zone:id").</summary>
    private List<string> SelectedKeys => _chips.Where(c => c.IsChecked && c.IsAvailable).Select(c => c.Key).ToList();

    private IEnumerable<string> SelectedZoneLights => _chips.Where(c => c.IsChecked && c.IsAvailable && c.Zone is not null).SelectMany(c => c.Zone!.Lights);

    private void ShowSelection() => LaptopView.SetSelected(SelectedKinds, SelectedZoneLights);

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var chip in _chips.Where(c => c.IsAvailable)) chip.IsChecked = true;
    }

    private void Chip_CheckedChanged(object? sender, EventArgs e)
    {
        ShowSelection();
        if (_loading) return;
        StopDemoOnUserChange();
        App.Settings.SelectedRegions = _chips.Where(c => c.IsChecked).Select(c => c.Key).ToList();
        UpdateRegionNote();
        ScheduleApply();
    }

    private void UpdateRegions()
    {
        var layout = App.Lighting.Layout;
        foreach (var chip in _chips)
        {
            if (chip.Zone is { } zone)
            {
                // a user zone: available when at least one of its lights is present
                var pts = App.Lighting.PointsFor(new[] { chip.Key });
                chip.IsAvailable = pts.Count > 0;
                var zr = new LightRegion { Kind = RegionKind.Other };
                zr.Points.AddRange(pts);
                var (zok, znote) = _fx is null || pts.Count == 0 ? (true, "") : LightingService.Supports(zr, _fx);
                chip.IsAvailable &= zok;
                chip.Note = pts.Count == 0 ? "这个分区的灯现在都不在" : $"{pts.Count} 个灯 · {znote}";
                continue;
            }
            var region = layout.Get(chip.Kind!.Value);
            if (region is null)
            {
                chip.IsAvailable = false;
                chip.Note = chip.Kind == RegionKind.Keyboard ? "没有找到键盘灯光" : "还没标定：到“灯光”页给灯区起名并分配区域";
                continue;
            }
            var (ok, note) = _fx is null ? (true, "") : LightingService.Supports(region, _fx);
            chip.IsAvailable = ok;
            chip.Note = $"{region.Points.Count} 个灯 · {note}";
        }
        ShowSelection();
        UpdateRegionNote();
    }

    private void UpdateRegionNote()
    {
        var missing = _chips.Where(c => c.Kind is { } k && !c.IsAvailable && App.Lighting.Layout.Get(k) is null).Select(c => c.Name).ToList();
        var kb = App.Lighting.Layout.Get(RegionKind.Keyboard);
        var parts = new List<string>();
        if (kb is { IsWholeDevice: true } && _fx?.Kind == EffectKind.Software)
            parts.Add("键盘还没标定键位，软件灯效下整块键盘显示同一颜色；到“灯光”页做键位标定后可以逐键流动。");
        if (missing.Count > 0) parts.Add("未标定：" + string.Join("、", missing) + "。");
        RegionNote.Text = string.Join(" ", parts);
        RegionNote.Visibility = parts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private EffectParameters Params() =>
        new(_c1, _c2, (int)SpeedSlider.Value, (byte)Math.Round(BrightSlider.Value * 2.55))
        {
            Direction = WaveDirections.All[Math.Max(0, DirectionBox.SelectedIndex)].Dir,
            PaletteId = (PaletteGrid.SelectedItem as Palette)?.Id ?? "rainbow",
            AutoRain = RainSwitch.IsOn,
            Duration = (int)DurationSlider.Value,
        };

    private void EffectGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _fx = EffectGrid.SelectedItem as EffectDefinition;
        if (_fx is null) return;
        FxName.Text = _fx.Name + (_fx.Kind == EffectKind.Hardware ? "（硬件）" : _fx.Kind == EffectKind.Software ? (_fx.Interactive ? "（互动）" : "（软件）") : "");
        FxDesc.Text = _fx.Description;
        UpdateOptionRows();
        LaptopView.InteractiveMode = _fx.Interactive;
        UpdateCanvasHint();
        UpdateRegions();
        StopDemoOnUserChange(demoControl: true);
        ScheduleApply();
    }

    private void UpdateOptionRows()
    {
        if (_fx is null) return;
        bool custom = _fx.HasPalette && (PaletteGrid.SelectedItem as Palette)?.Id == Palette.CustomId;
        int colors = Math.Max(_fx.ColorCount, custom ? 2 : 0);
        ColorRow.Visibility = colors > 0 ? Visibility.Visible : Visibility.Collapsed;
        Color2Button.Visibility = colors > 1 ? Visibility.Visible : Visibility.Collapsed;
        SpeedRow.Visibility = _fx.HasSpeed ? Visibility.Visible : Visibility.Collapsed;
        DurationRow.Visibility = _fx.HasDuration ? Visibility.Visible : Visibility.Collapsed;
        DirectionRow.Visibility = _fx.HasDirection ? Visibility.Visible : Visibility.Collapsed;
        PaletteRow.Visibility = _fx.HasPalette ? Visibility.Visible : Visibility.Collapsed;
        RainRow.Visibility = _fx.Interactive ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Option_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        StopDemoOnUserChange(demoControl: true);
        App.Settings.Direction = WaveDirections.All[Math.Max(0, DirectionBox.SelectedIndex)].Dir.ToString();
        App.Settings.Palette = (PaletteGrid.SelectedItem as Palette)?.Id ?? "rainbow";
        UpdateOptionRows();
        ScheduleApply();
    }

    private void Param_Changed(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_loading) return;
        StopDemoOnUserChange();
        App.Settings.Speed = (int)SpeedSlider.Value;
        App.Settings.Brightness = (int)Math.Round(BrightSlider.Value * 2.55);
        App.Settings.Duration = (int)DurationSlider.Value;
        ScheduleApply();
    }

    private async void ModeButtons_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // RadioButtons raises SelectionChanged late (after layout), so compare with the current
        // mode instead of relying on the _loading flag alone.
        if (_loading || ModeButtons.SelectedIndex < 0) return;
        var mode = (LightingMode)ModeButtons.SelectedIndex;
        if (mode == App.Lighting.Mode) return;
        await App.Lighting.SetModeAsync(mode);
        string what = mode switch
        {
            LightingMode.Dim => $"已调暗到正常亮度的 {LightingService.DimPercent}%",
            LightingMode.Off => "已关闭所有灯光",
            _ => "已恢复正常亮度",
        };
        ApplyStatus.Text = what + (App.Lighting.IsSimulated ? "（演示模式，没有发送到硬件）。" : "。");
    }

    private void Rain_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        StopDemoOnUserChange(demoControl: true);
        App.Settings.AutoRain = RainSwitch.IsOn;
        ScheduleApply();
    }

    private void RenderPreview()
    {
        if (_fx is null) return;
        var fx = _fx;
        var p = Params();
        var pal = p.GetPalette(fx);
        double now = EffectClock.Now;
        var drops = fx.Interactive
            ? App.Lighting.Ripples.Frame(now, SpatialEffects.RippleLife(p.Speed), p.AutoRain, SpatialEffects.RainEvery(p.Speed))
            : Array.Empty<RippleField.Drop>();

        bool zones = fx.Id == EffectCatalog.ZoneColorsId;
        LaptopView.ShowAllLights = zones;
        if (zones)
        {
            double k = p.Brightness / 255.0;
            LaptopView.Render(pt => (App.Lighting.ZoneColor(pt) ?? Rgb.Black).Scale(k));
            return;
        }
        LaptopView.Render(pt =>
        {
            // a keyboard without key map gets one color for all keys in software effects:
            // sample it where the engine does, at the keyboard center
            var q = pt.IsWholeDevice && fx.Kind != EffectKind.Hardware ? Center(pt) : pt;
            return PreviewRenderer.ColorAt(fx, p, pal, now, q, drops);
        }, drops, pal, now, p.Speed);
    }

    private LayoutPoint Center(LayoutPoint pt)
    {
        if (!_centers.TryGetValue(pt.Device.Index, out var c))
        {
            c = App.Lighting.Layout.Get(RegionKind.Keyboard)?.Points.FirstOrDefault(x => x.Device.Index == pt.Device.Index) ?? pt;
            _centers[pt.Device.Index] = c;
        }
        return c;
    }

    private void UpdateSwatches()
    {
        Color1Swatch.Background = new SolidColorBrush(_c1.ToColor());
        Color2Swatch.Background = new SolidColorBrush(_c2.ToColor());
    }

    private void ColorButton_Click(object sender, RoutedEventArgs e)
    {
        var btn = (Button)sender;
        bool first = (string)btn.Tag == "1";
        var picker = new ColorPicker { IsAlphaEnabled = false, ColorSpectrumShape = ColorSpectrumShape.Ring, Color = (first ? _c1 : _c2).ToColor() };
        picker.ColorChanged += (_, a) =>
        {
            var c = Rgb.FromColor(a.NewColor);
            if (first) { _c1 = c; App.Settings.Color1 = c.ToHex(); }
            else { _c2 = c; App.Settings.Color2 = c.ToHex(); }
            UpdateSwatches();
        };
        var flyout = new Flyout { Content = picker };
        flyout.Closed += (_, _) => { StopDemoOnUserChange(); ScheduleApply(); };
        flyout.ShowAt(btn);
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        StopDemo(); // "apply again" also ends the showcase, which would switch the effect again
        _applyTimer.Stop();
        await ApplyNowAsync();
    }

    private async Task ApplyNowAsync()
    {
        if (_fx is null) return;
        var fx = _fx;
        bool zones = fx.Id == EffectCatalog.ZoneColorsId;
        var kinds = SelectedKinds.ToList();
        var keys = SelectedKeys;
        var points = App.Lighting.PointsFor(keys);
        if (zones && App.Lighting.Zones.Count == 0) { ApplyStatus.Text = "还没有分区：先点「框选灯光」框住一些灯，再点「用选中的灯新建分区」。"; return; }
        if (!zones && points.Count == 0) { ApplyStatus.Text = "请先选择至少一个区域。"; return; }
        await App.Lighting.ApplyEffectAsync(fx, Params(), points, keys);
        App.Settings.EffectId = fx.Id;
        App.Settings.Save();
        _loading = true;
        ModeButtons.SelectedIndex = (int)App.Lighting.Mode; // applying returns to normal mode
        _loading = false;
        var names = zones ? "所有分区" : string.Join("、", _chips.Where(c => c.IsChecked && c.IsAvailable).Select(c => c.Name));
        bool keyboardCovered = kinds.Contains(RegionKind.Keyboard) || points.Any(pt => pt.Region == RegionKind.Keyboard);
        ApplyStatus.Text = App.Lighting.IsSimulated
            ? $"演示模式：“{fx.Name}”→ {names}（没有发送到硬件）。"
            : $"已应用“{fx.Name}”→ {names}。" + (fx.Kind == EffectKind.Software
                ? (App.Settings.CloseToTray ? "关闭窗口后 NightGlow 在托盘里继续运行灯效。" : "退出 NightGlow 后灯光停在最后一帧。")
                : "")
              + (!zones && !keyboardCovered && App.Lighting.Layout.Get(RegionKind.Keyboard) is not null ? " 注意：键盘没有选中，键盘不会变。" : "");
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        StopDemo();
        App.Lighting.StopSoftwareEffect();
        ApplyStatus.Text = "软件灯效已停止，灯光保持最后一帧。";
    }

    // ---- box selection and user zones ----

    private static readonly string[] ZoneColors = { "#FF3B3B", "#35D6E8", "#3BFF6E", "#FFB13B", "#8B5CF6", "#FF2FB4", "#FFFFFF", "#0A5CFF" };

    private void BoxSelect_Toggled(object sender, RoutedEventArgs e)
    {
        bool on = BoxSelectToggle.IsChecked == true;
        StopDemoOnUserChange();
        LaptopView.SelectMode = on;
        UpdateCanvasHint();
    }

    private void UpdateCanvasHint() =>
        CanvasHint.Text = LaptopView.SelectMode ? "拖动框选 · Ctrl 加选 · Alt 减选 · 单击切换一个灯"
            : _fx?.Interactive == true ? "点击任意位置放出波纹 · 区域在右侧选择" : "点击区域选中或取消";

    private void LaptopView_LightsPicked(object? sender, (IReadOnlyList<LayoutPoint> Points, Controls.LaptopCanvas.PickOp Op) e)
    {
        var keys = e.Points.Select(pt => SpatialLayout.Key(pt.Device, pt.LightId)).ToList();
        switch (e.Op)
        {
            case Controls.LaptopCanvas.PickOp.Replace: _picked.Clear(); _picked.UnionWith(keys); break;
            case Controls.LaptopCanvas.PickOp.Add: _picked.UnionWith(keys); break;
            case Controls.LaptopCanvas.PickOp.Remove: _picked.ExceptWith(keys); break;
            default:
                foreach (var k in keys)
                    if (!_picked.Remove(k)) _picked.Add(k);
                break;
        }
        ShowPicked();
    }

    private void ShowPicked()
    {
        LaptopView.SetPicked(_picked);
        PickText.Text = _picked.Count > 0 ? $"已选 {_picked.Count} 个灯" : LaptopView.SelectMode ? "还没选中灯" : "";
        NewZoneButton.IsEnabled = _picked.Count > 0;
        ClearPickButton.IsEnabled = _picked.Count > 0;
    }

    private void ClearPick_Click(object sender, RoutedEventArgs e)
    {
        _picked.Clear();
        ShowPicked();
    }

    private void NewZone_Click(object sender, RoutedEventArgs e)
    {
        if (_picked.Count == 0) return;
        StopDemoOnUserChange();
        var used = App.Lighting.Zones.Select(z => z.Name).ToHashSet();
        int n = 1;
        while (used.Contains($"分区 {n}")) n++;
        Rgb.TryParse(ZoneColors[App.Lighting.Zones.Count % ZoneColors.Length], out var color);
        var zone = App.Lighting.AddZone($"分区 {n}", color, _picked);
        _picked.Clear();
        ShowPicked();
        RebuildZones();
        ApplyStatus.Text = $"已新建「{zone.Name}」（{zone.Lights.Count} 个灯）。点它左边的色块换颜色。";
        // show the zones right away
        if (_fx?.Id == EffectCatalog.ZoneColorsId) ScheduleApply();
        else EffectGrid.SelectedItem = EffectCatalog.Find(EffectCatalog.ZoneColorsId);
    }

    /// <summary>Zone chips (after the region chips) and the "my zones" rows, from the saved zones.</summary>
    private void RebuildZones()
    {
        var selected = App.Settings.SelectedRegions.ToHashSet();
        foreach (var old in _chips.Where(c => c.IsZone).ToList())
        {
            old.CheckedChanged -= Chip_CheckedChanged;
            _chips.Remove(old);
        }
        _zoneRows.Clear();
        foreach (var z in App.Lighting.Zones)
        {
            var brush = new SolidColorBrush((Rgb.TryParse(z.Color, out var c) ? c : Rgb.White).ToColor());
            var chip = new RegionChip { Zone = z, Name = z.Name, Swatch = brush, IsChecked = selected.Contains(LightingService.ZonePrefix + z.Id) };
            chip.CheckedChanged += Chip_CheckedChanged;
            _chips.Add(chip);
            _zoneRows.Add(new UserZoneRow { Zone = z, Name = z.Name, Swatch = brush, CountText = $"{z.Lights.Count} 个灯" });
        }
        if (!_loading) UpdateRegions();
    }

    private static UserZoneRow? RowOf(object sender) => (sender as FrameworkElement)?.Tag as UserZoneRow;

    /// <summary>After a zone changed: save, refresh the lists, and show it if the zone colors are on.</summary>
    private void ZoneEdited(bool relight)
    {
        App.Lighting.ZonesEdited();
        RebuildZones();
        if (relight && _fx?.Id == EffectCatalog.ZoneColorsId) ScheduleApply();
    }

    private void ZoneColor_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        var start = Rgb.TryParse(row.Zone.Color, out var c0) ? c0 : Rgb.White;
        var picker = new ColorPicker { IsAlphaEnabled = false, ColorSpectrumShape = ColorSpectrumShape.Ring, Color = start.ToColor() };
        var flyout = new Flyout { Content = picker };
        flyout.Closed += (_, _) =>
        {
            var c = Rgb.FromColor(picker.Color);
            if (c == start) return;
            StopDemoOnUserChange();
            row.Zone.Color = c.ToHex();
            ZoneEdited(relight: true);
        };
        flyout.ShowAt((FrameworkElement)sender);
    }

    private void ZoneName_LostFocus(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        var name = (sender as TextBox)?.Text.Trim() ?? "";
        if (name.Length == 0 || name == row.Zone.Name) { row.Name = row.Zone.Name; return; }
        row.Zone.Name = name;
        ZoneEdited(relight: false);
    }

    private void ZonePick_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        _picked.Clear();
        _picked.UnionWith(row.Zone.Lights);
        BoxSelectToggle.IsChecked = true;
        ShowPicked();
    }

    private void ZoneReplace_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        if (_picked.Count == 0) { ApplyStatus.Text = "先用「框选灯光」选中要放进这个分区的灯。"; return; }
        row.Zone.Lights = _picked.ToList();
        _picked.Clear();
        ShowPicked();
        ZoneEdited(relight: true);
    }

    private void ZoneAdd_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        if (_picked.Count == 0) { ApplyStatus.Text = "先用「框选灯光」选中要加入这个分区的灯。"; return; }
        row.Zone.Lights = row.Zone.Lights.Union(_picked).ToList();
        _picked.Clear();
        ShowPicked();
        ZoneEdited(relight: true);
    }

    private void ZoneDelete_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        App.Lighting.DeleteZone(row.Zone);
        RebuildZones();
        ApplyStatus.Text = $"已删除「{row.Zone.Name}」。";
        if (_fx?.Id == EffectCatalog.ZoneColorsId) ScheduleApply();
    }

    // ---- one-click showcase: plays the effects one after another, with a caption ----

    private sealed record DemoStep(string FxId, WaveDirection Dir, string Palette, double Seconds, string Caption, string CaptionZh, bool Drops = false);

    private static readonly DemoStep[] DemoSteps =
    {
        new("sp-wave", WaveDirection.LeftToRight, "rainbow", 5, "🌈 One rainbow across every zone", "彩虹波 · 键盘、触控板、Logo、背部灯环连成一片"),
        new("sp-wave", WaveDirection.Clockwise, "rainbow", 4, "🔄 Around the rear ring", "顺时针环绕"),
        new("sp-wave", WaveDirection.CenterOut, "aurora", 4, "🎨 8 directions · palettes", "8 个方向 · 一键换配色"),
        new("sp-ripple", WaveDirection.LeftToRight, "rainbow", 8, "💧 Click anywhere for ripples", "点哪里，就从哪里荡开涟漪", Drops: true),
        new("sp-nebula", WaveDirection.LeftToRight, "nebula", 5, "🌌 Nebula", "星云"),
        new("sp-aurora", WaveDirection.LeftToRight, "aurora", 5, "🌠 Aurora", "极光"),
        new("sp-laser", WaveDirection.LeftToRight, "ember", 4, "⚡ Laser scan with trails", "激光扫描 · 带拖影"),
        new("sp-fire", WaveDirection.LeftToRight, "rainbow", 5, "🔥 Fire", "火焰"),
        new("sp-plasma", WaveDirection.LeftToRight, "rainbow", 4, "🔮 Plasma", "等离子"),
        new("sp-wave", WaveDirection.LeftToRight, "sakura", 4, "⌨️ Per-key, 40 fps, mapped on real hardware", "逐键 40 帧 · 键位在真机上实测"),
        new("sp-wave", WaveDirection.LeftToRight, "rainbow", 4, "NightGlow · open source · MIT", "开源 · MIT 许可"),
    };

    /// <summary>Where the showcase drops its ripples (keyboard, rear ring, touchpad, corners).</summary>
    private static readonly (double X, double Y)[] DemoDrops =
        { (0.30, 0.50), (0.72, 0.46), (0.50, 0.12), (0.50, 0.89), (0.16, 0.66), (0.85, 0.60), (0.50, 0.55), (0.26, 0.13) };

    private DispatcherTimer? _demoTimer;
    private int _demoStep, _dropIndex;
    private DateTime _demoStepEnd, _nextDrop;
    private static bool _demoAutoStarted;

    private void Demo_Click(object sender, RoutedEventArgs e)
    {
        if (_demoTimer is null) StartDemo();
        else StopDemo();
    }

    private void StartDemo()
    {
        foreach (var chip in _chips.Where(c => c.IsAvailable)) chip.IsChecked = true;
        _demoStep = -1;
        _demoTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _demoTimer.Tick += DemoTick;
        DemoButtonText.Text = "停止演示";
        // "--nocaption" records clean footage (used for the README animations)
        DemoCaptionBox.Visibility = Environment.GetCommandLineArgs().Contains("--nocaption") ? Visibility.Collapsed : Visibility.Visible;
        NextDemoStep();
        _demoTimer.Start();
    }

    private void NextDemoStep()
    {
        _demoStep++;
        if (_demoStep >= DemoSteps.Length)
        {
            StopDemo();
            return;
        }
        var s = DemoSteps[_demoStep];
        _demoDriving = true;
        try
        {
            RainSwitch.IsOn = false;
            DirectionBox.SelectedIndex = Math.Max(0, Array.FindIndex(WaveDirections.All, d => d.Dir == s.Dir));
            PaletteGrid.SelectedItem = Palette.All.FirstOrDefault(p => p.Id == s.Palette) ?? Palette.All[0];
            EffectGrid.SelectedItem = EffectCatalog.Find(s.FxId);
        }
        finally { _demoDriving = false; }
        if (EffectGrid.SelectedItem is not null) EffectGrid.ScrollIntoView(EffectGrid.SelectedItem);
        DemoCaption.Text = s.Caption;
        DemoCaptionZh.Text = s.CaptionZh;
        _demoStepEnd = DateTime.Now.AddSeconds(s.Seconds);
        _nextDrop = DateTime.Now.AddSeconds(0.6);
        ScheduleApply();
    }

    private void DemoTick(object? sender, object e)
    {
        if (_demoStep < 0 || _demoStep >= DemoSteps.Length) return;
        var s = DemoSteps[_demoStep];
        if (s.Drops && DateTime.Now >= _nextDrop)
        {
            var (x, y) = DemoDrops[_dropIndex++ % DemoDrops.Length];
            App.Lighting.Ripples.Add(x, y);
            _nextDrop = DateTime.Now.AddSeconds(1.1);
        }
        if (DateTime.Now >= _demoStepEnd) NextDemoStep();
    }

    private bool _demoDriving;

    /// <summary>
    /// The showcase switches effects every few seconds, so any change the user makes (effect,
    /// option, region, color, slider) ends it first. <paramref name="demoControl"/>: the change
    /// comes from a control the showcase sets itself (effect, direction, palette, rain), which
    /// is ignored while it still shows the current step, in case the control reports it late.
    /// </summary>
    private void StopDemoOnUserChange(bool demoControl = false)
    {
        if (_demoTimer is null || _demoDriving) return;
        if (demoControl && _demoStep >= 0 && _demoStep < DemoSteps.Length && MatchesDemoStep(DemoSteps[_demoStep])) return;
        StopDemo();
    }

    private bool MatchesDemoStep(DemoStep s) =>
        _fx?.Id == s.FxId
        && WaveDirections.All[Math.Max(0, DirectionBox.SelectedIndex)].Dir == s.Dir
        && (PaletteGrid.SelectedItem as Palette)?.Id == s.Palette
        && !RainSwitch.IsOn;

    private void StopDemo()
    {
        if (_demoTimer is null) return;
        _demoTimer.Stop();
        _demoTimer = null;
        DemoButtonText.Text = "一键演示";
        DemoCaptionBox.Visibility = Visibility.Collapsed;
    }

    /// <summary>"NightGlow.exe --showcase" starts the showcase once, a moment after the page opens.</summary>
    internal static bool IsShowcase => Environment.GetCommandLineArgs().Contains("--showcase");

    private void MaybeAutoStartDemo()
    {
        if (_demoAutoStarted || !IsShowcase) return;
        _demoAutoStarted = true;
        var once = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        once.Tick += (_, _) => { once.Stop(); StartDemo(); };
        once.Start();
    }
}
