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
    [ObservableProperty] private string _effectName = "";   // what this area runs now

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
    private bool _bulk;   // several chips change at once: handled together afterwards

    /// <summary>What the next apply sends: fixed when the user makes the change, so a new selection cannot take it over.</summary>
    private sealed record Pending(EffectDefinition Fx, EffectParameters P, List<string> Keys, bool Resend, bool Demo);
    private Pending? _pending;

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
        LaptopView.ShowAllLights = true; // every area shows its own effect, selected or not
        LaptopView.RegionTapped += (_, kind) =>
        {
            var chip = _chips.First(c => c.Kind == kind);
            if (!chip.IsAvailable) return;
            bool ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            if (ctrl) chip.IsChecked = !chip.IsChecked;
            else SelectOnly(chip);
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
        LoadSelection();
        App.Lighting.AreasChanged += Lighting_AreasChanged;
        App.Lighting.PropertyChanged += Lighting_PropertyChanged;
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
        App.Lighting.AreasChanged -= Lighting_AreasChanged;
        App.Lighting.PropertyChanged -= Lighting_PropertyChanged;
    }

    // nobody sees the preview while NightGlow sits in the tray (the lights keep running)
    private void Window_TrayHiddenChanged(object? sender, bool hidden)
    {
        if (hidden) _previewTimer.Stop();
        else _previewTimer.Start();
    }

    private void ScheduleApply(bool resend = false)
    {
        if (_loading || _fx is null) return;
        _pending = new Pending(_fx, Params(), SelectedKeys, resend || _pending?.Resend == true, _demoTimer is not null);
        _applyTimer.Stop();
        _applyTimer.Start();
    }

    private void Lighting_AreasChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(UpdateEffectNames);

    private void Lighting_LayoutChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Refresh);

    /// <summary>"Applied" was too early if the lights turn out not to answer.</summary>
    private void Lighting_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LightingService.Problem)) return;
        if (StuckNames().Length > 0) ShowStuck();
        else if (ApplyStatus.Text == _stuckText) ApplyStatus.Text = "已重新连上，灯效恢复运行。";
        UpdateRegions();
    }

    private string _stuckText = "-";

    private void ShowStuck() => ApplyStatus.Text = _stuckText = $"{StuckNames()}没有响应，灯效没有生效；其他区域正常。";

    private string StuckNames() => string.Join("、", _chips.Where(c => App.Lighting.IsStuck(c.Key)).Select(c => c.Name));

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

    private void SelectAll_Click(object sender, RoutedEventArgs e) => SelectWhere(_ => true);

    private void SelectOnly(RegionChip chip) => SelectWhere(c => c == chip);

    private void SelectWhere(Func<RegionChip, bool> selected)
    {
        _bulk = true;
        foreach (var c in _chips) c.IsChecked = c.IsAvailable && selected(c);
        _bulk = false;
        Chip_CheckedChanged(this, EventArgs.Empty);
    }

    /// <summary>Selecting areas sends nothing: it shows what they run, and the next change goes to them.</summary>
    private void Chip_CheckedChanged(object? sender, EventArgs e)
    {
        if (_bulk) return;
        ShowSelection();
        if (_loading) return;
        StopDemoOnUserChange();
        App.Settings.SelectedRegions = _chips.Where(c => c.IsChecked).Select(c => c.Key).ToList();
        UpdateRegionNote();
        LoadSelection();
    }

    /// <summary>Shows the effect and options of the selected areas, if they all run the same.</summary>
    private void LoadSelection()
    {
        var areas = SelectedKeys.Select(App.Lighting.AreaOf).ToList();
        if (areas.Count == 0 || areas[0] is not { } a || areas.Any(x => x is null || !x.Same(a.Fx, a.P))) return;
        _loading = true;
        (_c1, _c2) = (a.P.Color1, a.P.Color2);
        UpdateSwatches();
        SpeedSlider.Value = a.P.Speed;
        BrightSlider.Value = Math.Clamp(Math.Round(a.P.Brightness / 2.55), 10, 100);
        DurationSlider.Value = a.P.Duration;
        DirectionBox.SelectedIndex = Math.Max(0, Array.FindIndex(WaveDirections.All, x => x.Dir == a.P.Direction));
        PaletteGrid.SelectedItem = Palette.All.FirstOrDefault(p => p.Id == a.P.PaletteId) ?? Palette.All[0];
        RainSwitch.IsOn = a.P.AutoRain;
        EffectGrid.SelectedItem = a.Fx;
        UpdateOptionRows();
        _loading = false;
    }

    private void UpdateEffectNames()
    {
        foreach (var chip in _chips)
            chip.EffectName = App.Lighting.AreaOf(chip.Key)?.Fx.Name ?? (chip.IsZone ? "跟随区域" : "未设置");
    }

    /// <summary>The lights of an area, as one region (a user zone counts as "other").</summary>
    private static LightRegion? AreaRegion(string key)
    {
        if (Enum.TryParse<RegionKind>(key, out var kind)) return App.Lighting.Layout.Get(kind);
        var r = new LightRegion { Kind = RegionKind.Other };
        r.Points.AddRange(App.Lighting.PointsFor(new[] { key }));
        return r.Points.Count > 0 ? r : null;
    }

    private void UpdateRegions()
    {
        var missing = App.Lighting.MissingRegions;
        foreach (var chip in _chips)
        {
            // an area can be selected whenever it has lights, whatever effect is shown right now
            var region = AreaRegion(chip.Key);
            chip.IsAvailable = region is not null;
            chip.Note = region is not null
                ? $"{region.Points.Count} 个灯 · {(_fx is null ? "" : LightingService.Supports(region, _fx).Note)}"
                : chip.IsZone ? "这个分区的灯现在都不在"
                : missing.Contains(chip.Key) ? "灯光控制器没有连上"
                : chip.Kind == RegionKind.Keyboard ? "没有找到键盘灯光" : "还没标定：到“灯光”页给灯区起名并分配区域";
        }
        UpdateEffectNames();
        ShowSelection();
        UpdateRegionNote();
    }

    private void UpdateRegionNote()
    {
        var gone = App.Lighting.MissingRegions;
        var missing = _chips.Where(c => c.Kind is { } k && !c.IsAvailable && App.Lighting.Layout.Get(k) is null && !gone.Contains(c.Key)).Select(c => c.Name).ToList();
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
        // every light shows its area's effect; lights without one show the effect being edited, if selected
        var edited = new AreaEffect(_fx, Params(), 0);
        var kinds = SelectedKinds.ToHashSet();
        var lights = SelectedZoneLights.ToHashSet();
        AreaEffect? Shown(LayoutPoint pt) => App.Lighting.EffectAt(pt)
            ?? (kinds.Contains(pt.Region) || lights.Contains(SpatialLayout.Key(pt.Device, pt.LightId)) ? edited : null);

        double now = EffectClock.Now;
        var ripple = App.Lighting.Layout.Points.Select(Shown).FirstOrDefault(a => a is { Fx.Interactive: true });
        var drops = ripple is not null
            ? App.Lighting.Ripples.Frame(now, SpatialEffects.RippleLife(ripple.P.Speed), ripple.P.AutoRain, SpatialEffects.RainEvery(ripple.P.Speed))
            : Array.Empty<RippleField.Drop>();
        var palettes = new Dictionary<string, Palette>();

        LaptopView.Render(pt =>
        {
            if (Shown(pt) is not { } a) return null;
            if (a.Fx.Id == EffectCatalog.ZoneColorsId) return (App.Lighting.ZoneColor(pt) ?? Rgb.Black).Scale(a.P.Brightness / 255.0);
            if (!palettes.TryGetValue(a.Id, out var pal)) palettes[a.Id] = pal = a.P.GetPalette(a.Fx);
            // a keyboard without key map gets one color for all keys in software effects:
            // sample it where the engine does, at the keyboard center
            var q = pt.IsWholeDevice && a.Fx.Kind != EffectKind.Hardware ? Center(pt) : pt;
            return PreviewRenderer.ColorAt(a.Fx, a.P, pal, now, q, drops);
        }, drops, ripple?.P.GetPalette(ripple.Fx), now, ripple?.P.Speed ?? 5);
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
        ScheduleApply(resend: true);
        _applyTimer.Stop();
        await ApplyNowAsync();
    }

    /// <summary>Clicking the effect already shown puts it on the selected areas too.</summary>
    private void EffectGrid_ItemClick(object sender, ItemClickEventArgs e)
    {
        bool underway = _applyTimer.IsEnabled && _pending?.Fx == _fx; // just selected by this same click
        if (ReferenceEquals(e.ClickedItem, _fx) && !underway) ScheduleApply(resend: true);
    }

    private async Task ApplyNowAsync()
    {
        if (_pending is not { } todo) return;
        _pending = null;
        var (fx, p, keys, resend, demo) = todo;
        if (demo)
        {
            if (_demoTimer is not null) await App.Lighting.ApplyToAllAsync(fx, p);
            return;
        }
        if (fx.Id == EffectCatalog.ZoneColorsId && App.Lighting.Zones.Count == 0)
        {
            ApplyStatus.Text = "还没有分区：先点「框选灯光」框住一些灯，再点「用选中的灯新建分区」。";
            return;
        }
        if (keys.Count == 0) { ApplyStatus.Text = "请先选择至少一个区域。"; return; }
        var usable = keys.Where(k => AreaRegion(k) is { } r && LightingService.Supports(r, fx).Ok).ToList();
        string NamesOf(IEnumerable<string> ks) => string.Join("、", _chips.Where(c => ks.Contains(c.Key)).Select(c => c.Name));
        if (usable.Count == 0) { ApplyStatus.Text = $"{NamesOf(keys)}不支持“{fx.Name}”。"; return; }
        // controls can report a loaded value late: nothing to do if the areas already run exactly this
        if (!resend && usable.All(k => App.Lighting.AreaOf(k)?.Same(fx, p) == true)) return;
        await App.Lighting.ApplyAsync(fx, p, usable, resend);
        App.Settings.EffectId = fx.Id;
        App.Settings.Save();
        _loading = true;
        ModeButtons.SelectedIndex = (int)App.Lighting.Mode; // applying returns to normal mode
        _loading = false;
        var skipped = keys.Except(usable).ToList();
        if (usable.Any(App.Lighting.IsStuck))
        {
            ShowStuck();
            return;
        }
        ApplyStatus.Text = (App.Lighting.IsSimulated
            ? $"演示模式：“{fx.Name}”→ {NamesOf(usable)}（没有发送到硬件）。"
            : $"已应用“{fx.Name}”→ {NamesOf(usable)}，其他区域不变。" + (fx.Kind == EffectKind.Software
                ? (App.Settings.CloseToTray ? "关闭窗口后 NightGlow 在托盘里继续运行灯效。" : "退出 NightGlow 后灯光停在最后一帧。")
                : ""))
              + (skipped.Count > 0 ? $" {NamesOf(skipped)}不支持这个灯效，没有改。" : "");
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
            : _fx?.Interactive == true ? "点击任意位置放出波纹 · 区域在右侧选择" : "点击选中一个区域 · Ctrl 点击多选";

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

    private async void NewZone_Click(object sender, RoutedEventArgs e)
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
        // show the zone right away, in its own color; everything else stays as it is
        await ShowZoneColorAsync(zone);
        SelectWhere(c => c.Zone == zone);
        ApplyStatus.Text = $"已新建「{zone.Name}」（{zone.Lights.Count} 个灯），现在只选中了它：点一个灯效就只改它，或在“我的分区”里换颜色。";
    }

    /// <summary>The zone in its own color (the "zone colors" effect, on this zone only).</summary>
    private Task ShowZoneColorAsync(CustomZone zone) =>
        App.Lighting.ApplyAsync(EffectCatalog.Find(EffectCatalog.ZoneColorsId)!, Params(), new[] { LightingService.ZonePrefix + zone.Id });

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

    /// <summary>After a zone changed: save, refresh the lists and bring the lights in line.</summary>
    private async Task ZoneEditedAsync()
    {
        App.Lighting.ZonesEdited();
        RebuildZones();
        await App.Lighting.ReconcileAsync();
    }

    private void ZoneColor_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        var start = Rgb.TryParse(row.Zone.Color, out var c0) ? c0 : Rgb.White;
        var picker = new ColorPicker { IsAlphaEnabled = false, ColorSpectrumShape = ColorSpectrumShape.Ring, Color = start.ToColor() };
        var flyout = new Flyout { Content = picker };
        flyout.Closed += async (_, _) =>
        {
            var c = Rgb.FromColor(picker.Color);
            if (c == start) return;
            StopDemoOnUserChange();
            row.Zone.Color = c.ToHex();
            await ZoneEditedAsync();
            await ShowZoneColorAsync(row.Zone); // picking a color means: this zone in this color
        };
        flyout.ShowAt((FrameworkElement)sender);
    }

    private void ZoneName_LostFocus(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        var name = (sender as TextBox)?.Text.Trim() ?? "";
        if (name.Length == 0 || name == row.Zone.Name) { row.Name = row.Zone.Name; return; }
        row.Zone.Name = name;
        _ = ZoneEditedAsync();
    }

    private async void ZoneFollow_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        await App.Lighting.ClearAreaAsync(LightingService.ZonePrefix + row.Zone.Id);
        ApplyStatus.Text = $"「{row.Zone.Name}」跟随它所在的区域。";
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
        _ = ZoneEditedAsync();
    }

    private void ZoneAdd_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        if (_picked.Count == 0) { ApplyStatus.Text = "先用「框选灯光」选中要加入这个分区的灯。"; return; }
        row.Zone.Lights = row.Zone.Lights.Union(_picked).ToList();
        _picked.Clear();
        ShowPicked();
        _ = ZoneEditedAsync();
    }

    private void ZoneDelete_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        App.Lighting.DeleteZone(row.Zone);
        RebuildZones();
        ApplyStatus.Text = $"已删除「{row.Zone.Name}」。";
        _ = App.Lighting.ReconcileAsync();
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
        // the showcase plays on every light; the areas get their own effects back afterwards
        _beforeDemo = App.Lighting.SnapshotAreas();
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
        if (_beforeDemo is { } before) { _beforeDemo = null; _ = App.Lighting.SetAreasAsync(before); }
    }

    private IReadOnlyDictionary<string, AreaEffect>? _beforeDemo;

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
