namespace NightGlow.Core.Lighting;

/// <summary>
/// Passes every call on and notes which devices refuse data. A controller can hang while Windows
/// still lists it as working: every report then fails at once and its lights keep an old color.
/// Such a device is reported once (<see cref="Stuck"/>) and gets nothing more until the next
/// <see cref="Open"/>. All members except the event are called on the hardware thread.
/// </summary>
internal sealed class WatchedBackend : ILightingBackend, ISoftwareStandIn
{
    // a frame or two may get lost (USB reset, sleep); this many in a row over this time is a stuck device
    private const int StuckWrites = 3;
    private const int StuckMs = 1000;

    private sealed class Health
    {
        public required string Id;
        public int Fails;
        public long Since;
        public bool Stuck;
    }

    private readonly ILightingBackend _inner;
    private readonly Dictionary<int, Health> _watched = new();

    public WatchedBackend(ILightingBackend inner) => _inner = inner;

    /// <summary>A device stopped taking data: its number and the <see cref="Generation"/> it belongs to.</summary>
    public event Action<int, int>? Stuck;

    /// <summary>Counts the calls of <see cref="Open"/>: device numbers are only valid within one generation.</summary>
    public int Generation { get; private set; }

    public bool IsSimulated => _inner.IsSimulated;

    public IReadOnlyList<LightDevice> Open()
    {
        var list = _inner.Open();
        Generation++;
        _watched.Clear();
        foreach (var d in list)
            if (ReportsFailures(d.Api)) _watched[d.Index] = new Health { Id = d.IdText };
        return list;
    }

    /// <summary>The SDK returns false for successful color writes of API v2/v3, so those cannot be judged.</summary>
    private static bool ReportsFailures(LightApi api) =>
        api is LightApi.V4 or LightApi.V5 or LightApi.V6 or LightApi.V7 or LightApi.V8 or LightApi.Msi or LightApi.MsiGk30;

    public void Close() => _inner.Close();

    private bool IsStuck(int device)
    {
        if (!_watched.TryGetValue(device, out var h)) return false;
#if DEBUG
        if (!h.Stuck && FaultId == h.Id && Environment.TickCount64 < FaultUntil) { Note(device, ok: false, proof: false); return true; }
#endif
        return h.Stuck;
    }

#if DEBUG
    // "--test-fault=0D62:2ABE,30": writes to this device fail for the first 30 seconds (debug builds only)
    private static readonly string[] Fault =
        Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--test-fault="))?["--test-fault=".Length..].Split(',') ?? new[] { "", "0" };
    private static readonly string FaultId = Fault[0];
    private static readonly long FaultUntil = Environment.TickCount64 + 1000L * int.Parse(Fault[1]);
#endif

    /// <summary>
    /// Counts failures in a row. <paramref name="proof"/>: success means the device really took
    /// data (some calls only stage a color, or report success with nothing left to send).
    /// </summary>
    private bool Note(int device, bool ok, bool proof)
    {
        if (!_watched.TryGetValue(device, out var h)) return ok;
        if (ok)
        {
            if (proof) h.Fails = 0;
            return true;
        }
        long now = Environment.TickCount64;
        if (h.Fails++ == 0) h.Since = now;
        if (h.Fails >= StuckWrites && now - h.Since >= StuckMs) Report(device, h);
        return false;
    }

    private void Report(int device, Health h)
    {
        if (h.Stuck) return;
        h.Stuck = true;
        Stuck?.Invoke(device, Generation);
    }

    /// <summary>After a one-off change (no frames follow that would show it): one refused write is enough.</summary>
    public void CheckNow(int device)
    {
        if (_watched.TryGetValue(device, out var h) && h.Fails > 0) Report(device, h);
    }

    public bool SetColor(int device, ushort lightId, Rgb color) =>
        !IsStuck(device) && Note(device, _inner.SetColor(device, lightId, color), proof: false);

    public bool SetColors(int device, IReadOnlyList<(ushort Id, Rgb Color)> items) =>
        !IsStuck(device) && Note(device, _inner.SetColors(device, items), proof: items.Count > 0);

    public bool SetAction(int device, ushort lightId, IReadOnlyList<LightAction> actions) =>
        !IsStuck(device) && Note(device, _inner.SetAction(device, lightId, actions), proof: false);

    public bool SetHardwareEffect(int device, HardwareEffect effect, byte tempo, ColorMode mode, Rgb c1, Rgb c2) =>
        !IsStuck(device) && Note(device, _inner.SetHardwareEffect(device, effect, tempo, mode, c1, c2), proof: false);

    public bool SetBrightness(int device, byte brightness, bool includePower) =>
        !IsStuck(device) && _inner.SetBrightness(device, brightness, includePower);

    public bool Update(int device) =>
        !IsStuck(device) && Note(device, _inner.Update(device), proof: false);

    public bool SetLightName(int device, ushort lightId, string name, ushort flags) =>
        _inner.SetLightName(device, lightId, name, flags); // stored on the PC, not in the device

    public bool RunStandIn(int device, EffectDefinition fx, EffectParameters p) =>
        !IsStuck(device) && _inner is ISoftwareStandIn s && Note(device, s.RunStandIn(device, fx, p), proof: true);
}
