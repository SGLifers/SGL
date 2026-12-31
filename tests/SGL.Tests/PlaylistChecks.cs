using System.Net;
using System.Text.Json.Nodes;
using SGL.Core;

static class PlaylistChecks
{
    sealed class FakeLibrary(byte[] definition) : HttpMessageHandler
    {
        public bool WrongHash;
        public bool SentTokenToStorage;
        public override string ToString() => "Playlist test";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "test.s3.us-west-2.amazonaws.com")
            {
                SentTokenToStorage = request.Headers.Authorization != null;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(definition) });
            }
            if (uri.Host != "service.example" || request.Headers.Authorization?.Scheme != "Bearer")
                throw new Exception("Unexpected request");
            var descriptor = new JsonObject {
                ["item"] = new JsonObject { ["id"]=Id, ["kind"]="playlist" },
                ["revision"] = new JsonObject { ["id"]=Rev, ["itemId"]=Id },
                ["download"] = new JsonObject { ["size"]=definition.Length, ["sha256"]=WrongHash?"bad":Json.Hash(definition),
                    ["url"]="https://test.s3.us-west-2.amazonaws.com/blobs/playlist/test.json" }
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content=new StringContent(descriptor.ToJsonString()) });
        }
    }
    static readonly string Id = new('a',32), Rev = new('b',32);
    public static async Task Run(Action<bool,string> check)
    {
        var item = new LibraryItem(new JsonObject { ["id"]=Id,["latestRevisionId"]=Rev,["kind"]="playlist" });
        var shared = SharedPlaylist.Create("Original",HostingRotation.Defaults()["Original"],new("",new JsonObject(),[]));
        var update = shared.Publication(false,item);
        check((string?)update["expectedRevisionId"]==Rev && (string?)update["visibility"]=="private","Missing playlist revision guard");
        using var fake = new FakeLibrary(shared.Bytes());
        using var client = new LibraryClient("https://service.example","fixture",fake);
        var saved = await client.DownloadPlaylist(item,default);
        check(saved.Name=="Original" && saved.Playlist.Gamemodes.SequenceEqual(shared.Playlist.Gamemodes),"Downloaded playlist changed");
        check(!fake.SentTokenToStorage,"Leaked a library token to playlist storage");
        fake.WrongHash = true;
        try { await client.DownloadPlaylist(item,default); throw new Exception("Bad playlist checksum accepted"); }
        catch(InvalidDataException) { }
    }
}
