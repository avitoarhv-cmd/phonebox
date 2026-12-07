using System.Diagnostics;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// Fork: a page shows only while a program runs: the page "obs" (id or title) while OBS runs (minimised or in the tray
/// counts), hidden when it does not; the phone follows the saved settings as usual.
/// </summary>
public sealed class ForkPages(ConfigStore cfg, ILogger<ForkPages> log) : BackgroundService
{
    private static readonly (string Page, string Names)[] Programs = [("obs", "obs64,obs,obs32")];

    private static bool Running(string names) => names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Any(n =>
        {
            var ps = Process.GetProcessesByName(n);
            foreach (var p in ps) p.Dispose();
            return ps.Length > 0;
        });

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var c = cfg.Get();
                var changed = false;
                foreach (var p in c.Pages ?? [])
                {
                    var names = Programs.FirstOrDefault(x => string.Equals(p.Id, x.Page, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(p.Title, x.Page, StringComparison.OrdinalIgnoreCase)).Names;
                    if (names is null) continue;
                    var run = Running(names);
                    if (p.Enabled == run) continue;
                    p.Enabled = run;
                    changed = true;
                    log.LogInformation("page {Page}: {State}", p.Id, run ? "shown, its program runs" : "hidden, its program is not running");
                }
                if (changed && cfg.Save(JsonSerializer.Serialize(c, ConfigStore.WriteOpts)) is { } error)
                    log.LogWarning("fork pages: {Error}", error);
            }
            catch (Exception ex) { log.LogDebug(ex, "fork pages"); }
            try { await Task.Delay(3000, ct); } catch (OperationCanceledException) { break; }
        }
    }
}
