namespace PhoneBox.Agent;

/// <summary>
/// Fork addition: the panel's look and widgets can be changed without reinstalling the app.
///
/// A file put in %APPDATA%\PhoneBox\panel\ (same name and place as in the app's assets/www: main.js, style.css,
/// widgets/basic.js…) replaces the app's own copy: the phone asks GET /api/fork/panel-list when the panel loads and
/// fetches the listed files from GET /api/fork/panel/{file}; every other file still comes from the app. Saving a file
/// there reloads the panel on the phone (the "reload" event on the pointer stream). Over USB only.
/// </summary>
public sealed partial class PointerShare
{
    internal static readonly string PanelDir = Path.Combine(AppPaths.ConfigDir, "panel");
    private FileSystemWatcher? _panelWatcher;
    private System.Threading.Timer? _panelReload;

    private static string? PanelFile(string? file)
    {
        if (string.IsNullOrEmpty(file) || PanelFiles.ContentType(file) is null) return null;
        var full = Path.GetFullPath(Path.Combine(PanelDir, file.Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(Path.GetFullPath(PanelDir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            && File.Exists(full) ? full : null;
    }

    internal static string[] PanelOverrides()
    {
        if (!Directory.Exists(PanelDir)) return [];
        var root = Path.GetFullPath(PanelDir);
        return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(f => PanelFiles.ContentType(f) is not null)
            .Order(StringComparer.Ordinal).ToArray();
    }

    public static void MapPanel(WebApplication app)
    {
        app.MapGet("/api/fork/panel-list", () => Results.Json(new { files = PanelOverrides() }));
        app.MapGet("/api/fork/panel/{*file}", (string? file) =>
            PanelFile(file) is { } path && PanelFiles.ContentType(file!) is { } type
                ? Results.File(File.ReadAllBytes(path), type)
                : Results.NotFound());
    }

    private void StartPanelOverrides(CancellationToken ct)
    {
        try
        {
            Directory.CreateDirectory(PanelDir);
            _panelReload = new System.Threading.Timer(_ =>
            {
                log.LogInformation("panel overrides changed: reloading the phone's panel");
                Broadcast("reload");
            });
            _panelWatcher = new FileSystemWatcher(PanelDir) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
            FileSystemEventHandler changed = (_, _) => _panelReload.Change(600, Timeout.Infinite); // one reload per burst of saves
            _panelWatcher.Changed += changed;
            _panelWatcher.Created += changed;
            _panelWatcher.Deleted += changed;
            _panelWatcher.Renamed += (_, _) => _panelReload.Change(600, Timeout.Infinite);
            _panelWatcher.EnableRaisingEvents = true;
            ct.Register(() => { _panelWatcher.Dispose(); _panelReload.Dispose(); });
        }
        catch (Exception ex) { log.LogDebug(ex, "panel overrides: no watcher"); }
    }
}
