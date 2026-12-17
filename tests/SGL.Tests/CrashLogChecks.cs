using SGL.Core;

static class CrashLogChecks
{
    public static void Run(Action<bool,string> check)
    {
        const string version = "0.6.11";
        const string normal = """
            [2026.12.16-06.24.18:779][748]LogExit: Game engine shut down
            [2026.12.16-06.24.19:302][748]LogSentrySdk: handing control over to crashpad
            [2026.12.16-06.24.19:302][748]LogNet: Error: Fatal error: chat text
            LogChat: LogWindows: Error: Unhandled Exception: EXCEPTION_ACCESS_VIOLATION
            """;
        foreach (int code in new[] { 0, 1, -1, unchecked((int)0xC000013A) })
            check(CrashLog.Game(code,normal,version)==null,"Normal shutdown, chat or forced close counted as a crash");
        var native = CrashLog.Game(unchecked((int)0xC0000005),"",version)!;
        check((string?)native["code"]=="C0000005" && (string?)native["log"]![0]=="exit","Native crash without a log was missed");
        string log = """
            [2026.12.16-06.24.18:779][  9]LogWindows: Error: === Critical error: ===
            LogWindows: Error: Unhandled Exception: EXCEPTION_ACCESS_VIOLATION reading address 0xF00D
            LogWindows: Error: [Callstack] 0x12345 UE4SS.dll!PrivateFn C:\Users\private\foo.cpp
            LogNet: Error: Lobby ABC123 Bearer secret
            """;
        var report=CrashLog.Game(1,log,version)!;
        var text=report.ToJsonString();
        check(text.Contains("access-violation") && text.Contains("UE4SS.dll") && !text.Contains("Private") && !text.Contains("ABC123") && !text.Contains("Bearer") && !text.Contains("F00D"),"Splitgate log was not safely projected");
        var many=CrashLog.Game(1,log+string.Concat(Enumerable.Repeat("\nLogNet: Error: noise",200)),version)!;
        check(many["log"]!.AsArray().Count<=24 && many.ToJsonString().Contains("UE4SS.dll"),"Repeated errors crowded out the faulting module");
        var managed=CrashLog.Application(new InvalidOperationException("Bearer secret",new IOException(@"C:\Users\private")),"sgl-startup",version).ToJsonString();
        check(managed.Contains("InvalidOperationException") && managed.Contains("IOException") && !managed.Contains("secret") && !managed.Contains("private"),"Exception messages leaked into SGL report");
        var path=Path.GetTempFileName();
        try
        {
            File.WriteAllText(path,new string('x',200000)+"\n"+log);
            check(CrashLog.ReadTail(path,DateTimeOffset.UtcNow.AddDays(1))=="","Used a stale log");
            string tail=CrashLog.ReadTail(path,DateTimeOffset.UtcNow.AddDays(-1));
            check(tail.Length<=131072 && CrashLog.Game(1,tail,version)!=null,"Truncated log missed fatal error");
        }
        finally { File.Delete(path); }
    }
}
