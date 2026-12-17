using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SGL.Core;

/// <summary>Produce a small diagnostic log from known symbols. Never copy raw text.</summary>
public static class CrashLog
{
    static JsonObject Report(string source, int code, string version, IEnumerable<string> log) => new()
    {
        ["id"] = Guid.NewGuid().ToString("N"), ["occurredAt"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        ["version"] = version, ["source"] = source, ["code"] = code.ToString("X8"),
        ["log"] = new JsonArray(log.Take(24).Select(s => (JsonNode)JsonValue.Create(s)!).ToArray())
    };

    public static JsonObject Application(Exception error, string source, string version)
    {
        var lines = new List<string>();
        for (Exception? e = error; e != null && lines.Count < 24; e = e.InnerException)
        {
            string type = e.GetType().FullName ?? "";
            lines.Add("type:" + (Regex.IsMatch(type, @"\A(?:System|Microsoft|SGL)\.[A-Za-z0-9_.<>+\x60]{1,130}\z") ? type : "Exception"));
            foreach (var frame in new StackTrace(e, false).GetFrames())
            {
                var method = frame.GetMethod();
                var name = method?.DeclaringType?.FullName + "." + method?.Name;
                if (Regex.IsMatch(name, @"\ASGL\.[A-Za-z0-9_.<>+\x60]{1,150}\z"))
                    lines.Add("at:" + name);
                if (lines.Count >= 24) break;
            }
        }
        return Report(source, error.HResult, version, lines);
    }

    static readonly Regex EngineLine = new(
        @"^(?:\[[0-9.:\- ]+\]\[ *[0-9]+\])?(LogWindows|LogOutputDevice|LogD3D12RHI|LogRHI|LogMemory|LogCore|LogEngine|LogRenderer|LogStreaming|LogNet|LogLua): (Error|Fatal): *(.*)$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    static readonly string[] Modules = ["PortalWars2-Win64-Shipping.exe", "UE4SS.dll", "KERNELBASE.dll", "ntdll.dll", "D3D12Core.dll", "dxgi.dll", "nvwgf2umx.dll"];

    public static JsonObject? Game(int exitCode, string tail, string version)
    {
        // An ordinary quit also mentions crashpad. Neither that nor an arbitrary
        // non-zero process exit (including Task Manager) proves a crash.
        var lines = new List<string>();
        string? signal = null;
        // A single stack trace can contain hundreds of LogWindows errors.
        // Keep the first occurrence of each category and module.
        void Add(string line)
        {
            if (!lines.Contains(line)) lines.Add(line);
        }
        foreach (string raw in tail.Split('\n'))
        {
            if (raw.Length > 4096) continue;
            var match = EngineLine.Match(raw);
            if (!match.Success) continue;
            string category = match.Groups[1].Value, severity = match.Groups[2].Value;
            string message = match.Groups[3].Value.Trim();
            Add(category + ":" + severity);
            if (severity == "Fatal") signal ??= "fatal";
            if (category is not ("LogWindows" or "LogOutputDevice" or "LogD3D12RHI" or "LogMemory" or "LogRHI")) continue;
            if (message.StartsWith("Unhandled Exception: EXCEPTION_ACCESS_VIOLATION", StringComparison.OrdinalIgnoreCase)) signal = "access-violation";
            else if (message.StartsWith("Unhandled Exception:", StringComparison.OrdinalIgnoreCase)) signal ??= "unhandled";
            else if (message.StartsWith("Fatal error:", StringComparison.OrdinalIgnoreCase)) signal ??= "fatal";
            else if (message.StartsWith("Assertion failed:", StringComparison.OrdinalIgnoreCase)) signal = "assertion";
            else if (message.StartsWith("=== Critical error:", StringComparison.OrdinalIgnoreCase)) signal ??= "critical";
            else if (message.StartsWith("GPU Crash", StringComparison.OrdinalIgnoreCase)) signal = "gpu-crash";
            else if (message.StartsWith("Ran out of memory", StringComparison.OrdinalIgnoreCase)) signal = "out-of-memory";
            if (message.StartsWith("[Callstack]", StringComparison.Ordinal))
                foreach (string module in Modules)
                    if (message.Contains(module, StringComparison.OrdinalIgnoreCase)) { Add(module); break; }
        }
        if (signal == null && (uint)exitCode is 0xC0000005 or 0xC000001D or 0xC0000094 or 0xC00000FD or 0xC0000374 or 0xC0000409 or 0xE06D7363 or 0x80000003)
            signal = "exit";
        return signal == null ? null : Report("splitgate", exitCode, version, lines.Prepend(signal));
    }

    public static string ReadTail(string path, DateTimeOffset started)
    {
        try
        {
            if (File.GetLastWriteTimeUtc(path) < started.UtcDateTime) return "";
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long length = file.Length;
            byte[] tail = new byte[Math.Min(131072, length)];
            file.Position = length - tail.Length;
            int count = file.ReadAtLeast(tail, tail.Length, false);
            string text = Encoding.UTF8.GetString(tail, 0, count);
            // A partial first line might be user content instead of an engine prefix.
            return length == tail.Length ? text : text.Contains('\n') ? text[(text.IndexOf('\n') + 1)..] : "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return ""; }
    }
}
