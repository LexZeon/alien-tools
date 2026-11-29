namespace NightGlow.Core.Lighting;

/// <summary>
/// Several backends behind one: the main one (Alienware core or MSI notebook keyboard) plus
/// extra USB devices that have their own managed driver (MSI GK30). Each call goes to the
/// backend that reported the device. Device numbers must not overlap, so extra backends number
/// their devices from their own base (<see cref="MsiGk30Backend.IndexBase"/>).
/// </summary>
public sealed class CompositeLightingBackend : ILightingBackend, ISoftwareStandIn
{
    private readonly ILightingBackend[] _backends;
    private readonly object _gate = new();
    private Dictionary<int, ILightingBackend> _owner = new();

    public CompositeLightingBackend(params ILightingBackend[] backends) => _backends = backends;

    public bool IsSimulated => _backends.All(b => b.IsSimulated);

    /// <summary>Devices of every backend. A failing extra backend is skipped; the first one's errors pass through.</summary>
    public IReadOnlyList<LightDevice> Open()
    {
        var all = new List<LightDevice>();
        var owner = new Dictionary<int, ILightingBackend>();
        for (int i = 0; i < _backends.Length; i++)
        {
            IReadOnlyList<LightDevice> list;
            try { list = _backends[i].Open(); }
            catch (Exception ex) when (i > 0) { CrashLog.Write("lights-open", ex); continue; }
            foreach (var d in list)
                if (owner.TryAdd(d.Index, _backends[i])) all.Add(d);
        }
        lock (_gate) _owner = owner;
        return all;
    }

    public void Close()
    {
        foreach (var b in _backends)
            try { b.Close(); } catch { /* close the others anyway */ }
    }

    private ILightingBackend? Of(int device)
    {
        lock (_gate) return _owner.GetValueOrDefault(device);
    }

    public bool SetColor(int device, ushort lightId, Rgb color) => Of(device)?.SetColor(device, lightId, color) ?? false;
    public bool SetColors(int device, IReadOnlyList<(ushort Id, Rgb Color)> items) => Of(device)?.SetColors(device, items) ?? false;
    public bool SetFrame(int device, IReadOnlyList<(ushort Id, Rgb Color)> items) => Of(device)?.SetFrame(device, items) ?? false;
    public bool SetAction(int device, ushort lightId, IReadOnlyList<LightAction> actions) => Of(device)?.SetAction(device, lightId, actions) ?? false;
    public bool SetHardwareEffect(int device, HardwareEffect effect, byte tempo, ColorMode mode, Rgb c1, Rgb c2) =>
        Of(device)?.SetHardwareEffect(device, effect, tempo, mode, c1, c2) ?? false;
    public bool SetBrightness(int device, byte brightness, bool includePower) => Of(device)?.SetBrightness(device, brightness, includePower) ?? false;
    public bool Update(int device) => Of(device)?.Update(device) ?? false;
    public bool SetLightName(int device, ushort lightId, string name, ushort flags) => Of(device)?.SetLightName(device, lightId, name, flags) ?? false;
    public bool RunStandIn(int device, EffectDefinition fx, EffectParameters p) => Of(device) is ISoftwareStandIn s && s.RunStandIn(device, fx, p);
}
