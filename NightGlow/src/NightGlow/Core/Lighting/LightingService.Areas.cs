namespace NightGlow.Core.Lighting;

/// <summary>The effect an area (a region or a user zone) runs. A higher <see cref="Seq"/> was applied later.</summary>
public sealed record AreaEffect(EffectDefinition Fx, EffectParameters P, long Seq)
{
    /// <summary>Same effect and parameters, whenever applied.</summary>
    public string Id { get; } = $"{Fx.Id}|{P}";

    public bool Same(EffectDefinition fx, EffectParameters p) => Fx.Id == fx.Id && P == p;

    /// <summary>One unmoving color per light.</summary>
    public bool IsStatic => Fx.Kind == EffectKind.Off || Fx.Id == EffectCatalog.ZoneColorsId || Fx.KeyboardEffect == HardwareEffect.Static;
}

/// <summary>
/// Several effects at the same time: every region ("Keyboard", "Ring", ...) and every user zone
/// ("zone:id") keeps its own effect. A light follows the last zone that contains it and has an
/// effect, otherwise its region. Each device then runs its lights the simplest way that shows
/// them all: the controller's own effect, static colors, or frames computed by NightGlow (also
/// for hardware effects when a device has to show several things at once).
/// </summary>
public sealed partial class LightingService
{
    private readonly Dictionary<string, AreaEffect> _areas = new();
    private Dictionary<string, AreaEffect?>? _effectAt;         // light key -> effect; UI thread only
    private readonly Dictionary<int, string> _applied = new();  // device -> what was last sent to it
    private string _softSig = "";
    private long _seq;
    private int _version;

    /// <summary>Raised after an area's effect changed.</summary>
    public event EventHandler? AreasChanged;

    /// <summary>The effect set for a region or zone; null when it has none (a zone then follows its region).</summary>
    public AreaEffect? AreaOf(string target) => _areas.GetValueOrDefault(target);

    /// <summary>The effect a light shows.</summary>
    public AreaEffect? EffectAt(LayoutPoint pt)
    {
        _effectAt ??= new Dictionary<string, AreaEffect?>();
        var key = SpatialLayout.Key(pt.Device, pt.LightId);
        if (_effectAt.TryGetValue(key, out var known)) return known;
        AreaEffect? a = null;
        for (int i = _settings.CustomZones.Count - 1; i >= 0 && a is null; i--)
        {
            var z = _settings.CustomZones[i];
            if (_areas.TryGetValue(ZonePrefix + z.Id, out var own) && z.Lights.Contains(key)) a = own;
        }
        a ??= _areas.GetValueOrDefault(pt.Region.ToString());
        return _effectAt[key] = a;
    }

    /// <summary>
    /// Runs an effect on the given regions and zones; all others keep theirs. Returns the lighting
    /// mode to normal. <paramref name="resend"/>: send it again even if nothing changed.
    /// </summary>
    public Task ApplyAsync(EffectDefinition fx, EffectParameters p, IReadOnlyCollection<string> targets, bool resend = false)
    {
        var a = new AreaEffect(fx, p, ++_seq);
        foreach (var t in targets) _areas[t] = a;
        return AreasEditedAsync(resend ? PointsFor(targets).Select(pt => pt.Device.Index).ToHashSet() : null);
    }

    /// <summary>One effect everywhere; zones follow their region again (quick actions on the home page).</summary>
    public Task ApplyToAllAsync(EffectDefinition fx, EffectParameters p)
    {
        _areas.Clear();
        var a = new AreaEffect(fx, p, ++_seq);
        // regions whose controller is gone right now get it when the controller is back
        foreach (var r in Layout.Regions.Select(r => r.Kind.ToString()).Union(MissingRegions)) _areas[r] = a;
        return AreasEditedAsync(Layout.Points.Select(pt => pt.Device.Index).ToHashSet());
    }

    /// <summary>The area gets no effect of its own any more: a zone follows its region again.</summary>
    public Task ClearAreaAsync(string target)
    {
        _areas.Remove(target);
        return AreasEditedAsync(null);
    }

    /// <summary>The effects of all areas, to bring back later with <see cref="SetAreasAsync"/>.</summary>
    public IReadOnlyDictionary<string, AreaEffect> SnapshotAreas() => new Dictionary<string, AreaEffect>(_areas);

    public Task SetAreasAsync(IReadOnlyDictionary<string, AreaEffect> areas)
    {
        _areas.Clear();
        foreach (var (target, a) in areas) _areas[target] = a;
        return AreasEditedAsync(null);
    }

    private async Task AreasEditedAsync(ISet<int>? resend)
    {
        _effectAt = null;
        _suspended = false; // someone is using the computer
        _settings.LastMode = (int)LightingMode.Normal;
        SaveAreas();
        if (Mode != LightingMode.Normal)
        {
            // dimmed or off: the areas that were not changed come back too
            Mode = LightingMode.Normal;
            await SendUnplacedBrightnessAsync();
        }
        await ReconcileAsync(resend);
        AreasChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---- sending ----

    private sealed record Plan(LightDevice Dev, bool Software, string Signature, Action<ILightingBackend> Send, List<EffectEngine.Slot> Slots);

    /// <summary>
    /// Brings the lights in line with the areas' effects. Devices whose lights did not change are
    /// left alone, so changing the ring does not disturb the keyboard.
    /// </summary>
    public async Task ReconcileAsync(ISet<int>? resend = null)
    {
        int version = ++_version;
        _effectAt = null;
        UpdateActiveName();
        var plans = BuildPlans(Mode);
        foreach (var gone in _applied.Keys.Except(plans.Select(p => p.Dev.Index)).ToList()) _applied.Remove(gone);

        var work = new List<Action<ILightingBackend>>();
        foreach (var plan in plans)
        {
            bool same = _applied.TryGetValue(plan.Dev.Index, out var sent) && sent == plan.Signature;
            if (same && resend?.Contains(plan.Dev.Index) != true) continue;
            _applied[plan.Dev.Index] = plan.Signature;
            work.Add(b =>
            {
                plan.Send(b);
                if (!plan.Software) _watch.CheckNow(plan.Dev.Index);
            });
        }

        var slots = plans.Where(p => p.Software).SelectMany(p => p.Slots).ToList();
        var sig = string.Join(';', slots.Select(s => $"{s.Point.Device.Index}/{s.Point.LightId}@{s.Point.X:F3},{s.Point.Y:F3}:{s.Fx.Id}|{s.P}"));
        bool restart = sig != _softSig || (slots.Count > 0 && !_engine.IsRunning);
        _softSig = sig;
        if (restart) _engine.Stop();
        await Task.WhenAll(work.Select(w => Run(w)));
        if (version != _version) return; // a newer change is already taking over
        if (restart && slots.Count > 0 && !_suspended) _engine.Start(slots);
    }

    private static readonly AreaEffect AllOff = new(EffectCatalog.Find("off")!, new EffectParameters(Rgb.Black, Rgb.Black, 5, 0), 0);

    /// <summary>An area's effect as the lighting mode shows it.</summary>
    private static AreaEffect? InMode(AreaEffect? a, LightingMode mode) => mode switch
    {
        LightingMode.Off => AllOff,
        LightingMode.Dim when a is { Fx.Kind: not EffectKind.Off, P.Brightness: > 8 } =>
            new AreaEffect(a.Fx, a.P with { Brightness = (byte)Math.Max(8, a.P.Brightness * DimPercent / 100) }, a.Seq),
        _ => a,
    };

    private List<Plan> BuildPlans(LightingMode mode)
    {
        var plans = new List<Plan>();
        foreach (var group in Layout.Points.GroupBy(pt => pt.Device.Index))
        {
            var all = group.ToList();
            var lights = new List<(LayoutPoint Pt, AreaEffect A)>();
            foreach (var pt in all)
                if (InMode(EffectAt(pt), mode) is { } a) lights.Add((pt, a));
            if (lights.Count > 0) plans.Add(PlanFor(all[0].Device, all, lights));
        }
        return plans;
    }

    private Plan PlanFor(LightDevice dev, List<LayoutPoint> all, List<(LayoutPoint Pt, AreaEffect A)> lights)
    {
        bool allStatic = lights.All(l => l.A.IsStatic);
        int kinds = lights.Select(l => l.A.Id).Distinct().Count();

        if (!dev.AcceptsFrames && !allStatic && kinds > 1)
        {
            // one moving effect at a time on this device: the one applied last takes all of it
            var latest = lights.MaxBy(l => l.A.Seq).A;
            lights = all.Select(pt => (pt, latest)).ToList();
            kinds = 1;
        }
        bool partial = lights.Count < all.Count;
        bool anySoftware = lights.Any(l => l.A.Fx.Kind == EffectKind.Software);

        if (!dev.AcceptsFrames && anySoftware)
        {
            var a = lights[0].A;
            return new Plan(dev, false, "standin:" + a.Id, b =>
            {
                SetDeviceBrightness(b, dev, a.P.Brightness);
                (b as ISoftwareStandIn)?.RunStandIn(dev.Index, a.Fx, a.P);
            }, new());
        }

        // firmware effects cover the whole keyboard; per-light controllers share one brightness
        bool mixedBrightness = lights.Where(l => l.A.Fx.Kind != EffectKind.Off).Select(l => l.A.P.Brightness).Distinct().Count() > 1;
        bool software = dev.AcceptsFrames && (anySoftware
            || (!allStatic && (dev.HasHardwareEffects ? kinds > 1 || partial : kinds > 1 && mixedBrightness && dev.Api != LightApi.V4)));
        if (software)
            return new Plan(dev, true, "software", b =>
            {
                SetDeviceBrightness(b, dev, 255);
                // per-key keyboards: leave the firmware effect, so per-key colors show
                if (UsesPerKey(dev, all)) b.SetHardwareEffect(dev.Index, HardwareEffect.Off, 5, ColorMode.One, Rgb.Black, Rgb.Black);
            }, lights.Select(l => SlotFor(l.Pt, l.A)).ToList());

        var signature = "hardware:" + string.Join(';', lights.Select(l =>
            $"{l.Pt.LightId}={l.A.Id}" + (l.A.Fx.Id == EffectCatalog.ZoneColorsId ? ZoneColor(l.Pt)?.ToHex() : "")));
        if (allStatic && (kinds > 1 || lights[0].A.Fx.Id == EffectCatalog.ZoneColorsId || (partial && dev.HasHardwareEffects)))
        {
            byte bright = lights.Where(l => l.A.Fx.Kind != EffectKind.Off).Select(l => l.A.P.Brightness).DefaultIfEmpty((byte)255).Max();
            var (level, scale) = BrightnessOf(dev, bright);
            var colors = lights.Select(l => (l.Pt, Color: StaticColor(l.Pt, l.A).Scale(bright == 0 ? 0 : scale * l.A.P.Brightness / bright))).ToList();
            return new Plan(dev, false, signature, b =>
            {
                SetDeviceBrightness(b, dev, level);
                ApplyColors(b, dev, colors);
            }, new());
        }
        return new Plan(dev, false, signature, b => SendHardware(b, dev, lights), new());
    }

    /// <summary>Hardware effects, one or (on per-light controllers) several.</summary>
    private void SendHardware(ILightingBackend b, LightDevice dev, List<(LayoutPoint Pt, AreaEffect A)> lights)
    {
        var groups = lights.GroupBy(l => l.A.Id).Select(g => (A: g.First().A, Pts: g.Select(l => l.Pt).ToList())).ToList();
        if (groups.Count == 1)
        {
            var (a, pts) = groups[0];
            if (a.Fx.Kind == EffectKind.Off) { ApplyColor(b, dev, pts, Rgb.Black); return; }
            var (level, scale) = BrightnessOf(dev, a.P.Brightness);
            SetDeviceBrightness(b, dev, level);
            ApplyHardware(b, dev, pts, a.Fx, a.P.For(a.Fx), scale);
            return;
        }
        if (groups.FirstOrDefault(g => g.A.Fx.Kind != EffectKind.Off).A is { } lit) SetDeviceBrightness(b, dev, BrightnessOf(dev, lit.P.Brightness).Level);
        foreach (var (a, pts) in groups)
        {
            double scale = BrightnessOf(dev, a.P.Brightness).Scale;
            if (a.IsStatic)
                foreach (var pt in pts) b.SetAction(dev.Index, pt.LightId, new[] { new LightAction(LightActionType.Color, 0, 0, StaticColor(pt, a).Scale(scale)) });
            else
                QueueZoneActions(b, dev, pts, a.Fx, a.P.For(a.Fx), scale);
        }
        b.Update(dev.Index);
    }

    private Rgb StaticColor(LayoutPoint pt, AreaEffect a) =>
        a.Fx.Kind == EffectKind.Off ? Rgb.Black
        : a.Fx.Id == EffectCatalog.ZoneColorsId ? ZoneColor(pt) ?? Rgb.Black
        : a.P.For(a.Fx).Color1;

    /// <summary>A light for the effect engine. Zone colors are resolved here: the engine runs on its own thread.</summary>
    private EffectEngine.Slot SlotFor(LayoutPoint pt, AreaEffect a)
    {
        if (a.Fx.Id == EffectCatalog.ZoneColorsId)
            return new EffectEngine.Slot(pt, EffectCatalog.Find("static")!, a.P with { Color1 = ZoneColor(pt) ?? Rgb.Black }, Palette.All[0]);
        return new EffectEngine.Slot(pt, a.Fx, a.P.For(a.Fx), a.P.GetPalette(a.Fx));
    }

    private void UpdateActiveName()
    {
        var names = Layout.Points.Select(EffectAt).Where(a => a is not null).Select(a => a!.Fx.Name).Distinct().ToList();
        ActiveEffectName = names.Count switch
        {
            0 => "未设置",
            <= 2 => string.Join(" + ", names),
            _ => $"{names.Count} 种灯效",
        };
    }

    /// <summary>Forget what was sent, so the next change sends everything again (rescan, light identification).</summary>
    private void ForgetSent()
    {
        _applied.Clear();
        _softSig = "";
    }

    /// <summary>Stops the software effects (lights keep the last frame) and forgets them for the next launch.</summary>
    public void StopSoftwareEffect()
    {
        _engine.Stop();
        var soft = BuildPlans(LightingMode.Normal).Where(p => p.Software).Select(p => p.Dev.Index).ToHashSet();
        if (soft.Count > 0)
        {
            foreach (var target in _areas.Keys.ToList())
                if (PointsFor(new[] { target }).Any(pt => soft.Contains(pt.Device.Index))) _areas.Remove(target);
            SaveAreas();
        }
        _effectAt = null;
        ForgetSent();
        UpdateActiveName();
        AreasChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---- saving ----

    private void SaveAreas()
    {
        _settings.LastEffect = null; // replaced by AreaEffects
        _settings.AreaEffects = _areas.ToDictionary(kv => kv.Key, kv => new SavedEffect
        {
            EffectId = kv.Value.Fx.Id,
            Color1 = kv.Value.P.Color1.ToHex(),
            Color2 = kv.Value.P.Color2.ToHex(),
            Speed = kv.Value.P.Speed,
            Brightness = kv.Value.P.Brightness,
            Direction = kv.Value.P.Direction.ToString(),
            Palette = kv.Value.P.PaletteId,
            AutoRain = kv.Value.P.AutoRain,
            Duration = kv.Value.P.Duration,
        });
        _settings.Save();
    }

    private void LoadAreas()
    {
        // settings of 0.1.2 and older: one effect and its regions
        if (_settings.AreaEffects.Count == 0 && _settings.LastEffect is { } old)
            foreach (var region in old.Regions) _settings.AreaEffects[region] = old;
        foreach (var (target, s) in _settings.AreaEffects)
        {
            if (EffectCatalog.Find(s.EffectId) is not { } fx) continue;
            var p = new EffectParameters(
                Rgb.TryParse(s.Color1, out var c1) ? c1 : Rgb.White,
                Rgb.TryParse(s.Color2, out var c2) ? c2 : Rgb.White,
                Math.Clamp(s.Speed, 1, 10), (byte)Math.Clamp(s.Brightness, 0, 255))
            {
                Direction = Enum.TryParse<WaveDirection>(s.Direction, out var d) ? d : WaveDirection.LeftToRight,
                PaletteId = s.Palette,
                AutoRain = s.AutoRain,
                Duration = Math.Clamp(s.Duration, 1, 10),
            };
            _areas[target] = new AreaEffect(fx, p, ++_seq);
        }
    }

    /// <summary>
    /// Starts the effects that were running when NightGlow last exited, in the same lighting mode.
    /// If none of them is computed by NightGlow, the controllers still show them and nothing is
    /// sent. Off is always sent: controllers may light up again on a cold start.
    /// </summary>
    public async Task<bool> RestoreAsync()
    {
        _effectAt = null;
        Mode = (LightingMode)Math.Clamp(_settings.LastMode, 0, 2);
        var plans = BuildPlans(Mode);
        if (Mode != LightingMode.Off && !plans.Any(p => p.Software))
        {
            foreach (var p in plans) _applied[p.Dev.Index] = p.Signature;
            UpdateActiveName();
            return false;
        }
        await SendUnplacedBrightnessAsync();
        await ReconcileAsync();
        return true;
    }
}
