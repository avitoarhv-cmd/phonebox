using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Channels;

namespace PhoneBox.Agent;

/// <summary>
/// Fork addition: the computer's mouse (and keyboard) walk over to the phone, as if it were one more monitor.
///
/// Moving the cursor against the configured edge of the desktop "captures" it: Windows' cursor stays parked near that
/// edge, and every movement, click, wheel turn and key press is swallowed by low-level hooks and sent to the phone's
/// panel over GET /api/stream/pointer (server-sent events on the existing USB tunnel). The phone draws its own cursor
/// and turns clicks into taps inside the panel. Moving back across the same edge on the phone releases the cursor.
///
/// Settings: %APPDATA%\PhoneBox\pointer.json (written with the defaults on first start):
///   enabled  - true/false
///   edge     - "right" | "left" | "top" | "bottom": the side of the desktop where the phone sits
///   speed    - cursor speed on the phone (phone pixels per desktop pixel)
///   keys     - "arrows": only Left / Right go to the phone (to turn its pages), everything else stays on the computer;
///              "all": typing goes to the phone while the cursor is there; "none": the keyboard always stays on the computer
/// The tray menu's "keep the cursor on the computer" pauses it (for games).
///
/// Costs nothing while no phone is connected (the hooks pass everything straight on) and nothing on Linux / macOS.
/// </summary>
public sealed partial class PointerShare(ILogger<PointerShare> log) : BackgroundService
{
    public sealed class Settings
    {
        public bool Enabled { get; set; } = true;
        public string Edge { get; set; } = "right";
        public double Speed { get; set; } = 2.4;
        public string Keys { get; set; } = "arrows";
        /// <summary>Size of the phone's cursor: 1 = about the size of a desktop cursor on that screen.</summary>
        public double CursorSize { get; set; } = 1.0;
        /// <summary>The phone's monitor (ScreenShare.cs) only while the phone's panel is connected.</summary>
        public bool MonitorWithPhone { get; set; } = true;
        /// <summary>How much of the edge leads to the phone, centred: 1 = all of it, 0.33 = the middle third.</summary>
        public double Zone { get; set; } = 0.33;
    }

    internal static readonly string SettingsPath = Path.Combine(AppPaths.ConfigDir, "pointer.json");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>The cursor stays on the computer (tray menu).</summary>
    public static volatile bool Paused;

    private volatile Settings _settings = new();
    private FileSystemWatcher? _watcher;

    /// <summary>The phone that receives the cursor: its panel's size in pixels and the queue of events for it.</summary>
    private sealed class Target(int w, int h)
    {
        public readonly int W = w, H = h;
        public readonly Channel<string> Out = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    }

    private volatile Target? _target;
    private readonly object _targetGate = new();

    internal static Settings Load()
    {
        try
        {
            Settings settings = new();
            if (File.Exists(SettingsPath))
                settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath), Json) ?? new Settings();
            settings.Speed = Math.Clamp(settings.Speed, 0.2, 10);
            settings.CursorSize = Math.Clamp(settings.CursorSize, 0.3, 4);
            settings.Zone = Math.Clamp(settings.Zone, 0.05, 1);
            settings.Keys = settings.Keys is "all" or "none" ? settings.Keys : "arrows";
            // written back so a setting added in a newer build shows up in the file too
            var text = JsonSerializer.Serialize(settings, Json);
            Directory.CreateDirectory(AppPaths.ConfigDir);
            if (!File.Exists(SettingsPath) || File.ReadAllText(SettingsPath) != text) File.WriteAllText(SettingsPath, text);
            return settings;
        }
        catch { /* defaults */ }
        return new Settings();
    }

    /// <summary>GET /api/stream/pointer?w=&amp;h= — the phone's end. One phone at a time: a new connection replaces the old.</summary>
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/stream/pointer", async (HttpContext ctx, PointerShare share, IHostApplicationLifetime life) =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, life.ApplicationStopping);
            var ct = linked.Token;
            int.TryParse(ctx.Request.Query["w"], out var w);
            int.TryParse(ctx.Request.Query["h"], out var h);
            if (w < 50 || h < 50 || w > 20000 || h > 20000) return Results.BadRequest();
            ctx.Response.ContentType = "text/event-stream";
            ctx.Response.Headers["X-Accel-Buffering"] = "no";
            var target = share.Attach(w, h);
            try
            {
                await ctx.Response.WriteAsync("event: hello\ndata: {}\n\n", ct);
                share.SendScreenState(target);
                await ctx.Response.Body.FlushAsync(ct);
                var reader = target.Out.Reader;
                while (!ct.IsCancellationRequested)
                {
                    using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    wait.CancelAfter(TimeSpan.FromSeconds(5));
                    bool ready;
                    try { ready = await reader.WaitToReadAsync(wait.Token); }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested) { ready = true; }
                    if (!ready) break; // replaced by a newer connection
                    var sb = new System.Text.StringBuilder();
                    string? pendingMove = null;
                    while (reader.TryRead(out var e))
                    {
                        // consecutive moves: only the last one matters
                        if (e.StartsWith("event: m\n", StringComparison.Ordinal)) { pendingMove = e; continue; }
                        if (pendingMove is not null) { sb.Append(pendingMove); pendingMove = null; }
                        sb.Append(e);
                    }
                    if (pendingMove is not null) sb.Append(pendingMove);
                    if (sb.Length == 0) sb.Append("event: ping\ndata: {}\n\n");
                    await ctx.Response.WriteAsync(sb.ToString(), ct);
                    await ctx.Response.Body.FlushAsync(ct);
                }
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            finally { share.Detach(target); }
            return Results.Empty;
        });
    }

    private Target Attach(int w, int h)
    {
        var t = new Target(w, h);
        lock (_targetGate)
        {
            _target?.Out.Writer.TryComplete();
            _target = t;
        }
        log.LogInformation("pointer share: phone attached ({W}x{H})", w, h);
        Trace($"phone attached {w}x{h}");
        return t;
    }

    private void Detach(Target t)
    {
        lock (_targetGate)
        {
            if (_target == t) _target = null;
        }
        t.Out.Writer.TryComplete();
        log.LogInformation("pointer share: phone detached");
        Trace("phone detached");
    }

    private static void Post(Target t, string evt, string data) => t.Out.Writer.TryWrite($"event: {evt}\ndata: {data}\n\n");

    /// <summary>An event for the connected phone, if any (the panel's live reload, see ForkPanel.cs).</summary>
    internal void Broadcast(string evt, string data = "{}") { if (_target is { } t) Post(t, evt, data); }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        StartPanelOverrides(stoppingToken);
#if WINDOWS
        EnsureAutostartOnce();
#endif
        _settings = Load();
        // edits to pointer.json apply at once (speed, size, edge, keyboard); turning it off or on takes a restart
        try
        {
            _watcher = new FileSystemWatcher(AppPaths.ConfigDir, "pointer.json") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size };
            _watcher.Changed += (_, _) =>
            {
                Thread.Sleep(150); // let the editor finish writing
                var fresh = Load();
                fresh.Enabled = _settings.Enabled;
                _settings = fresh;
                log.LogInformation("pointer share: settings reloaded (speed {Speed}, cursor {Size})", fresh.Speed, fresh.CursorSize);
            };
            _watcher.EnableRaisingEvents = true;
            stoppingToken.Register(() => _watcher.Dispose());
        }
        catch (Exception ex) { log.LogDebug(ex, "pointer share: no settings watcher"); }
        if (!_settings.Enabled) { log.LogInformation("pointer share: off in {Path}", SettingsPath); return Task.CompletedTask; }
#if WINDOWS
        var thread = new Thread(() => HookLoop(stoppingToken)) { IsBackground = true, Name = "pointer-share-hooks" };
        thread.Start();
        new Thread(() => ScreenLoop(stoppingToken)) { IsBackground = true, Name = "phone-monitor" }.Start();
        stoppingToken.Register(() => { if (_hookThreadId != 0) PostThreadMessageW(_hookThreadId, 0x0012 /* WM_QUIT */, 0, 0); });
        log.LogInformation("pointer share: on, phone at the {Edge} edge", _settings.Edge);
#endif
        return Task.CompletedTask;
    }

#if WINDOWS
    // ---------------------------------------------------------------- Windows: low-level hooks

    private volatile uint _hookThreadId;
    private nint _mouseHook, _keyHook;
    private HookProc? _mouseProc, _keyProc; // kept alive: the hooks call into these delegates

    // hook-thread state
    private bool _captured, _rearm;
    private Target? _active;
    private double _px, _py;
    private POINT _park;
    private int _lastSentX = -1, _lastSentY = -1;
    private bool _ctrl, _alt, _shift, _lButtonDown;

    private void HookLoop(CancellationToken ct)
    {
        _hookThreadId = GetCurrentThreadId();
        // hook coordinates are always physical pixels: make this thread's GetSystemMetrics / SetCursorPos speak the same
        // (per-monitor aware v2), or a desktop scaled to 125 % would never reach its "edge"
        try { SetThreadDpiAwarenessContext(-4); } catch (EntryPointNotFoundException) { }
        _mouseProc = MouseHook;
        _keyProc = KeyHook;
        var module = GetModuleHandleW(null);
        _mouseHook = SetWindowsHookExW(14 /* WH_MOUSE_LL */, _mouseProc, module, 0);
        _keyHook = SetWindowsHookExW(13 /* WH_KEYBOARD_LL */, _keyProc, module, 0);
        if (_mouseHook == 0) { log.LogWarning("pointer share: mouse hook failed ({Err})", Marshal.GetLastWin32Error()); return; }
        try
        {
            while (!ct.IsCancellationRequested && GetMessageW(out var msg, 0, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }
        finally
        {
            if (_captured) Release(null);
            if (_mouseHook != 0) UnhookWindowsHookEx(_mouseHook);
            if (_keyHook != 0) UnhookWindowsHookEx(_keyHook);
        }
    }

    private (int L, int T, int R, int B) Desktop()
    {
        int x = GetSystemMetrics(76), y = GetSystemMetrics(77), w = GetSystemMetrics(78), h = GetSystemMetrics(79);
        return (x, y, x + w, y + h);
    }

    private bool Horizontal => _settings.Edge is "top" or "bottom";

    /// <summary>The part of the edge that leads to the phone: <see cref="Settings.Zone"/> of its length, centred.</summary>
    private (double Start, double Len) Segment((int L, int T, int R, int B) d)
    {
        double from = Horizontal ? d.L : d.T, len = Horizontal ? d.R - d.L : d.B - d.T;
        var seg = len * _settings.Zone;
        return (from + (len - seg) / 2, Math.Max(1, seg));
    }

    private bool AtEdge(POINT p, (int L, int T, int R, int B) d)
    {
        var onEdge = _settings.Edge switch
        {
            "left" => p.X <= d.L,
            "top" => p.Y <= d.T,
            "bottom" => p.Y >= d.B - 1,
            _ => p.X >= d.R - 1,
        };
        if (!onEdge) return false;
        var (start, len) = Segment(d);
        double along = Horizontal ? p.X : p.Y;
        return along >= start && along <= start + len;
    }

    private void Enter(POINT p, Target t)
    {
        var d = Desktop();
        var (start, len) = Segment(d);
        double f = Math.Clamp(((Horizontal ? p.X : p.Y) - start) / len, 0, 1);
        const int inset = 150;
        switch (_settings.Edge)
        {
            case "left": _px = t.W - 1; _py = f * (t.H - 1); _park = new POINT(d.L + inset, Math.Clamp(p.Y, d.T + inset, d.B - inset)); break;
            case "top": _py = t.H - 1; _px = f * (t.W - 1); _park = new POINT(Math.Clamp(p.X, d.L + inset, d.R - inset), d.T + inset); break;
            case "bottom": _py = 0; _px = f * (t.W - 1); _park = new POINT(Math.Clamp(p.X, d.L + inset, d.R - inset), d.B - inset); break;
            default: _px = 0; _py = f * (t.H - 1); _park = new POINT(d.R - inset, Math.Clamp(p.Y, d.T + inset, d.B - inset)); break;
        }
        _captured = true;
        _active = t;
        _ctrl = _alt = _shift = false;
        // the parked cursor sits on an invisible window of ours: nothing under it lights up, and it is not drawn
        ShowShield(_park);
        SetCursorPos(_park.X, _park.Y);
        _lastSentX = (int)_px; _lastSentY = (int)_py;
        var size = _settings.CursorSize.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        Post(t, "in", $"{{\"x\":{_lastSentX},\"y\":{_lastSentY},\"s\":{size}}}");
    }

    /// <summary>Gives the cursor back to Windows, at the edge where it left (mapped from the phone's cursor) or at the park spot.</summary>
    private void Release(Target? t)
    {
        _captured = false;
        _rearm = true;
        var d = Desktop();
        var pt = _park;
        if (t is not null)
        {
            var (start, len) = Segment(d);
            double f = Horizontal ? _px / Math.Max(1, t.W - 1) : _py / Math.Max(1, t.H - 1);
            int a = (int)Math.Round(start + f * (len - 1));
            pt = _settings.Edge switch
            {
                "left" => new POINT(d.L + 3, a),
                "top" => new POINT(a, d.T + 3),
                "bottom" => new POINT(a, d.B - 4),
                _ => new POINT(d.R - 4, a),
            };
        }
        SetCursorPos(pt.X, pt.Y);
        HideShield();
        if (_active is { } act) Post(act, "out", "{}");
        _active = null;
    }

    // ---- the shield: a nearly transparent topmost window with an empty cursor under the parked cursor

    private nint _shield, _blankCursor;
    private WndProc? _shieldProc;

    private void ShowShield(POINT at)
    {
        try
        {
            if (_shield == 0)
            {
                var module = GetModuleHandleW(null);
                var and = new byte[128]; Array.Fill(and, (byte)0xFF);
                _blankCursor = CreateCursor(module, 0, 0, 32, 32, and, new byte[128]);
                _shieldProc = (hwnd, msg, wp, lp) =>
                {
                    if (msg == 0x0020 /* WM_SETCURSOR */) { SetCursor(_blankCursor); return 1; }
                    if (msg == 0x0021 /* WM_MOUSEACTIVATE */) return 3; // MA_NOACTIVATE
                    return DefWindowProcW(hwnd, msg, wp, lp);
                };
                var wc = new WNDCLASSEX
                {
                    cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                    lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_shieldProc),
                    hInstance = module,
                    hCursor = _blankCursor,
                    lpszClassName = "PhoneBoxPointerShield",
                };
                RegisterClassExW(ref wc);
                // WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED, WS_POPUP
                _shield = CreateWindowExW(0x8 | 0x80 | 0x08000000 | 0x80000, "PhoneBoxPointerShield", "", 0x80000000,
                    0, 0, 1, 1, 0, 0, module, 0);
                if (_shield == 0) return;
                SetLayeredWindowAttributes(_shield, 0, 1, 0x2 /* LWA_ALPHA: 1/255, still under the mouse */);
            }
            const int r = 220;
            // HWND_TOPMOST, SWP_NOACTIVATE | SWP_SHOWWINDOW
            SetWindowPos(_shield, -1, at.X - r, at.Y - r, 2 * r, 2 * r, 0x0010 | 0x0040);
        }
        catch (Exception ex) { log.LogDebug(ex, "pointer share: no shield"); }
    }

    private void HideShield()
    {
        if (_shield != 0) ShowWindow(_shield, 0);
    }

    /// <summary>Starts with Windows (once: turning it off in the tray menu afterwards stays off).</summary>
    private void EnsureAutostartOnce()
    {
        var marker = Path.Combine(AppPaths.ConfigDir, "fork-autostart-set");
        if (File.Exists(marker)) return;
        try
        {
            if (!File.Exists(AppPaths.StartupShortcut))
            {
                var shellType = Type.GetTypeFromProgID("WScript.Shell")!;
                dynamic shell = Activator.CreateInstance(shellType)!;
                dynamic lnk = shell.CreateShortcut(AppPaths.StartupShortcut);
                lnk.TargetPath = Environment.ProcessPath;
                lnk.WorkingDirectory = Path.GetDirectoryName(Environment.ProcessPath);
                lnk.Description = "PhoneBox agent";
                lnk.Save();
                log.LogInformation("autostart: on");
            }
            File.WriteAllText(marker, DateTime.Now.ToString("O"));
        }
        catch (Exception ex) { log.LogWarning(ex, "autostart could not be set"); }
    }

    private nint MouseHook(int code, nint wParam, nint lParam)
    {
        if (code < 0) return CallNextHookEx(0, code, wParam, lParam);
        var m = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
        var msg = (int)wParam;
        var injected = (m.flags & 1) != 0;
        try
        {
            if (!_captured)
            {
                if (msg == 0x0201) _lButtonDown = true; else if (msg == 0x0202) _lButtonDown = false;
                // the phone's monitor (ScreenShare.cs): Windows' own cursor goes there, no parking
                if (VmMouse(msg, m, injected) is { } handled) return handled;
                if (Vm is not null) return CallNextHookEx(0, code, wParam, lParam);
                if (msg != 0x0200 || injected || Paused) return CallNextHookEx(0, code, wParam, lParam);
                var d = Desktop();
                var edge = AtEdge(m.pt, d);
                if (_rearm) { if (!edge) _rearm = false; return CallNextHookEx(0, code, wParam, lParam); }
                // not while dragging a window or a selection against the edge
                if (edge && !_lButtonDown && _target is { } t)
                {
                    Enter(m.pt, t);
                    return 1;
                }
                return CallNextHookEx(0, code, wParam, lParam);
            }

            // captured: the phone gets everything; Windows' cursor stays parked
            var target = _active;
            if (target is null || target != _target || Paused) { Release(null); return 1; } // the phone went away, or locked from the tray
            if (injected) return CallNextHookEx(0, code, wParam, lParam);
            switch (msg)
            {
                case 0x0200: // WM_MOUSEMOVE
                {
                    double dx = (m.pt.X - _park.X) * _settings.Speed, dy = (m.pt.Y - _park.Y) * _settings.Speed;
                    _px += dx; _py += dy;
                    var leave = _settings.Edge switch
                    {
                        "left" => _px > target.W - 1,
                        "top" => _py > target.H - 1,
                        "bottom" => _py < 0,
                        _ => _px < 0,
                    };
                    _px = Math.Clamp(_px, 0, target.W - 1);
                    _py = Math.Clamp(_py, 0, target.H - 1);
                    if (leave) { Release(target); return 1; }
                    int x = (int)_px, y = (int)_py;
                    if (x != _lastSentX || y != _lastSentY)
                    {
                        _lastSentX = x; _lastSentY = y;
                        Post(target, "m", $"{{\"x\":{x},\"y\":{y}}}");
                    }
                    return 1;
                }
                case 0x0201: Post(target, "b", "{\"b\":0,\"d\":1}"); return 1; // left down
                case 0x0202: Post(target, "b", "{\"b\":0,\"d\":0}"); return 1;
                case 0x0204: Post(target, "b", "{\"b\":1,\"d\":1}"); return 1; // right
                case 0x0205: Post(target, "b", "{\"b\":1,\"d\":0}"); return 1;
                case 0x0207: Post(target, "b", "{\"b\":2,\"d\":1}"); return 1; // middle
                case 0x0208: Post(target, "b", "{\"b\":2,\"d\":0}"); return 1;
                case 0x020A: Post(target, "w", $"{{\"v\":{(short)(m.mouseData >> 16)}}}"); return 1; // wheel
                case 0x020E: Post(target, "w", $"{{\"h\":{(short)(m.mouseData >> 16)}}}"); return 1; // horizontal wheel
                default: return 1;
            }
        }
        catch
        {
            return CallNextHookEx(0, code, wParam, lParam);
        }
    }

    private nint KeyHook(int code, nint wParam, nint lParam)
    {
        if (code < 0) return CallNextHookEx(0, code, wParam, lParam);
        var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
        var msg = (int)wParam;
        var down = msg == 0x0100 || msg == 0x0104; // WM_KEYDOWN, WM_SYSKEYDOWN
        var vk = (int)k.vkCode;
        try
        {
            var keys = _settings.Keys;
            if (_captured && keys == "all")
                switch (vk)
                {
                    case 0x10 or 0xA0 or 0xA1: _shift = down; break;
                    case 0x11 or 0xA2 or 0xA3: _ctrl = down; break;
                    case 0x12 or 0xA4 or 0xA5: _alt = down; break;
                }
            if (keys != "none" && (k.flags & 0x10) == 0 && VmArrow(vk, down)) return 1; // the panel on the phone's monitor
            if (!_captured || keys == "none" || (k.flags & 0x10) != 0 /* injected */) return CallNextHookEx(0, code, wParam, lParam);
            if (keys == "arrows")
            {
                // only Left / Right (the panel's pages); the rest of the keyboard keeps working on the computer
                if (vk is not (0x25 or 0x27)) return CallNextHookEx(0, code, wParam, lParam);
                if (down && _active is { } at) Post(at, "k", $"{{\"vk\":{vk},\"ch\":\"\"}}");
                return 1;
            }
            // key-ups go on to Windows: harmless for a key it never saw go down, and frees one held before the capture
            if (!down) return CallNextHookEx(0, code, wParam, lParam);
            if (vk is 0x10 or 0x11 or 0x12 or >= 0xA0 and <= 0xA5 or 0x5B or 0x5C or 0x14) return 1;
            var target = _active;
            if (target is null) return 1;
            var ch = Translate(vk, k.scanCode);
            Post(target, "k", JsonSerializer.Serialize(new { vk, ch, c = _ctrl && !_alt, a = _alt && !_ctrl, s = _shift }));
            return 1;
        }
        catch
        {
            return CallNextHookEx(0, code, wParam, lParam);
        }
    }

    /// <summary>The character a key types in the foreground window's keyboard layout ("" for none).</summary>
    private string Translate(int vk, uint scan)
    {
        if (_ctrl != _alt) return ""; // Ctrl+key / Alt+key: a shortcut, not text (Ctrl+Alt = AltGr types)
        var state = new byte[256];
        if (_shift) state[0x10] = 0x80;
        if (_ctrl && _alt) { state[0x11] = 0x80; state[0x12] = 0x80; }
        if ((GetKeyState(0x14) & 1) != 0) state[0x14] = 0x01;
        var layout = GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), out _));
        var buf = new char[8];
        var n = ToUnicodeEx((uint)vk, scan, state, buf, buf.Length, 0x4, layout);
        if (n <= 0) return "";
        var s = new string(buf, 0, n);
        return s.Length == 1 && s[0] < 0x20 ? "" : s;
    }

    private delegate nint HookProc(int code, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }
    [StructLayout(LayoutKind.Sequential)] private struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public nint extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public nint extra; }
    [StructLayout(LayoutKind.Sequential)] private struct MSG { public nint hwnd; public uint message; public nint wParam, lParam; public uint time; public POINT pt; public uint priv; }

    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookExW(int id, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern nint DispatchMessageW(ref MSG msg);
    [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint thread, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, [Out] char[] buf, int size, uint flags, nint layout);
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);
    private delegate nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize, style; public nint lpfnWndProc; public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground; public string? lpszMenuName; public string lpszClassName; public nint hIconSm;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassExW(ref WNDCLASSEX wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowExW(int exStyle, string cls, string name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32.dll")] private static extern nint DefWindowProcW(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int cmd);
    [DllImport("user32.dll")] private static extern nint CreateCursor(nint inst, int x, int y, int w, int h, byte[] and, byte[] xor);
    [DllImport("user32.dll")] private static extern nint SetCursor(nint cursor);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
#endif
}
