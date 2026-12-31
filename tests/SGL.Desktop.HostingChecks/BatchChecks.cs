using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SGL.Core;
using SGL.Desktop;

static partial class HostingDesktopChecks
{
    sealed class UploadFixture : HttpMessageHandler
    {
        public readonly Dictionary<string, JsonObject> Items = [];
        bool failOnce = true;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            static HttpResponseMessage Reply(JsonObject body) => new(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString()) };
            string path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Put)
            {
                Check(request.Headers.Authorization == null, "Upload leaked session token");
                return Reply(new());
            }
            if (path == "/health") return Reply(new() { ["features"] = new JsonArray("mapTags","reuseMapRevision","mapPacks") });
            if (path == "/uploads") return Reply(new() { ["uploadId"]=Guid.NewGuid().ToString("N"),
                ["url"]="https://fixture.s3.us-west-2.amazonaws.com/upload", ["headers"]=new JsonObject() });
            if (request.Method == HttpMethod.Get && path.StartsWith("/items/")) return Reply(Items[path.Split('/')[2]]);
            Check(path == "/items" && request.Method == HttpMethod.Post, "Unexpected upload request " + path);
            var body = Json.Read(await request.Content!.ReadAsStringAsync(cancel)).AsObject();
            if (Items.Count == 1 && failOnce)
            {
                failOnce = false;
                return new(HttpStatusCode.BadRequest){Content=new StringContent("""{"error":"Fixture failure"}""")};
            }
            string id = Guid.NewGuid().ToString("N"), rev = Guid.NewGuid().ToString("N");
            body["id"]=id; body["latestRevisionId"]=rev; Items.Add(id,body);
            return Reply(new() { ["itemId"]=id, ["revisionId"]=rev });
        }
    }
    static async Task CheckBatchPublishing(string folder, string cloud)
    {
        var w = new MainWindow(["--data", folder, "--cloud-save", cloud, "--no-update", "--no-mod-refresh","--no-host-reconnect"]);
        using var http = new UploadFixture();
        Set(w,"sharingTransport",http);
        var session = Call(w,"Session",Get<string>(w,"LibraryRoot"))!;
        Call(session,"Save",new JsonObject { ["user"]=new JsonObject {["id"]="fixture",["displayName"]="Host"},
            ["token"]="fixture-token",["expiresAt"]=DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds() });
        SavedMap Map(string name)
        {
            string path = Path.Combine(folder,name+".bin");
            using(var zip=ZipFile.Open(path,ZipArchiveMode.Create))
            {
                using(var writer=new StreamWriter(zip.CreateEntry("World.cf1047").Open()))writer.Write(name);
                using(var writer=new StreamWriter(zip.CreateEntry("info.json").Open()))writer.Write(new JsonObject{["name"]=name,["author"]="Creator"}.ToJsonString());
            }
            return new(Guid.NewGuid().ToString(),name,"Creator",path,Json.Hash(File.ReadAllBytes(path)));
        }
        SavedMode Mode(string name)
        {
            var mode = Configuration.New("tdm");mode["Options"]!["CustomName"]=name;
            return new(Guid.NewGuid().ToString(),name,mode,"","");
        }
        var snapshot = new GameSnapshot("",new(),[Mode("First"),Mode("Second")]){Maps=[Map("A"),Map("B")]};
        Set(w,"store",new GameStore(cloud,()=>false));Set(w,"snapshot",snapshot);
        Call(w,"FilterInstalledMaps");
        Control<ListBox>(w,"InstalledMaps").SelectAll();
        Call(w,"ShareInstalledMap",w,new RoutedEventArgs());
        var kind=Control<ComboBox>(w,"PublishKind");
        var maps=Control<ListBox>(w,"UploadMaps");
        var modes=Control<ListBox>(w,"UploadModes");
        Check(kind.SelectedIndex==3 && maps.SelectedItems.Count==2 && modes.SelectedItems.Count==0,"Installed selection was lost");
        modes.SelectAll();
        Check(Control<Button>(w,"ExportUpload").Visibility==Visibility.Collapsed,"Batch offered a single-file export");
        Task Publish(bool consent=true)=>(Task)Call(w,"PublishContent",CancellationToken.None,(Func<string,bool>)(_=>consent))!;
        await Publish(false);
        Check(http.Items.Count==0,"Canceled batch created an upload");
        await Publish();
        Check(http.Items.Count==1 && Control<TextBlock>(w,"LibraryStatus").Text.Contains("Fixture failure"),"Partial upload failure was hidden");
        await Publish();
        Check(http.Items.Count==4 && http.Items.Values.Count(x=>(string?)x["kind"]=="mode")==2,"Retry duplicated maps or lost modes");
        Check(http.Items.Values.All(x=>(string?)x["visibility"]=="private"),"Private uploads changed visibility");
        kind.SelectedIndex=4;
        maps.SelectedItems.RemoveAt(1);
        Check(!Control<Button>(w,"SubmitUpload").IsEnabled,"One-map pack enabled");
        maps.SelectAll();
        Control<TextBox>(w,"PublishTitle").Text="Test pack";
        await Publish();
        var pack=http.Items.Values.Single(x=>(string?)x["kind"]=="mapPack");
        Check(http.Items.Count==5 && pack["content"]!["maps"]!.AsArray().Count==2,"Pack did not reuse the two existing maps");
        foreach(var pin in pack["content"]!["maps"]!.AsArray())
        {
            var item=http.Items[(string)pin!["itemId"]!];
            Check((string?)item["kind"]=="map" && (string?)item["latestRevisionId"]==(string?)pin["revisionId"],"Wrong revision in map pack");
        }
        // Measure the real publish view off-screen without starting the window's live services.
        var root = (FrameworkElement)w.Content;
        w.Content = null;
        var render = new Border { Child=root, Background=(Brush)new BrushConverter().ConvertFromString("#10152B")! };
        System.Windows.Documents.TextElement.SetForeground(render,Brushes.White);
        System.Windows.Documents.TextElement.SetFontSize(render,14);
        render.Measure(new Size(1100,780));render.Arrange(new Rect(0,0,1100,780));render.UpdateLayout();
        await Dispatcher.Yield(DispatcherPriority.Background);render.UpdateLayout();
        Check(maps.ActualWidth>300 && Control<StackPanel>(w,"UploadModeList").Visibility==Visibility.Collapsed,
            "Map pack picker is not usable at compact window size");
        if (Environment.GetEnvironmentVariable("SGL_RENDER_UPLOAD_FIXTURE")=="1")
        {
            var bitmap=new RenderTargetBitmap(1100,780,96,96,PixelFormats.Pbgra32);bitmap.Render(render);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
            Directory.CreateDirectory("artifacts");
            using var file=File.Create("artifacts/map-pack-editor.png");png.Save(file);
        }
        Call(session,"Clear");w.Close();
    }
}
