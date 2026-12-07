using System.Diagnostics;

namespace PhoneBox.Agent;

/// <summary>Fork additions read by the panel's fork.js: the microphone's mute state, and whether the Claude desktop app is busy.</summary>
public sealed partial class ControlDeck
{
    private static (long At, double CpuMs)? _claudeSample;
    private static readonly Lock _claudeGate = new();
    private static string? _micDiag;

    internal static void MapFork(IEndpointRouteBuilder app)
    {
        // read fresh every time (the deck caches the devices between its own actions, and a hotkey script can mute
        // the microphone behind its back): the Maono if there is one, else the default microphone
        app.MapGet("/api/fork/mic", (ControlDeck deck) =>
        {
            try
            {
                var audio = deck._native.Audio();
                var ins = audio.Devices.Where(d => d.Direction == "input").ToList();
                var mic = ins.FirstOrDefault(d => d.Name.Contains("maono", StringComparison.OrdinalIgnoreCase)
                    || d.Name.Contains("PD200", StringComparison.OrdinalIgnoreCase)) ?? ins.FirstOrDefault(d => d.Default);
                // what was seen, for checking from the settings folder (written only when it changes)
                var diag = System.Text.Json.JsonSerializer.Serialize(new { available = audio.Available, audio.Error,
                    inputs = ins.Select(d => new { d.Name, d.Muted, d.Default, d.Volume }), picked = mic?.Name });
                if (diag != _micDiag)
                {
                    _micDiag = diag;
                    try { File.WriteAllText(Path.Combine(AppPaths.ConfigDir, "fork-mic.json"), diag); } catch { }
                }
                return Results.Json(new { muted = mic?.Muted, name = mic?.Name });
            }
            catch { return Results.Json(new { muted = (bool?)null, name = (string?)null }); }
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
