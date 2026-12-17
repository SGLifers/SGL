using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using SGL.Desktop;

internal sealed class DiagnosticChecks : HttpMessageHandler
{
    readonly ConcurrentQueue<(string? token, string path, string json)> requests = new();
    bool offline;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
    {
        requests.Enqueue((request.Headers.Authorization?.Parameter, request.RequestUri!.AbsolutePath,
            await request.Content!.ReadAsStringAsync(cancellation)));
        if (offline && request.RequestUri.AbsolutePath.EndsWith("/crash")) throw new HttpRequestException("offline");
        return new(HttpStatusCode.OK) { Content = new StringContent("{\"accepted\":true}") };
    }

    public static async Task Run(string data, Action<bool,string> check)
    {
        const string root = "https://diagnostics.example.test";
        var session = new SharingSession(Path.Combine(data, "Session", "sharing.bin"), root);
        string folder = Path.Combine(data, "Diagnostics");
        void SignIn(char actor) => session.Save(new JsonObject { ["token"] = "token-" + actor,
            ["expiresAt"] = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds(), ["user"] = new JsonObject { ["id"] = new string(actor,32) } });
        using var http = new DiagnosticChecks();
        using (var first = new ClientDiagnostics(data,root,http))
        {
            await first.Refresh();
            first.Capture(new Exception("secret"), "sgl-fatal");
            check(http.requests.IsEmpty && !Directory.Exists(folder),"Signed-out client generated diagnostic data");
            SignIn('a');
            await first.Refresh();
            await first.Refresh();
            check(http.requests.Count == 1 && http.requests.Single().json.Contains(ClientDiagnostics.Version),"Session announcement repeated or lacked a version");
            first.Capture(new IOException("secret"), "sgl-fatal");
            check(!File.ReadAllText(Directory.GetFiles(folder,"*.report").Single()).Contains("IOException"),"Local queue is plaintext");
        }
        SignIn('b');
        using (var second = new ClientDiagnostics(data,root,http))
        {
            await second.Refresh();
            check(http.requests.All(x=>x.path=="/diagnostics/session"),"Retried a report as another account");
            SignIn('a');
            http.offline = true;
            await second.Refresh();
            check(Directory.GetFiles(folder,"*.report").Length==1,"Offline report was lost");
        }
        http.offline = false;
        using (var third = new ClientDiagnostics(data,root,http))
        {
            await third.Refresh();
            var sent=http.requests.Where(x=>x.path=="/diagnostics/crash").ToArray();
            check(sent.Length==2 && sent[0]==sent[1] && sent[0].token=="token-a" && !sent[0].json.Contains("secret") && Directory.GetFiles(folder,"*.report").Length==0,"Retry lost identity, leaked private data or failed to acknowledge");
            third.Capture(new InvalidOperationException("test"),"sgl-ui");
            for (int i=0; i<100 && !http.requests.Any(x=>x.json.Contains("sgl-ui")); i++) await Task.Delay(30);
            check(http.requests.Count(x=>x.json.Contains("sgl-ui"))==1,"Recoverable error did not upload immediately");
            for (int i=0; i<12; i++) third.Capture(new Exception("test"),"sgl-startup");
            check(Directory.GetFiles(folder,"*.report").Length==10,"Local queue was not bounded");
            third.SetEnabled(false);
            check(Directory.GetFiles(folder,"*.report").Length==0,"Disabling reports retained pending files");
        }
        using var disabled = new ClientDiagnostics(data,root,http);
        await disabled.Refresh();
        disabled.Capture(new Exception("private"),"sgl-fatal");
        check(!disabled.Enabled && !Directory.GetFiles(folder,"*.report").Any(),"Opt-out did not survive restart");
    }
}
