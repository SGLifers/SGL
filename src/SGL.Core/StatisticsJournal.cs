using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
namespace SGL.Core;

/// <summary>The parser checkpoint and immutable outbox are committed in one transaction.</summary>
public sealed class StatisticsJournal : IDisposable
{
    readonly SqliteConnection db;
    readonly string collector, generation;
    public StatisticsJournal(string path, string collector, string generation, long initialOffset = 0)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        this.collector = collector;
        this.generation = generation;
        db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate }.ToString());
        db.Open();
        Execute("PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; CREATE TABLE IF NOT EXISTS metadata(id INTEGER PRIMARY KEY,data TEXT NOT NULL); CREATE TABLE IF NOT EXISTS outbox(id TEXT PRIMARY KEY,body TEXT NOT NULL,state TEXT NOT NULL DEFAULT 'pending',attempts INTEGER NOT NULL DEFAULT 0,next_attempt INTEGER NOT NULL DEFAULT 0); CREATE TRIGGER IF NOT EXISTS immutable_stats BEFORE UPDATE OF body ON outbox BEGIN SELECT RAISE(ABORT,'Statistics body is immutable'); END;");
        Execute("CREATE TABLE IF NOT EXISTS local_matches(id TEXT PRIMARY KEY,body TEXT NOT NULL,state TEXT NOT NULL,end_offset INTEGER); CREATE TRIGGER IF NOT EXISTS immutable_local_scoreboard BEFORE UPDATE ON local_matches WHEN OLD.state='attached' BEGIN SELECT RAISE(ABORT,'Attached scoreboard is immutable'); END;");
        Execute("CREATE TABLE IF NOT EXISTS delivery_status(id TEXT PRIMARY KEY,updated_at TEXT NOT NULL,issue TEXT);");
        using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO metadata VALUES(1,$data)";
        cmd.Parameters.AddWithValue("$data", new JsonObject { ["collector"] = collector, ["generation"] = generation, ["offset"] = initialOffset, ["partial"] = "", ["parser"] = new StatisticsLog(collector, generation).State }.ToJsonString());
        cmd.ExecuteNonQuery();
        var state = Checkpoint();
        if ((string?)state["collector"] != collector || (string?)state["generation"] != generation)
            throw new InvalidDataException("Statistics journal belongs to a different source.");
    }
    void Execute(string text)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = text;
        cmd.ExecuteNonQuery();
    }
    public JsonObject Checkpoint(SqliteTransaction? transaction = null)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "SELECT data FROM metadata WHERE id=1";
        return JsonNode.Parse((string)cmd.ExecuteScalar()!)!.AsObject();
    }
    public void Ingest(byte[] bytes, long offset)
    {
        if (bytes.Length > 256 * 1024)
            throw new InvalidDataException("Statistics chunk is too large.");
        using var tx = db.BeginTransaction();
        var state = Checkpoint(tx);
        if ((long)state["offset"]! != offset)
            throw new InvalidDataException("Statistics source has a gap or overlap.");
        byte[] pending = Convert.FromBase64String((string)state["partial"]!).Concat(bytes).ToArray();
        var parser = new StatisticsLog(collector, generation, state["parser"]!.AsObject());
        int begin = 0;
        long lineOffset = offset - (pending.Length - bytes.Length);
        for (int i = 0; i < pending.Length; i++)
        if (pending[i] == 10)
        {
            string line = new UTF8Encoding(false, true).GetString(pending, begin, i - begin).TrimEnd('\r');
            foreach (var body in parser.Line(line, lineOffset))
            {
                Queue(body, tx);
                QueueLocal(body, parser.State["scoreboardBoundary"] as JsonObject, tx);
            }
            lineOffset += i - begin + 1;
            begin = i + 1;
        }
        if (pending.Length - begin > 65536)
            throw new InvalidDataException("Statistics line exceeds its limit.");
        state["partial"] = Convert.ToBase64String(pending[begin..]);
        state["offset"] = offset + bytes.Length;
        Save(state, tx);
        CancelObsolete((string?)parser.State["scoreboardBoundary"]?["observationId"], tx);
        tx.Commit();
    }
    public void Interrupt(string reason)
    {
        using var tx = db.BeginTransaction();
        var state = Checkpoint(tx);
        var parser = new StatisticsLog(collector, generation, state["parser"]!.AsObject());
        foreach (var body in parser.Interrupt(reason))
        {
            Queue(body, tx);
            QueueLocal(body, null, tx);
        }
        CancelObsolete(null, tx);
        Save(state, tx);
        tx.Commit();
    }
    void Save(JsonObject state, SqliteTransaction tx)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE metadata SET data=$data WHERE id=1";
        cmd.Parameters.AddWithValue("$data", state.ToJsonString());
        cmd.ExecuteNonQuery();
    }
    void Queue(JsonObject body, SqliteTransaction tx)
    {
        if (Encoding.UTF8.GetByteCount(body.ToJsonString()) > 256 * 1024)
            throw new InvalidDataException("Statistics observation exceeds its limit.");
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR IGNORE INTO outbox(id,body) VALUES($id,$body)";
        cmd.Parameters.AddWithValue("$id", (string)body["observationId"]!);
        cmd.Parameters.AddWithValue("$body", body.ToJsonString());
        cmd.ExecuteNonQuery();
    }
    void QueueLocal(JsonObject log, JsonObject? boundary, SqliteTransaction tx)
    {
        string id = (string)log["observationId"]!;
        bool eligible = (string?)boundary?["observationId"] == id;
        string state = eligible ? "pending" : "not_requested";
        var body = new JsonObject { ["schemaVersion"] = 1, ["localOnly"] = true, ["observationId"] = id, ["recordedAt"] = DateTimeOffset.UtcNow.ToString("O"),
            ["matchKey"] = log["matchKey"]!.DeepClone(), ["gameLog"] = log.DeepClone(), ["timing"] = StatisticsScoreboard.LocalTiming(boundary),
            ["scoreboard"] = new JsonObject { ["status"] = state, ["reason"] = eligible ? "Waiting for postgame scoreboard" : "No complete authoritative postgame boundary" } };
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR IGNORE INTO local_matches(id,body,state,end_offset) VALUES($id,$body,$state,$offset)";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$body", body.ToJsonString());
        cmd.Parameters.AddWithValue("$state", state);
        cmd.Parameters.AddWithValue("$offset", eligible ? (long)boundary!["endOffset"]! : DBNull.Value);
        cmd.ExecuteNonQuery();
    }
    void CancelObsolete(string? active, SqliteTransaction tx)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE local_matches SET state='cancelled',body=json_set(body,'$.scoreboard',json($detail)) WHERE state IN ('pending','capturing') AND ($active IS NULL OR id<>$active)";
        cmd.Parameters.AddWithValue("$active", (object?)active ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$detail", new JsonObject { ["status"] = "cancelled", ["reason"] = "The hosting session or postgame boundary changed" }.ToJsonString());
        cmd.ExecuteNonQuery();
    }
    public (string Id, long EndOffset, JsonObject Log)? ScoreboardPending()
    {
        var boundary = Checkpoint()["parser"]?["scoreboardBoundary"];
        if (boundary is null) return null;
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT id,end_offset,body FROM local_matches WHERE id=$id AND state IN ('pending','capturing')";
        cmd.Parameters.AddWithValue("$id", (string)boundary["observationId"]!);
        using var row = cmd.ExecuteReader();
        return row.Read() ? (row.GetString(0), row.GetInt64(1), JsonNode.Parse(row.GetString(2))!["gameLog"]!.AsObject()) : null;
    }
    public bool SaveScoreboard(string id, JsonObject detail, bool queueUpload = false)
    {
        string state = (string)detail["status"]!;
        if (state is not ("capturing" or "attached" or "unavailable" or "rejected" or "cancelled")) throw new InvalidDataException("Invalid local scoreboard state.");
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE local_matches SET state=$state,body=json_set(body,'$.scoreboard',json($detail)) WHERE id=$id AND state IN ('pending','capturing')";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$state", state);
        cmd.Parameters.AddWithValue("$detail", detail.ToJsonString());
        bool saved = cmd.ExecuteNonQuery() == 1;
        if (saved && state == "attached" && queueUpload)
        {
            using var read = db.CreateCommand(); read.Transaction = tx;
            read.CommandText = "SELECT body FROM local_matches WHERE id=$id"; read.Parameters.AddWithValue("$id", id);
            var log = JsonNode.Parse((string)read.ExecuteScalar()!)!["gameLog"]!.AsObject();
            Queue(StatisticsScoreboard.UploadObservation(log, detail), tx);
        }
        tx.Commit();
        return saved;
    }
    public JsonObject? LocalMatch(string id)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT body FROM local_matches WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteScalar() is string body ? JsonNode.Parse(body)!.AsObject() : null;
    }
    public string ExportLocalMatch(string id)
    {
        if (id.Length != 64 || id.Any(c => !char.IsAsciiHexDigit(c))) throw new InvalidDataException("Invalid local match identity.");
        var body = LocalMatch(id) ?? throw new InvalidDataException("Local match is missing.");
        string folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(db.DataSource))!, "Matches");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, id + ".json"), temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, body.ToJsonString(new() { WriteIndented = true }), new UTF8Encoding(false)); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        return path;
    }
    public (string Id, string Body, string State, int Attempts)? Next(long now)
    {
        using var cmd = db.CreateCommand();
        // Polling an old receipt must not repeatedly overtake unsent matches.
        // A completed attempt moves its due time forward, rotating it behind
        // other due entries while preserving FIFO for equal schedules.
        cmd.CommandText = "SELECT id,body,state,attempts FROM outbox WHERE state IN ('pending','received') AND next_attempt<=$now ORDER BY next_attempt,rowid LIMIT 1";
        cmd.Parameters.AddWithValue("$now", now);
        using var r = cmd.ExecuteReader();
        return r.Read() ? (r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3)) : null;
    }
    public void Delivery(string id, string state, long nextAttempt, int attempts, string? issue = null)
    {
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE outbox SET state=$state,next_attempt=$next,attempts=$attempts WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$state", state);
        cmd.Parameters.AddWithValue("$next", nextAttempt);
        cmd.Parameters.AddWithValue("$attempts", attempts);
        cmd.ExecuteNonQuery();
        using var detail = db.CreateCommand(); detail.Transaction = tx;
        detail.CommandText = "INSERT INTO delivery_status(id,updated_at,issue) VALUES($id,$time,$issue) ON CONFLICT(id) DO UPDATE SET updated_at=excluded.updated_at,issue=excluded.issue";
        detail.Parameters.AddWithValue("$id", id); detail.Parameters.AddWithValue("$time", DateTimeOffset.UtcNow.ToString("O")); detail.Parameters.AddWithValue("$issue", (object?)issue ?? DBNull.Value);
        detail.ExecuteNonQuery(); tx.Commit();
    }
    public void ResumeAuthorization() => Execute("UPDATE delivery_status SET issue=NULL WHERE id IN (SELECT id FROM outbox WHERE state='auth_blocked'); UPDATE outbox SET state='pending',next_attempt=0 WHERE state='auth_blocked';");
    public static StatisticsJournal OpenExisting(string path)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly }.ToString());
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT data FROM metadata WHERE id=1";
        var state = JsonNode.Parse((string)cmd.ExecuteScalar()!)!;
        return new(path, (string)state["collector"]!, (string)state["generation"]!);
    }
    public void Dispose() => db.Dispose();
}
