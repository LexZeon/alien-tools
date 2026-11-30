namespace NightGlow.Core.Lighting;

/// <summary>
/// Effects computed by NightGlow. Runs a frame loop on a background task and pushes colors
/// through the lighting service's exclusive hardware queue. Every light has its own effect, so
/// several effects run at once. Frames are dropped if the hardware is slower than the frame
/// rate, so the queue never grows. Colors come from <see cref="PreviewRenderer"/> with the
/// shared <see cref="EffectClock"/>, so the hardware matches the on-screen preview.
/// </summary>
internal sealed class EffectEngine
{
    private const int FrameMs = 25;              // ~40 fps; a per-key keyboard needs ~7 HID reports per frame
    // whole-keyboard hardware calls are heavier: LightDevice.WholeFrameMs (100 ms = 10/s by default)

    /// <summary>One light and the effect it shows.</summary>
    public readonly record struct Slot(LayoutPoint Point, EffectDefinition Fx, EffectParameters P, Palette Pal);

    private readonly LightingService _svc;
    private CancellationTokenSource? _cts;

    public EffectEngine(LightingService svc) => _svc = svc;

    public bool IsRunning => _cts is not null;

    public void Start(IReadOnlyList<Slot> slots)
    {
        Stop();
        var cts = new CancellationTokenSource();
        _cts = cts;
        _ = Task.Run(() => LoopAsync(slots.ToList(), cts.Token));
    }

    public void Stop()
    {
        var cts = Interlocked.Exchange(ref _cts, null);
        cts?.Cancel();
    }

    private async Task LoopAsync(List<Slot> slots, CancellationToken ct)
    {
        var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(FrameMs));
        var lastWhole = new Dictionary<int, (double At, Rgb Color)>();
        var byDevice = slots.GroupBy(s => s.Point.Device.Index).ToList();
        // ripples are shared: the first interactive effect sets their speed and rain
        EffectParameters? ripple = slots.Where(s => s.Fx.Interactive).Select(s => s.P).FirstOrDefault();
        Task? inFlight = null;

        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                double now = EffectClock.Now;
                // drops are consumed every tick (even dropped frames) so auto-rain keeps its rhythm
                var drops = ripple is not null
                    ? _svc.Ripples.Frame(now, SpatialEffects.RippleLife(ripple.Speed), ripple.AutoRain, SpatialEffects.RainEvery(ripple.Speed))
                    : Array.Empty<RippleField.Drop>();
                if (inFlight is { IsCompleted: false }) continue; // drop frame

                var frame = new List<(int Dev, List<(ushort, Rgb)>? Lights, Rgb? Whole)>();
                foreach (var group in byDevice)
                {
                    List<(ushort, Rgb)>? lights = null;
                    foreach (var s in group)
                    {
                        // software effects, or a hardware effect drawn by NightGlow
                        if (PreviewRenderer.ColorAt(s.Fx, s.P, s.Pal, now, s.Point, drops) is not { } c) continue;
                        if (s.Point.IsWholeDevice)
                        {
                            if (lastWhole.TryGetValue(group.Key, out var last) &&
                                ((now - last.At) * 1000 < s.Point.Device.WholeFrameMs || last.Color == c))
                                continue;
                            lastWhole[group.Key] = (now, c);
                            frame.Add((group.Key, null, c));
                        }
                        else (lights ??= new()).Add((s.Point.LightId, c));
                    }
                    if (lights is not null) frame.Add((group.Key, lights, null));
                }

                if (frame.Count == 0) continue;
                inFlight = _svc.Run(b =>
                {
                    foreach (var (dev, lights, whole) in frame)
                    {
                        if (ct.IsCancellationRequested) return;
                        if (lights is not null) b.SetColors(dev, lights);
                        else if (whole is { } w) b.SetHardwareEffect(dev, HardwareEffect.Static, 5, ColorMode.One, w, w);
                    }
                });
            }
        }
        catch (OperationCanceledException) { }
        finally { timer.Dispose(); }
    }
}
