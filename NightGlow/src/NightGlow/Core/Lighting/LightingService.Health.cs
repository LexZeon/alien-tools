using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;

namespace NightGlow.Core.Lighting;

/// <summary>Lights that do not follow NightGlow right now, in words for the user.</summary>
public sealed record DeviceProblem(string Title, string Message);

/// <summary>
/// Keeps the connection to the controllers alive. A device that refuses data is opened again a few
/// times; if that does not help, or a built-in controller is gone, <see cref="Problem"/> tells the
/// user. NightGlow sends nothing while the computer goes to sleep and connects again afterwards.
/// Everything here runs on the UI thread.
/// </summary>
public sealed partial class LightingService
{
    /// <summary>Waits before opening a refusing device again. After the last one only a new event helps (replugged, wake-up, the user).</summary>
    private static readonly int[] RetrySeconds = { 0, 15, 60 };

    private readonly DispatcherQueue _ui = DispatcherQueue.GetForCurrentThread();
    private readonly WatchedBackend _watch;
    private readonly HashSet<int> _stuck = new();
    private readonly HashSet<string> _seen = new();   // "VID:PID" of every device found since the start
    private DispatcherQueueTimer? _reconnectTimer, _checkTimer;
    private int _retries;
    private long _lastStuck;
    private bool _suspended, _reconnecting;

    /// <summary>Set while lights cannot be controlled; null when everything answers.</summary>
    [ObservableProperty] private DeviceProblem? _problem;

    /// <summary>Raised after the devices were opened again (their objects are new).</summary>
    public event EventHandler? Reconnected;

    /// <summary>Built-in controllers found earlier on this computer that are not there now, with their regions.</summary>
    private List<KeyValuePair<string, List<string>>> Missing() => IsSimulated ? new()
        : _settings.BuiltInDevices.Where(k => Devices.All(d => d.IdText != k.Key)).ToList();

    /// <summary>Regions ("Ring") whose controller is not there now.</summary>
    public IReadOnlyCollection<string> MissingRegions => Missing().SelectMany(m => m.Value).Distinct().ToList();

    /// <summary>True if lights of this region or zone belong to a device that refuses data.</summary>
    public bool IsStuck(string target) => _stuck.Count > 0 && PointsFor(new[] { target }).Any(pt => _stuck.Contains(pt.Device.Index));

    private static bool IsBuiltIn(LightDevice d) => d.Api is LightApi.V4 or LightApi.V5;

    private List<string> RegionsOf(LightDevice dev) =>
        Layout.Points.Where(pt => pt.Device.Index == dev.Index).Select(pt => pt.Region.ToString()).Distinct().ToList();

    /// <summary>Remembers the built-in controllers, so NightGlow notices when one is gone.</summary>
    private void NoteDevices()
    {
        if (IsSimulated) return;
        bool changed = false;
        foreach (var dev in Devices)
        {
            _seen.Add(dev.IdText);
            if (!IsBuiltIn(dev) || RegionsOf(dev) is not { Count: > 0 } regions) continue;
            if (_settings.BuiltInDevices.TryGetValue(dev.IdText, out var known) && known.SequenceEqual(regions)) continue;
            _settings.BuiltInDevices[dev.IdText] = regions;
            changed = true;
        }
        if (changed) _settings.Save();
        // right after a start or a wake-up a controller may still be on its way
        CheckIn(_retries == 0 && Problem is null ? 8 : 3);
    }

    private void DeviceStuck(int index, int generation)
    {
        if (generation != _watch.Generation || Devices.FirstOrDefault(d => d.Index == index) is not { } dev) return;
        long now = Environment.TickCount64;
        if (now - _lastStuck > 5 * 60_000) _retries = 0; // the last time is long over
        _lastStuck = now;
        _stuck.Add(index);
        CrashLog.Note("lights", $"{dev.IdText} ({dev.Kind}) refuses data, reconnect {_retries} of {RetrySeconds.Length}");
        if (_retries > 0 || Problem is not null) UpdateProblem(); // opening it again did not help
        if (_retries < RetrySeconds.Length) ReconnectIn(RetrySeconds[_retries++]);
    }

    private static void Restart(ref DispatcherQueueTimer? timer, DispatcherQueue ui, double seconds, Action tick)
    {
        if (timer is null)
        {
            timer = ui.CreateTimer();
            timer.IsRepeating = false;
            timer.Tick += (_, _) => tick();
        }
        timer.Stop();
        timer.Interval = TimeSpan.FromSeconds(Math.Max(0.05, seconds));
        timer.Start();
    }

    private void ReconnectIn(double seconds) => Restart(ref _reconnectTimer, _ui, seconds, () => _ = ReconnectAsync(false));

    private void CheckIn(double seconds) => Restart(ref _checkTimer, _ui, seconds, UpdateProblem);

    /// <summary>
    /// Opens every device again and sends the current effects. <paramref name="fresh"/>: something
    /// changed (the user asked, a wake-up, a device came back), so all retries are available again.
    /// </summary>
    public async Task ReconnectAsync(bool fresh = true)
    {
        if (fresh) _retries = 0;
        if (_reconnecting || _suspended) return;
        _reconnecting = true;
        try
        {
            _reconnectTimer?.Stop();
            _engine.Stop();
            await RefreshAsync(reopen: true);
            await SendUnplacedBrightnessAsync();
            await ReconcileAsync();
        }
        catch (Exception ex) { CrashLog.Write("lights-reconnect", ex); }
        finally { _reconnecting = false; }
        Reconnected?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateProblem()
    {
        var stuck = Devices.Where(d => _stuck.Contains(d.Index)).ToList();
        var missing = Missing();
        if (stuck.Count == 0 && missing.Count == 0) { Problem = null; return; }

        var builtIn = stuck.Where(IsBuiltIn).SelectMany(RegionsOf).Concat(missing.SelectMany(m => m.Value)).Distinct()
            .Select(r => Enum.TryParse<RegionKind>(r, out var k) ? Regions.Name(k) : r).ToList();
        if (builtIn.Count > 0)
            Problem = new DeviceProblem(
                string.Join("、", builtIn) + (stuck.Any(IsBuiltIn) ? "没有响应" : "：Windows 找不到它们的灯光控制器"),
                "这些灯会停在旧颜色上，改灯效也没有用。先点“重新连接”；还不行就彻底关机一次：存好文件，按住 Shift 点“关机”，拔掉电源，长按电源键约 20 秒，再插上电源开机。");
        else
            Problem = new DeviceProblem(
                $"{string.Join("、", stuck.Select(d => $"“{d.Name}”"))}没有响应",
                "它的灯会停在旧颜色上。把它拔下来重新插上，NightGlow 会自动接着运行灯效。");
    }

    /// <summary>A HID device was plugged in or came back (<paramref name="path"/>: its device path).</summary>
    public void OnHidArrived(string path)
    {
        bool Matches(string id) => path.Contains($"vid_{id[..4]}&pid_{id[5..]}", StringComparison.OrdinalIgnoreCase);
        bool returned = _seen.Concat(_settings.BuiltInDevices.Keys).Distinct()
            .Any(id => Matches(id) && Devices.All(d => d.IdText != id || _stuck.Contains(d.Index)));
        if (!returned || _suspended) return;
        _retries = 0;
        ReconnectIn(2); // its other interfaces follow
    }

    /// <summary>The computer is about to sleep: nothing may be on its way to a controller when it loses power.</summary>
    public void OnSuspend()
    {
        _suspended = true;
        _reconnectTimer?.Stop();
        _checkTimer?.Stop();
        _engine.Stop();
        _softSig = "";
        _hw.StartNew(() => { }).Wait(500); // let a frame that is being sent finish
    }

    public void OnResume()
    {
        if (!_suspended) return;
        _suspended = false;
        _retries = 0;
        ReconnectIn(3); // the controllers need a moment after the wake-up
    }
}
