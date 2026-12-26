using System.IO;
using System.Text.Json;
using Flotilla.Mods;
using Flotilla.UI;

namespace Flotilla;

public sealed partial class Library
{
    sealed record GameReportSession(DateTime Played, Dictionary<string, string> Reports);
    internal sealed record ModGameReport(DateTime Played, string Text);

    static string GameReportsFile => Path.Combine(Paths.AppData, "Game Reports", "recent.json");
    readonly List<GameReportSession> gameReports = [];
    GameReportSession? liveGameReport;

    void LoadGameReports()
    {
        if (!Settings.KeepGameReports) return;
        try
        {
            var file = new FileInfo(GameReportsFile);
            if (file.Exists && file.Length <= 10 * 1024 * 1024 &&
                JsonSerializer.Deserialize<List<GameReportSession>>(File.ReadAllText(file.FullName)) is { } saved)
                gameReports.AddRange(saved.Where(entry => entry?.Reports is not null)
                    .OrderByDescending(entry => entry.Played).DistinctBy(entry => entry.Played).Take(2));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
    }

    void CaptureGameReports(GameLog log, DateTime played)
    {
        var names = Installed.ToDictionary(mod => mod.Key,
            mod => $"{mod.Name} ({mod.Folder.Manifest?.Version ?? "unknown version"})", StringComparer.OrdinalIgnoreCase);
        var reports = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var remaining = 256_000;
        foreach (var entry in log.ByMod)
        {
            if (!entry.Value.Any(problem => problem.Severity == Severity.Error) || !names.ContainsKey(entry.Key)) continue;
            var report = new GameLog(log.GameVersion, new Dictionary<string, List<LogProblem>> { [entry.Key] = entry.Value }, [])
                .Report(names, played);
            const string truncated = "\n[Report shortened to limit storage.]\n";
            var limit = Math.Min(60_000, remaining);
            if (limit <= truncated.Length) break;
            if (report.Length > limit) report = report[..(limit - truncated.Length)] + truncated;
            reports.Add(entry.Key, report);
            remaining -= report.Length;
        }

        liveGameReport = new(played, reports);
        if (Settings.KeepGameReports) KeepCurrentReport();
    }

    void KeepCurrentReport()
    {
        if (liveGameReport is not { } report || gameReports.Any(old => old.Played == report.Played)) return;
        gameReports.Add(report);
        var keep = gameReports.OrderByDescending(session => session.Played).Take(2).ToList();
        gameReports.Clear();
        gameReports.AddRange(keep);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(GameReportsFile)!);
            var temporary = GameReportsFile + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(gameReports));
            File.Move(temporary, GameReportsFile, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    void ApplyGameReportSetting()
    {
        if (Settings.KeepGameReports) KeepCurrentReport();
        else if (gameReports.Count > 0 || File.Exists(GameReportsFile))
        {
            gameReports.Clear();
            try { File.Delete(GameReportsFile); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    internal IReadOnlyList<ModGameReport> GameReportsFor(InstalledMod mod) =>
        (liveGameReport is { } live ? gameReports.Prepend(live) : gameReports)
        .DistinctBy(session => session.Played).OrderByDescending(session => session.Played).Take(2)
        .SelectMany(session => session.Reports.TryGetValue(mod.Key, out var text) ? new[] { new ModGameReport(session.Played, text) } : [])
        .ToList();

    internal void DismissGameError(InstalledMod mod)
    {
        if (!mod.IsError) return;
        Settings.DismissedLogMods ??= [];
        if (!Settings.DismissedLogMods.Contains(mod.Key, StringComparer.OrdinalIgnoreCase))
            Settings.DismissedLogMods.Add(mod.Key);
        Settings.Save();
        UpdateIssues();
    }
}
