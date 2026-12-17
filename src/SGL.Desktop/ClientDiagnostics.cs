using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SGL.Core;

namespace SGL.Desktop;

// No network work on the exception thread. Bind each queued report to its
// original account and service, even across upgrades and account switches.
internal sealed class ClientDiagnostics : IDisposable
{
    internal static readonly string Version = typeof(App).Assembly.GetName().Version!.ToString(3);
    readonly string root, folder, disabledFile;
    readonly SharingSession session;
    readonly HttpMessageHandler? transport;
    readonly Lock sync = new();
    readonly SemaphoreSlim sending = new(1);
    CancellationTokenSource lifetime = new();
    string? user, token;
    bool pendingSession, disposed;
    Process? game;
    DateTimeOffset observedStart;
    DateTime retryAt;
    public bool Enabled { get; private set; }

    public ClientDiagnostics(string data, string root, HttpMessageHandler? transport = null)
    {
        this.root = root;
        this.transport = transport;
        folder = Path.Combine(data, "Diagnostics");
        session = new(Path.Combine(data, "Session", "sharing.bin"), root);
        disabledFile = Path.Combine(folder, "disabled");
        Enabled = !File.Exists(disabledFile);
    }

    public void SetEnabled(bool enabled)
    {
        lock (sync)
        {
            if (disposed) return;
            if (enabled) File.Delete(disabledFile);
            else Json.Atomic(disabledFile, "disabled");
            Enabled = enabled;
            if (!enabled)
            {
                CancelPending();
                foreach (var file in Directory.EnumerateFiles(folder, "*.report")) File.Delete(file);
            }
        }
    }

    void CancelPending()
    {
        lifetime.Cancel();
        lifetime.Dispose();
        lifetime = new();
        game?.Dispose();
        game = null;
    }

    public Task Refresh()
    {
        try
        {
            var stored = session.Load();
            string? actor = (string?)stored?["user"]?["id"], bearer = (string?)stored?["token"];
            lock (sync)
            {
                if (disposed) return Task.CompletedTask;
                if (user != actor || token != bearer)
                {
                    CancelPending();
                    user = actor; token = bearer;
                    pendingSession = true;
                    retryAt = DateTime.MinValue;
                }
                if (DateTime.UtcNow < retryAt) return Task.CompletedTask;
                retryAt = DateTime.UtcNow.AddMinutes(5);
                return Schedule();
            }
        }
        catch { return Task.CompletedTask; }
    }

    Task Schedule()
    {
        if (disposed || !LibraryClient.ValidId(user) || string.IsNullOrEmpty(token)) return Task.CompletedTask;
        if (!pendingSession && (!Enabled || !Directory.Exists(folder))) return Task.CompletedTask;
        var actor = user!;
        var bearer = token;
        var cancel = lifetime.Token;
        return Task.Run(async () =>
        {
            try
            {
                await sending.WaitAsync(cancel);
                try { await Send(actor, bearer, cancel); }
                finally { sending.Release(); }
            }
            catch { /* Offline or closing. Retry on a later refresh. */ }
        });
    }

    byte[] Entropy(string actor) => SHA256.HashData(Encoding.UTF8.GetBytes(root.TrimEnd('/') + "/" + actor));

    async Task Send(string actor, string bearer, CancellationToken cancel)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        using var client = new LibraryClient(root, bearer, transport);
        bool announce;
        lock (sync) announce = pendingSession;
        if (announce)
        {
            var result = await client.Send("diagnostics/session", new JsonObject { ["version"] = Version }, deadline.Token);
            lock (sync)
                if (!cancel.IsCancellationRequested && (bool?)result["accepted"] == true) pendingSession = false;
        }
        lock (sync) if (!Enabled || cancel.IsCancellationRequested || !Directory.Exists(folder)) return;
        foreach (var file in Directory.EnumerateFiles(folder, "*.report").Order())
        {
            deadline.Token.ThrowIfCancellationRequested();
            var info = new FileInfo(file);
            if (info.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-7)) { File.Delete(file); continue; }
            if (!info.Name.StartsWith(actor + "-", StringComparison.Ordinal) || info.Length > 32768) continue;
            try
            {
                byte[] data = ProtectedData.Unprotect(Convert.FromBase64String(File.ReadAllText(file)), Entropy(actor), DataProtectionScope.CurrentUser);
                var report = Json.Read(Encoding.UTF8.GetString(data)).AsObject();
                var result = await client.Send("diagnostics/crash", report, deadline.Token);
                if ((bool?)result["accepted"] != true) return;
            }
            catch (LibraryException e) when (e.Status == HttpStatusCode.BadRequest) { }
            catch (Exception e) when (e is CryptographicException or FormatException or System.Text.Json.JsonException) { }
            File.Delete(file);
        }
    }

    public void Capture(Exception error, string source)
    {
        try
        {
            lock (sync)
            {
                if (disposed || !Enabled || !LibraryClient.ValidId(user)) return;
                Queue(CrashLog.Application(error, source, Version), source == "sgl-ui");
            }
        }
        catch { /* Do not mask the original exception. */ }
    }

    void Queue(JsonObject report, bool flush)
    {
        Directory.CreateDirectory(folder);
        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(report.ToJsonString()), Entropy(user!), DataProtectionScope.CurrentUser);
        string path = Path.Combine(folder, $"{user}-{report["id"]}.report");
        Json.Atomic(path, Convert.ToBase64String(bytes));
        foreach (var file in new DirectoryInfo(folder).GetFiles("*.report").OrderByDescending(f => f.LastWriteTimeUtc).Skip(10))
            file.Delete();
        if (flush) _ = Schedule();
    }

    // Reuse the verified game session. Read the log only on exit, never per frame.
    public void Observe(StatisticsGameSession observed, string path)
    {
        lock (sync)
        {
            if (disposed || !Enabled || !LibraryClient.ValidId(user) || game != null && observedStart == observed.StartedAt) return;
            game?.Dispose();
            game = null;
            try
            {
                var process = Process.GetProcessById(observed.ProcessId);
                game = process;
                if (process.StartTime.ToUniversalTime() != observed.StartedAt.UtcDateTime)
                { process.Dispose(); game = null; return; }
                observedStart = observed.StartedAt;
                process.Exited += (_, _) => OnGameExit(process, observed.StartedAt, path);
                process.EnableRaisingEvents = true;
            }
            catch { game?.Dispose(); game = null; }
        }
    }

    void OnGameExit(Process process, DateTimeOffset started, string path)
    {
        try
        {
            int code = process.ExitCode;
            var report = CrashLog.Game(code, CrashLog.ReadTail(path, started), Version);
            lock (sync)
            {
                if (game != process) return;
                game = null;
                if (report != null && !disposed && Enabled) Queue(report, true);
            }
        }
        catch { /* A game exit must never disrupt SGL. */ }
        finally { process.Dispose(); }
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            CancelPending();
            lifetime.Dispose();
        }
    }
}
