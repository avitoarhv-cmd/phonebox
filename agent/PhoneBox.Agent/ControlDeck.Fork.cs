using System.Diagnostics;

namespace PhoneBox.Agent;

/// <summary>Fork additions read by the panel's fork.js: the microphone's mute state, and whether the Claude desktop app is busy.</summary>
public sealed partial class ControlDeck
{
    private static (long At, double CpuMs)? _claudeSample;
    private static readonly Lock _claudeGate = new();
    private static string? _micDiag;

    /// <summary>The microphone the panel shows (the Maono if there is one, else the default one) and the default one.</summary>
    private (DeckDevice? Mic, DeckDevice? Default) ForkMicDevices()
    {
        var audio = _native.Audio();
        var ins = audio.Devices.Where(d => d.Direction == "input").ToList();
        var def = ins.FirstOrDefault(d => d.Default);
        var mic = ins.FirstOrDefault(d => d.Name.Contains("maono", StringComparison.OrdinalIgnoreCase)
            || d.Name.Contains("PD200", StringComparison.OrdinalIgnoreCase)) ?? def;
        var diag = System.Text.Json.JsonSerializer.Serialize(new { available = audio.Available, audio.Error,
            inputs = ins.Select(d => new { d.Id, d.Name, d.Muted, d.Default, d.Volume }), picked = mic?.Name });
        if (diag != _micDiag)
        {
            _micDiag = diag;
            try { File.WriteAllText(Path.Combine(AppPaths.ConfigDir, "fork-mic.json"), diag); } catch { }
        }
        return (mic, def);
    }

    /// <summary>Read fresh every time (the deck caches the devices between its own actions, and a hotkey script can mute
    /// the microphone behind its back). Muted: that microphone, or the default one (a virtual cable in between).</summary>
    private object ForkMic()
    {
        try
        {
            var (mic, def) = ForkMicDevices();
            bool? muted = mic is null ? null : mic.Muted || def?.Muted == true;
            // the Maono's own mute (its button, or a hotkey script talking to it over USB) is not Windows': a script
            // can report it in mic-state.txt ("1" muted, "0" on), kept fresh every few seconds
            var file = Path.Combine(AppPaths.ConfigDir, "mic-state.txt");
            try
            {
                if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromSeconds(10))
                    muted = File.ReadAllText(file).Trim() == "1" || muted == true;
            }
            catch { }
            return new { muted, volume = mic?.Volume, name = mic?.Name, id = mic?.Id };
        }
        catch { return new { muted = (bool?)null, volume = (int?)null, name = (string?)null }; }
    }

    internal static void MapFork(IEndpointRouteBuilder app)
    {
        // read fresh every time (the deck caches the devices between its own actions, and a hotkey script can mute
        // the microphone behind its back): the Maono if there is one, else the default microphone
        app.MapGet("/api/fork/mic", (ControlDeck deck) => Results.Json(deck.ForkMic()));
        // the panel's microphone card: volume (0-100) and / or muted, for the same microphone
        app.MapPost("/api/fork/mic", (int? volume, bool? muted, ControlDeck deck) =>
        {
            var (mic, _) = deck.ForkMicDevices();
            if (mic is null) return Results.NotFound();
            try { deck._native.Device(mic.Id, volume is { } v ? Math.Clamp(v, 0, 100) : null, muted); deck.Invalidate(); }
            catch (Exception ex) { return Results.Problem(ex.Message); }
            return Results.Json(deck.ForkMic());
        });

        // the Claude desktop app: running, and busy when its processes used the CPU since the last question (a reply
        // being written, a task running). Claude Code's own claude.exe (in .local\bin or npm) does not count.
        app.MapGet("/api/fork/claude-desktop", () =>
        {
            double cpu = 0; var running = false;
            foreach (var p in Process.GetProcessesByName("claude").Concat(Process.GetProcessesByName("Claude")).DistinctBy(p => p.Id))
            {
                try
                {
                    string? path = null;
                    try { path = p.MainModule?.FileName; } catch { }
                    if (path is not null && (path.Contains(@"\.local\", StringComparison.OrdinalIgnoreCase)
                        || path.Contains(@"\npm\", StringComparison.OrdinalIgnoreCase) || path.Contains("node_modules", StringComparison.OrdinalIgnoreCase)))
                        continue;
                    running = true;
                    cpu += p.TotalProcessorTime.TotalMilliseconds;
                }
                catch { }
                finally { p.Dispose(); }
            }
            double load = 0;
            lock (_claudeGate)
            {
                var now = Environment.TickCount64;
                if (_claudeSample is { } s && now > s.At && cpu >= s.CpuMs) load = (cpu - s.CpuMs) / (now - s.At) * 100; // % of one core
                _claudeSample = (now, cpu);
            }
            return Results.Json(new { running, busy = running && load > 6, load = Math.Round(load, 1) });
        });
    }
}
