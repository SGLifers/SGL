using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace SGL.Core;

public sealed record HostingGameDetails(string Mode, string Map, string Source)
{
    public static HostingGameDetails Unknown => new("", "", "");
}

public sealed record StatisticsActivity(string Phase, string Message);
public sealed record StatisticsLastMatch(string Id, string Mode, string Map, string CaptureState, DateTimeOffset RecordedAt,
    string LogDelivery, string ScoreboardDelivery, string? CaptureIssue);
public sealed record StatisticsQueueStatus(int Pending, int Processing, int Published, int Blocked, int Rejected, int Review,
    int Retrying, int Unreadable, DateTimeOffset? NextRetry, StatisticsLastMatch? LastMatch)
{
    public static StatisticsQueueStatus Empty => new(0, 0, 0, 0, 0, 0, 0, 0, null, null);
}
public sealed record StatisticsCollectorStatus(string State, string Summary, string Detail);

/// <summary>Read-only, account-scoped views. Inspecting status never resumes queues or migrates a database.</summary>
public static class StatisticsStatus
{
    public static StatisticsQueueStatus ReadQueue(string root, string? actor)
    {
        if (string.IsNullOrWhiteSpace(actor)) return StatisticsQueueStatus.Empty;
        string directory = Path.Combine(root, "Statistics", StatisticsLog.Hash(actor));
        if (!Directory.Exists(directory)) return StatisticsQueueStatus.Empty;
        int pending = 0, processing = 0, published = 0, blocked = 0, rejected = 0, review = 0, retrying = 0, unreadable = 0;
        DateTimeOffset? nextRetry = null;
        StatisticsLastMatch? latest = null;
        string[] files;
        try { files = Directory.GetFiles(directory, "*.sqlite"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return StatisticsQueueStatus.Empty with { Unreadable = 1 }; }
        foreach (string path in files)
        {
            try
            {
                using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 1 }.ToString());
                db.Open();
                using var tx = db.BeginTransaction(deferred: true);
                using var tables = db.CreateCommand(); tables.Transaction = tx;
                tables.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='delivery_status'";
                bool details = (long)tables.ExecuteScalar()! > 0;
                tables.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='local_matches'";
                bool hasMatches = (long)tables.ExecuteScalar()! > 0;
                using var counts = db.CreateCommand(); counts.Transaction = tx;
                counts.CommandText = "SELECT state,count(*) FROM outbox GROUP BY state";
                int p = 0, a = 0, done = 0, b = 0, fail = 0, r = 0, retries = 0;
                using (var rows = counts.ExecuteReader()) while (rows.Read())
                {
                    int count = rows.GetInt32(1);
                    switch (rows.GetString(0)) { case "pending": p += count; break; case "received": a += count; break; case "published": done += count; break; case "auth_blocked": b += count; break; case "rejected": fail += count; break; case "needs_review": r += count; break; default: throw new InvalidDataException("Unknown upload state."); }
                }
                DateTimeOffset? retry = null;
                if (details)
                {
                    using var errors = db.CreateCommand(); errors.Transaction = tx;
                    errors.CommandText = "SELECT count(*),min(o.next_attempt) FROM outbox o JOIN delivery_status d ON d.id=o.id WHERE o.state IN ('pending','received') AND d.issue IS NOT NULL";
                    using var row = errors.ExecuteReader(); row.Read(); retries = row.GetInt32(0);
                    if (retries > 0 && !row.IsDBNull(1)) retry = DateTimeOffset.FromUnixTimeSeconds(row.GetInt64(1));
                }
                using var last = db.CreateCommand(); last.Transaction = tx;
                last.CommandText = hasMatches ? "SELECT id,state,COALESCE(json_extract(body,'$.scoreboard.capture.data.modeInfo.name'),json_extract(body,'$.gameLog.mode.family')),COALESCE(json_extract(body,'$.scoreboard.capture.data.customMap.name'),json_extract(body,'$.scoreboard.capture.data.arena.name'),json_extract(body,'$.gameLog.map')),COALESCE(json_extract(body,'$.recordedAt'),json_extract(body,'$.scoreboard.capture.capturedAt')),json_extract(body,'$.scoreboard.reason') FROM local_matches ORDER BY rowid DESC LIMIT 1" : "SELECT NULL WHERE 0";
                StatisticsLastMatch? match = null;
                using (var row = last.ExecuteReader()) if (row.Read())
                {
                    string id = row.GetString(0);
                    DateTimeOffset when = !row.IsDBNull(4) && DateTimeOffset.TryParse(row.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : new DateTimeOffset(File.GetCreationTimeUtc(path));
                    match = new(id, row.IsDBNull(2) ? "unknown" : row.GetString(2), row.IsDBNull(3) ? "" : row.GetString(3), row.GetString(1), when, "not_queued", "not_queued", row.IsDBNull(5) ? null : row.GetString(5));
                }
                if (match is not null)
                {
                    using var deliveries = db.CreateCommand(); deliveries.Transaction = tx;
                    deliveries.CommandText = "SELECT id,state FROM outbox WHERE id=$log OR id=$scoreboard";
                    deliveries.Parameters.AddWithValue("$log", match.Id); deliveries.Parameters.AddWithValue("$scoreboard", StatisticsLog.Hash(match.Id + ":scoreboard:1"));
                    using var rows = deliveries.ExecuteReader();
                    while (rows.Read()) match = rows.GetString(0) == match.Id ? match with { LogDelivery = rows.GetString(1) } : match with { ScoreboardDelivery = rows.GetString(1) };
                }
                tx.Commit();
                pending += p; processing += a; published += done; blocked += b; rejected += fail; review += r; retrying += retries;
                if (retry is not null && (nextRetry is null || retry < nextRetry)) nextRetry = retry;
                if (match is not null && (latest is null || match.RecordedAt > latest.RecordedAt)) latest = match;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SqliteException or InvalidOperationException or FormatException or ArgumentOutOfRangeException) { unreadable++; }
        }
        return new(pending, processing, published, blocked, rejected, review, retrying, unreadable, nextRetry, latest);
    }

    public static StatisticsCollectorStatus Collector(string? folder, string output, StatisticsGameSession? game)
    {
        if (string.IsNullOrWhiteSpace(folder)) return new("folder_missing", "Game folder not selected", "Choose the Splitgate game folder in Settings.");
        try
        {
            string scripts = Path.Combine(folder, "ue4ss", "Mods", "SGLStatsPoC", "Scripts");
            if (!File.Exists(Path.Combine(folder, "ue4ss", "UE4SS.dll"))) return new("runtime_missing", "UE4SS is not installed", "Enable a supported community mod in Mods, then install the scoreboard collector in Settings.");
            if (!File.Exists(Path.Combine(scripts, "main.lua"))) return new("missing", "Scoreboard collector not installed", "Install the local scoreboard collector in Settings with Splitgate closed.");
            string list = Path.Combine(folder, "ue4ss", "Mods", "mods.txt");
            bool enabled = File.Exists(Path.Combine(scripts, "..", "enabled.txt")) || File.Exists(list) && File.ReadLines(list).Any(line => Regex.IsMatch(line, @"^\s*SGLStatsPoC\s*:\s*1\s*(?:;.*)?$", RegexOptions.IgnoreCase));
            if (!enabled) return new("disabled", "Scoreboard collector disabled", "Install/update the collector in Settings to enable it. Restart Splitgate afterward.");
            if (game is null) return new("waiting_game", "Installed · waiting for a verified game session", "Start Splitgate from this installation. Multiple or inaccessible game processes cannot be verified.");
            string statePath = Path.Combine(output, "status.json");
            if (!File.Exists(statePath) || File.GetLastWriteTimeUtc(statePath) < game.StartedAt.UtcDateTime)
                return new("restart_required", "Collector not loaded in this game session", "If the game is still starting, wait. Otherwise restart Splitgate after installing the collector.");
            var state = ScoreboardFileCapture.Read(statePath);
            if ((bool?)state["ready"] != true || (int?)state["protocolVersion"] != 2 || (string?)state["runtimeSession"] is not string runtime || !Regex.IsMatch(runtime, @"\A[A-Za-z0-9_-]{1,96}\z"))
                return new("update_required", "Collector update required", "Close Splitgate, install/update the collector in Settings, then restart the game.");
            if((bool?)state["success"]==false || (bool?)state["saved"]==false)
                return new("last_error","Loaded · last collector request failed","Review the last local match record. A successful subsequent capture clears this warning.");
            string build = Path.Combine(scripts, "installed-build.lua");
            if (!File.Exists(build) || !File.ReadAllText(build).Contains(game.ExecutableSha256, StringComparison.OrdinalIgnoreCase) || game.ExecutableSha256.Length != 64)
                return new("build_mismatch", "Collector build metadata does not match the game", "Update the collector after a game update. Game-log stats can still be collected.");
            if (!game.ExecutableSha256.Equals(StatisticsScoreboard.VerifiedGameBuild, StringComparison.OrdinalIgnoreCase))
                return new("local_only", "Loaded · game build not verified for cloud scoreboards", "Game-log collection continues. Scoreboard captures stay local on this build.");
            return new("ready", "Ready · supported game build", "The collector is loaded for this game session. An end-of-match capture confirms its response.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or FormatException)
        { return new("unreadable", "Collector status could not be verified", "Check the game folder and collector installation in Settings."); }
    }
    public static string LastMatchDelivery(StatisticsLastMatch match)
    {
        if (match.LogDelivery == "needs_review" || match.ScoreboardDelivery == "needs_review") return "Awaiting review.";
        if (match.LogDelivery == "rejected" || match.ScoreboardDelivery == "rejected") return "Upload rejected; local record kept.";
        if (match.LogDelivery == "auth_blocked" || match.ScoreboardDelivery == "auth_blocked") return "Upload paused; sign in again.";
        if (match.ScoreboardDelivery == "published") return "Published with player stats.";
        if (match.CaptureState is "unavailable" or "rejected" or "cancelled")
            return match.LogDelivery == "published" ? "Published without a scoreboard." : "Recorded; scoreboard unavailable.";
        if (match.CaptureState is "pending" or "capturing") return "Capturing player stats…";
        if (match.LogDelivery == "published" && match.ScoreboardDelivery == "not_queued") return "Published without a scoreboard.";
        return "Uploading…";
    }
    public static string Mode(string value) => value switch { "tdm" => "Team Deathmatch", "deathmatch" => "Deathmatch", "koth" => "King of the Hill", "ffa" => "FFA Deathmatch", "takedown" => "Takedown", "arena_royale" => "Arena Royale", "multiteam_hotzone" => "Multi-team Hotzone", "domination" => "Domination", _ => string.IsNullOrWhiteSpace(value) || value == "unknown" ? "Unknown mode" : value };
    public static string Map(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "Unknown map";
        if (!value.StartsWith('/')) return value == value.ToUpperInvariant() ? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(value.ToLowerInvariant()) : value;
        string name = value.Split('?')[0].Split('/').Last().Split('.')[0];
        name = Regex.Replace(name, @"^(?:UEDPIE_\d+_)?(?:MAP_|Map_)?", "");
        name = Regex.Replace(name, "^MultiTeam_", "");
        name = Regex.Replace(name, "_Main$", "").Replace('_', ' ');
        return Regex.Replace(name, @"([a-z0-9])([A-Z])", "$1 $2");
    }
}

/// <summary>Uses process/file metadata and a cached executable hash, never reads game memory or requests a capture.</summary>
public sealed class StatisticsGameProbe
{
    string? cacheKey, hash;
    public StatisticsGameSession? Read(string? folder)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(folder)) return null;
        var games = new[] { "PortalWars2-Win64-Shipping", "PortalWars2" }.SelectMany(Process.GetProcessesByName).ToArray();
        try
        {
            if (games.Length != 1) return null;
            var game = games[0]; string? path = game.MainModule?.FileName;
            if (path is null || !Path.GetFullPath(path).Equals(Path.Combine(Path.GetFullPath(folder), "PortalWars2-Win64-Shipping.exe"), StringComparison.OrdinalIgnoreCase)) return null;
            var file = new FileInfo(path); DateTime started = game.StartTime.ToUniversalTime();
            string key = path + ":" + file.Length + ":" + file.LastWriteTimeUtc.Ticks + ":" + game.Id + ":" + started.Ticks;
            if (cacheKey != key) { using var input = File.OpenRead(path); hash = Convert.ToHexString(SHA256.HashData(input)); cacheKey = key; }
            return new(game.Id, new DateTimeOffset(started), "readiness", hash!);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }
        finally { foreach (var game in games) game.Dispose(); }
    }
}
