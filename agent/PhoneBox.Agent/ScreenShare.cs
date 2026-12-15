using System.Runtime.InteropServices;
#if WINDOWS
using System.Drawing;
using System.Drawing.Imaging;
#endif

namespace PhoneBox.Agent;

/// <summary>
/// Fork: the phone as a real monitor below the main one.
///
/// With the Virtual Display Driver installed (monitor-setup.bat), Windows has one more monitor, as big as the phone's
/// screen. The agent keeps it centred under the main monitor, and Windows' own cursor walks onto it - only through the
/// middle part of the bottom edge (pointer.json "zone"). Two ways it shows on the phone:
///  - a window on it (dragged down, Telegram, a browser…): the phone shows that monitor (GET /api/stream/screen, JPEG
///    frames), and the mouse and keyboard work there as on any monitor;
///  - nothing on it: the phone shows its panel, the cursor is drawn over it, and clicks and the wheel go to the panel.
/// Without the driver, the older way (PointerShare.cs: the cursor parked and its moves sent to the phone) stays.
/// </summary>
public sealed partial class PointerShare
{
    internal sealed record VmInfo(string Device, int L, int T, int W, int H)
    {
        public int R => L + W;
        public int B => T + H;
        public bool Contains(int x, int y) => x >= L && x < R && y >= T && y < B;
    }

    internal volatile VmInfo? Vm;

    // a short log of what the cursor did around the phone's monitor (fork-pointer.log in the settings folder), for
    // finding out where it went; written by the monitor thread, never from the hooks themselves
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _trace = new();
    private void Trace(string what) { if (_trace.Count < 500) _trace.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff ") + what); }
    private void FlushTrace()
    {
        if (_trace.IsEmpty) return;
        var lines = new List<string>();
        while (_trace.TryDequeue(out var l)) lines.Add(l);
        try
        {
            var file = Path.Combine(AppPaths.ConfigDir, "fork-pointer.log");
            if (File.Exists(file) && new FileInfo(file).Length > 200_000)
            {
                var keep = File.ReadAllLines(file);
                File.WriteAllLines(file, keep.Skip(keep.Length / 2));
            }
            File.AppendAllLines(file, lines);
        }
        catch { }
    }
    private volatile bool _screenMode;
    internal bool ScreenMode => _screenMode;

    /// <summary>The screen state for a phone that just connected.</summary>
    private void SendScreenState(Target t)
    {
        var vm = Vm;
        Post(t, "screen", vm is not null && _screenMode ? $"{{\"on\":true,\"w\":{vm.W},\"h\":{vm.H}}}" : "{\"on\":false}");
    }

    public static void MapScreen(WebApplication app)
    {
        // 4-byte big-endian length + a JPEG of the phone's monitor, as often as it changes (up to ~15 a second); a zero
        // length every 2 s while nothing changes keeps the connection open
        app.MapGet("/api/stream/screen", async (HttpContext ctx, PointerShare share, IHostApplicationLifetime life) =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, life.ApplicationStopping);
            var ct = linked.Token;
            ctx.Response.ContentType = "application/octet-stream";
            ctx.Response.Headers["X-Accel-Buffering"] = "no";
            ctx.Response.Headers.CacheControl = "no-store";
            var body = ctx.Response.Body;
            var len = new byte[4];
            long lastHash = 0, lastSent = 0;
#if WINDOWS
            using var grabber = new Grabber();
#endif
            try
            {
                await body.WriteAsync(new byte[4], ct); // an empty frame at once: the phone knows it is connected
                await body.FlushAsync(ct);
                while (!ct.IsCancellationRequested)
                {
                    var started = Environment.TickCount64;
                    byte[]? jpg = null;
                    var vm = share.Vm;
#if WINDOWS
                    if (vm is not null && share.ScreenMode)
                        jpg = grabber.Grab(vm, ref lastHash, force: started - lastSent > 2000);
#endif
                    if (jpg is not null || started - lastSent > 2000)
                    {
                        var n = jpg?.Length ?? 0;
                        len[0] = (byte)(n >> 24); len[1] = (byte)(n >> 16); len[2] = (byte)(n >> 8); len[3] = (byte)n;
                        await body.WriteAsync(len, ct);
                        if (jpg is not null) await body.WriteAsync(jpg, ct);
                        await body.FlushAsync(ct);
                        lastSent = started;
                    }
                    var spent = Environment.TickCount64 - started;
                    await Task.Delay((int)Math.Max(10, (vm is not null && share.ScreenMode ? 66 : 400) - spent), ct);
                }
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
        });
    }

#if WINDOWS
    /// <summary>Copies the phone's monitor and makes a JPEG of it, when it changed.</summary>
    private sealed class Grabber : IDisposable
    {
        private Bitmap? _bmp;
        private static readonly ImageCodecInfo Jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        private static readonly EncoderParameters Quality = new(1) { Param = { [0] = new EncoderParameter(Encoder.Quality, 80L) } };

        public byte[]? Grab(VmInfo vm, ref long lastHash, bool force)
        {
            var old = SetThreadDpiAwarenessContext(-4);
            try
            {
                if (_bmp is null || _bmp.Width != vm.W || _bmp.Height != vm.H)
                {
                    _bmp?.Dispose();
                    _bmp = new Bitmap(vm.W, vm.H, PixelFormat.Format24bppRgb);
                }
                using (var g = Graphics.FromImage(_bmp))
                    g.CopyFromScreen(vm.L, vm.T, 0, 0, new Size(vm.W, vm.H), CopyPixelOperation.SourceCopy);
                var hash = Hash(_bmp);
                if (!force && hash == lastHash) return null;
                lastHash = hash;
                using var ms = new MemoryStream(256 * 1024);
                _bmp.Save(ms, Jpeg, Quality);
                return ms.ToArray();
            }
            catch { return null; }
            finally { SetThreadDpiAwarenessContext(old); }
        }

        /// <summary>A sample of the picture (every 4th row, every 8th pixel): enough to tell that something moved.</summary>
        private static long Hash(Bitmap b)
        {
            var data = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                ulong h = 1469598103934665603UL;
                var rowBytes = b.Width * 3 - 4;
                for (var y = 0; y < b.Height; y += 4)
                {
                    var row = data.Scan0 + y * data.Stride;
                    for (var x = 0; x < rowBytes; x += 24)
                    {
                        h ^= (uint)Marshal.ReadInt32(row, x);
                        h *= 1099511628211UL;
                    }
                }
                return (long)h;
            }
            finally { b.UnlockBits(data); }
        }

        public void Dispose() => _bmp?.Dispose();
    }

    // ------------------------------------------------------------------ the monitor: find it, place it, watch it

    private void ScreenLoop(CancellationToken ct)
    {
        SetThreadDpiAwarenessContext(-4);
        string? placedFor = null;
        var tries = 0;
        string? lastDiag = null;
        long phoneSeen = Environment.TickCount64, powerChanged = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // the phone's monitor exists only while the phone's panel is connected (pointer.json "monitorWithPhone"):
                // with the phone off or unplugged, the cursor and new windows cannot wander onto an invisible screen
                var now = Environment.TickCount64;
                if (_target is not null) phoneSeen = now;
                var want = !_settings.MonitorWithPhone || now - phoneSeen < 15000;
                if (now - powerChanged > 4000 && FindVdd() is { } vdd && vdd.Attached != want)
                {
                    powerChanged = now;
                    var r = want ? AttachVdd(vdd.Name, _primaryAny ?? FindMonitors().Primary) : DetachVdd(vdd.Name);
                    Trace($"phone monitor {(want ? "switched ON (phone connected)" : "switched OFF (no phone)")}: {r}");
                    log.LogInformation("phone monitor {State}: {Result}", want ? "on" : "off", r);
                    placedFor = null;
                    ct.WaitHandle.WaitOne(1500);
                    continue;
                }
                var (vm, primary) = FindMonitors();
                if (primary is not null) _primaryAny = primary;
                if (vm is not null && primary is { } p)
                {
                    // centred under the main monitor (once per size: the user may still move it by hand afterwards)
                    int x = p.L + (p.W - vm.W) / 2, y = p.B;
                    var key = $"{vm.Device}:{vm.W}x{vm.H}";
                    if (placedFor != key) { placedFor = key; tries = 0; }
                    if ((vm.L != x || vm.T != y) && tries < 3)
                    {
                        tries++;
                        _placeResult = Place(vm.Device, x, y);
                        log.LogInformation("phone monitor: placing under the main one at {X},{Y}: {Result}", x, y, _placeResult);
                        Thread.Sleep(1500);
                        continue;
                    }
                    _primary = p;
                }
                Vm = vm;
                var on = vm is not null && HasWindowOn(vm);
                // where Windows' cursor is, each time it changes monitor (or sits on none)
                if (GetCursorPos(out var cp))
                {
                    var on2 = _allMonitors.FirstOrDefault(mm => mm.Contains(cp.X, cp.Y))?.Device ?? "NO MONITOR";
                    if (on2 != _cursorOn) { _cursorOn = on2; Trace($"cursor now on {on2} at {cp.X},{cp.Y} (hook thinks in-phone {_inVm})"); }
                }
                FlushTrace();
                // what was seen, for checking from the settings folder (written only when it changes)
                var diag = System.Text.Json.JsonSerializer.Serialize(new { vm, primary = _primary, monitors = _allMonitors, screen = on, window = on ? _onWindow : null, place = _placeResult, phone = _target is { } pt ? $"{pt.W}x{pt.H}" : null });
                if (diag != lastDiag)
                {
                    lastDiag = diag;
                    try { File.WriteAllText(Path.Combine(AppPaths.ConfigDir, "fork-screen.json"), diag); } catch { }
                }
                if (on != _screenMode)
                {
                    _screenMode = on;
                    log.LogInformation("phone monitor: {State}", on ? "a window is on it, showing it" : "empty, panel");
                    Trace(on ? $"screen ON because of [{_onWindow}]" : "screen off (no window)");
                    Broadcast("screen", on ? $"{{\"on\":true,\"w\":{vm!.W},\"h\":{vm.H}}}" : "{\"on\":false}");
                }
            }
            catch (Exception ex) { log.LogDebug(ex, "phone monitor check failed"); }
            ct.WaitHandle.WaitOne(500);
        }
        // the agent is stopping: no phone's monitor without it
        try { if (_settings.MonitorWithPhone && FindVdd() is { Attached: true } v) DetachVdd(v.Name); } catch { }
    }

    private volatile VmInfo? _primary, _primaryAny;

    /// <summary>The Virtual Display Driver's display, attached to the desktop or not.</summary>
    private static (string Name, bool Attached)? FindVdd()
    {
        var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
        for (uint i = 0; EnumDisplayDevicesW(null, i, ref dd, 0); i++, dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() })
        {
            var name = dd.DeviceString ?? "";
            if (name.Contains("Virtual Display", StringComparison.OrdinalIgnoreCase) || name.Contains("IddSample", StringComparison.OrdinalIgnoreCase)
                || name.Contains("MttVDD", StringComparison.OrdinalIgnoreCase))
                return (dd.DeviceName, (dd.StateFlags & 1) != 0);
        }
        return null;
    }

    private int AttachVdd(string device, VmInfo? primary)
    {
        int w = 2340, h = 1080;
        var mode = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
        if (EnumDisplaySettingsExW(device, -2 /* ENUM_REGISTRY_SETTINGS */, ref mode, 0) && mode.dmPelsWidth > 0 && mode.dmPelsHeight > 0)
        { w = mode.dmPelsWidth; h = mode.dmPelsHeight; }
        else mode = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
        mode.dmFields = 0x20 | 0x80000 | 0x100000; // DM_POSITION | DM_PELSWIDTH | DM_PELSHEIGHT
        mode.dmPelsWidth = w;
        mode.dmPelsHeight = h;
        mode.dmPositionX = primary is { } p ? p.L + (p.W - w) / 2 : 0;
        mode.dmPositionY = primary?.B ?? 1440;
        var r = ChangeDisplaySettingsExW(device, ref mode, 0, 0x1 | 0x10000000, 0);
        var apply = ChangeDisplaySettingsExW(null, 0, 0, 0, 0);
        return r != 0 ? r : apply;
    }

    private static int DetachVdd(string device)
    {
        var mode = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>(), dmFields = 0x20 | 0x80000 | 0x100000 };
        var r = ChangeDisplaySettingsExW(device, ref mode, 0, 0x1 | 0x10000000, 0);
        var apply = ChangeDisplaySettingsExW(null, 0, 0, 0, 0);
        return r != 0 ? r : apply;
    }
    private int? _placeResult;

    private static List<VmInfo> _allMonitors = [];

    private static (VmInfo? Vm, VmInfo? Primary) FindMonitors()
    {
        VmInfo? vm = null, primary = null;
        var all = new List<VmInfo>();
        var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
        for (uint i = 0; EnumDisplayDevicesW(null, i, ref dd, 0); i++, dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() })
        {
            if ((dd.StateFlags & 1) == 0) continue; // attached to the desktop
            var mode = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
            if (!EnumDisplaySettingsExW(dd.DeviceName, -1, ref mode, 0)) continue;
            var info = new VmInfo(dd.DeviceName, mode.dmPositionX, mode.dmPositionY, mode.dmPelsWidth, mode.dmPelsHeight);
            all.Add(info);
            if ((dd.StateFlags & 4) != 0) primary = info;
            var name = dd.DeviceString ?? "";
            if (name.Contains("Virtual Display", StringComparison.OrdinalIgnoreCase) || name.Contains("IddSample", StringComparison.OrdinalIgnoreCase)
                || name.Contains("MttVDD", StringComparison.OrdinalIgnoreCase))
                vm = info;
        }
        _allMonitors = all;
        return (vm, primary);
    }

    private static int Place(string device, int x, int y)
    {
        // the monitor's own current mode, with only the position changed
        var mode = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
        if (!EnumDisplaySettingsExW(device, -1, ref mode, 0)) return -100;
        mode.dmFields = 0x20; // DM_POSITION
        mode.dmPositionX = x;
        mode.dmPositionY = y;
        // CDS_UPDATEREGISTRY | CDS_NORESET, then apply all
        var r = ChangeDisplaySettingsExW(device, ref mode, 0, 0x1 | 0x10000000, 0);
        var apply = ChangeDisplaySettingsExW(null, 0, 0, 0, 0);
        return r != 0 ? r : apply;
    }

    private string? _onWindow, _cursorOn;

    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "PhoneBoxPointerShield", "#32768", "tooltips_class32",
        "NotifyIconOverflowWindow", "TaskListThumbnailWnd", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow",
        "TopLevelWindowForOverflowXamlIsland", "Xaml_WindowedPopupClass", "ForegroundStaging", "MultitaskingViewFrame",
        "CEF-OSC-WIDGET", "NVOpenGLPbuffer", "SysShadow", "IME", "MSCTFIME UI",
    };

    private bool HasWindowOn(VmInfo vm)
    {
        var found = false;
        EnumWindows((hwnd, _) =>
        {
            if (hwnd == _shield || !IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
            if (DwmGetWindowAttribute(hwnd, 14 /* DWMWA_CLOAKED */, out int cloaked, 4) == 0 && cloaked != 0) return true;
            var ex = GetWindowLongW(hwnd, -20);
            if ((ex & 0x80) != 0) return true; // tool windows
            if ((ex & 0x20) != 0 && (ex & 0x80000) != 0) return true; // click-through overlays (game / chat overlays)
            var cls = new System.Text.StringBuilder(64);
            GetClassNameW(hwnd, cls, cls.Capacity);
            if (IgnoredClasses.Contains(cls.ToString())) return true;
            if (!GetWindowRect(hwnd, out var r)) return true;
            int ix = Math.Max(0, Math.Min(r.Right, vm.R) - Math.Max(r.Left, vm.L)), iy = Math.Max(0, Math.Min(r.Bottom, vm.B) - Math.Max(r.Top, vm.T));
            long inside = (long)ix * iy, area = (long)Math.Max(1, r.Right - r.Left) * Math.Max(1, r.Bottom - r.Top);
            if (r.Right - r.Left < 160 || r.Bottom - r.Top < 120) return true; // popups, not windows
            if (inside * 2 >= area || inside * 4 >= (long)vm.W * vm.H)
            {
                var title = new System.Text.StringBuilder(120);
                GetWindowTextW(hwnd, title, title.Capacity);
                _onWindow = $"{cls} \"{title}\" {r.Left},{r.Top} {r.Right - r.Left}x{r.Bottom - r.Top}";
                found = true;
                return false;
            }
            return true;
        }, 0);
        return found;
    }

    // ------------------------------------------------------------------ the hook's side

    private bool _inVm, _blockedLogged;
    private POINT _vmLast, _outside;
    private bool _haveOutside;

    /// <summary>Phone pixels for a point on the phone's monitor: stretched over the panel, or fitted like the picture.</summary>
    private (int X, int Y) ToPhone(VmInfo vm, Target t, int x, int y)
    {
        double fx = (x - vm.L) / (double)vm.W, fy = (y - vm.T) / (double)vm.H;
        if (!_screenMode) return ((int)(fx * (t.W - 1)), (int)(fy * (t.H - 1)));
        var s = Math.Min(t.W / (double)vm.W, t.H / (double)vm.H);
        double ox = (t.W - vm.W * s) / 2, oy = (t.H - vm.H * s) / 2;
        return ((int)(ox + (x - vm.L) * s), (int)(oy + (y - vm.T) * s));
    }

    private static bool OnOtherMonitor(VmInfo vm, POINT p) => _allMonitors.Any(m => m.Device != vm.Device && m.Contains(p.X, p.Y));

    private bool InZone(int x)
    {
        if (_primary is not { } p) return true;
        var seg = p.W * _settings.Zone;
        double start = p.L + (p.W - seg) / 2;
        return x >= start && x <= start + seg;
    }

    private void LeaveVm(VmInfo vm, int x, Target? t)
    {
        _inVm = false;
        var p = _primary;
        SetCursorPos(Math.Clamp(x, p?.L ?? vm.L, (p?.R ?? vm.R) - 1), vm.T - 2);
        if (t is not null) Post(t, "out", "{}");
    }

    /// <summary>The mouse with the phone's monitor present. Null: not handled here (the caller passes it on).</summary>
    private nint? VmMouse(int msg, MSLLHOOKSTRUCT m, bool injected)
    {
        var vm = Vm;
        if (vm is null) { _inVm = false; return null; }
        var t = _target;
        if (msg == 0x0200)
        {
            var p = m.pt;
            var toIn = vm.Contains(p.X, p.Y);
            if (!_inVm)
            {
                if (!toIn) { if (OnOtherMonitor(vm, p)) { _outside = p; _haveOutside = true; } return null; }
                // already on the phone's monitor (the hook lost track of it): take it up again, no questions
                if (t is not null && GetCursorPos(out var now) && vm.Contains(now.X, now.Y))
                {
                    _inVm = true;
                    Trace($"resync: cursor was already on the phone at {now.X},{now.Y}");
                    var (rx, ry) = ToPhone(vm, t, p.X, p.Y);
                    var rs = _settings.CursorSize.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                    Post(t, "in", $"{{\"x\":{rx},\"y\":{ry},\"s\":{rs}}}");
                    return null;
                }
                // in through the middle of the bottom edge only (when the phone's monitor is under the main one), with a
                // phone there, and not locked from the tray; otherwise the cursor stays where it was
                var below = _primary is { } pr && vm.T == pr.B;
                if (t is null || Paused || (below && !InZone(p.X)))
                {
                    if (!_blockedLogged) { _blockedLogged = true; Trace($"entry blocked at {p.X},{p.Y} (phone {(t is null ? "absent" : "ok")}, paused {Paused}, below {below})"); }
                    if (_haveOutside) SetCursorPos(_outside.X, _outside.Y);
                    else if (_primary is { } pm) SetCursorPos(Math.Clamp(p.X, pm.L, pm.R - 1), Math.Clamp(p.Y, pm.T, pm.B - 1));
                    return 1;
                }
                _inVm = true;
                _blockedLogged = false;
                _vmLast = p;
                Trace($"in at {p.X},{p.Y} (screen {_screenMode})");
                var (x0, y0) = ToPhone(vm, t, p.X, p.Y);
                var size = _settings.CursorSize.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                Post(t, "in", $"{{\"x\":{x0},\"y\":{y0},\"s\":{size}}}");
                return null;
            }
            if (t is null || Paused) { LeaveVm(vm, p.X, t); return 1; }
            if (!toIn)
            {
                if (!OnOtherMonitor(vm, p))
                {
                    // past an outer edge of the phone's monitor, where there is no monitor: Windows keeps the cursor on
                    // the edge, so it is still on the phone
                    var (ex2, ey2) = ToPhone(vm, t, Math.Clamp(p.X, vm.L, vm.R - 1), Math.Clamp(p.Y, vm.T, vm.B - 1));
                    Post(t, "m", $"{{\"x\":{ex2},\"y\":{ey2}}}");
                    return null;
                }
                // out of the phone's monitor onto another one (up onto the main monitor), natively
                _inVm = false;
                Trace($"out to {p.X},{p.Y}");
                Post(t, "out", "{}");
                return null;
            }
            // Windows moves the cursor itself (no scaling: moving it by hand here fought with Windows' own placement
            // across monitors of different scale); only its spot goes to the phone
            _vmLast = p;
            var (px, py) = ToPhone(vm, t, p.X, p.Y);
            Post(t, "m", $"{{\"x\":{px},\"y\":{py}}}");
            return null;
        }
        if (!_inVm || t is null) return null;
        if (_screenMode || injected) return null; // a window is there: Windows' own clicks
        // the panel: its taps, the wheel turns its pages
        switch (msg)
        {
            case 0x0201: Post(t, "b", "{\"b\":0,\"d\":1}"); return 1;
            case 0x0202: Post(t, "b", "{\"b\":0,\"d\":0}"); return 1;
            case 0x0204: Post(t, "b", "{\"b\":1,\"d\":1}"); return 1;
            case 0x0205: Post(t, "b", "{\"b\":1,\"d\":0}"); return 1;
            case 0x020A: Post(t, "w", $"{{\"v\":{(short)(m.mouseData >> 16)}}}"); return 1;
            default: return 1;
        }
    }

    /// <summary>Left / Right turn the panel's pages while the cursor is on an empty phone monitor.</summary>
    private bool VmArrow(int vk, bool down)
    {
        if (!_inVm || _screenMode || Vm is null || _target is not { } t || vk is not (0x25 or 0x27)) return false;
        if (down) Post(t, "k", $"{{\"vk\":{vk},\"ch\":\"\"}}");
        return true;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields;
        public int dmPositionX, dmPositionY;
        public int dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevicesW(string? device, uint index, ref DISPLAY_DEVICE dd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettingsExW(string device, int mode, ref DEVMODE dm, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsExW(string device, ref DEVMODE dm, nint hwnd, uint flags, nint param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsExW(string? device, nint dm, nint hwnd, uint flags, nint param);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, nint lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out RECT r);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(nint hwnd, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint hwnd, System.Text.StringBuilder cls, int max);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, System.Text.StringBuilder text, int max);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attr, out int value, int size);
#endif
}
