using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using SGL.Core;
namespace SGL.Desktop;

public partial class MainWindow
{
    sealed record PublishSource(string Id, string Name, string Kind, byte[] Data, JsonObject Attribution, string[] Tags);
    PublishSource LocalModeSource(LocalShareSource? selected = null)
    {
        selected ??= PublishMode.SelectedItem as LocalShareSource;
        if (selected == null)
            throw new InvalidOperationException("Choose a local gamemode.");
        JsonObject value;
        string id;
        if (selected.Id == "__editor__")
        {
            EnsureValid();
            value = Configuration.Clone(payload!);
            id = selectedId ?? editorShareId;
        }
        else
        {
            var saved = snapshot?.Modes.SingleOrDefault(m => m.Id == selected.Id) ?? throw new IOException("Refresh the saved gamemodes first.");
            value = Configuration.Clone(saved.Payload);
            id = saved.Id;
        }
        Modes.Validate(Configuration.Wrapped(value));
        return new(id, Configuration.Name(value), "mode", Encoding.UTF8.GetBytes(value.ToJsonString()), SourceAttribution("mode", id), []);
    }
    PublishSource LocalMapSource(SavedMap? map = null)
    {
        map ??= PublishMap.SelectedItem as SavedMap ?? throw new InvalidOperationException("Choose a local map.");
        if (store == null || snapshot == null || !snapshot.Maps.Any(m => m.Id == map.Id))
            throw new IOException("Refresh the save folder first.");
        if (new FileInfo(map.ArchivePath).Length > Maps.MaximumArchive)
            throw new InvalidDataException("Map exceeds 128 MB.");
        byte[] bytes = File.ReadAllBytes(map.ArchivePath);
        if (Json.Hash(bytes) != map.ArchiveHash)
            throw new IOException("This map changed after Refresh. Refresh before publishing.");
        Maps.Inspect(bytes);
        var attribution = SourceAttribution("map", map.Id);
        if (attribution.Count == 0)
            attribution["credits"] = map.Author;
        var tags = TagStore.Read().GetValueOrDefault(map.Id) ?? [];
        attribution["tags"] = SharedTags.Array(tags);
        return new(map.Id, map.Name, "map", bytes, attribution, tags);
    }
    JsonObject SourceAttribution(string kind, string localId)
    {
        var origin = SharedState.OriginForLocal(LibraryRoot, kind, localId) ?? SharedState.OriginForLocal("offline", kind, localId);
        return origin?["attribution"] is JsonObject attribution ? Configuration.Clone(attribution) : new();
    }
    static string PortableId(string kind, string id) => Guid.TryParse(id, out var parsed) ? parsed.ToString("N") : Json.Hash(Encoding.UTF8.GetBytes(kind + ":" + id))[..32].ToLowerInvariant();
    void LibraryExportLocal(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (ShareKind == "batch") throw new InvalidOperationException("Select Map pack to export multiple maps.");
        var sources = ShareKind == "mapPack" ? UploadChoices(ShareKind).Select(c => c.Read()).ToArray() : ShareKind == "bundle" ? new[] { LocalMapSource(), LocalModeSource() } : new[] { ShareKind == "map" ? LocalMapSource() : LocalModeSource() };
        var entries = sources.Select(s => new SharedEntry(PortableId(s.Kind, s.Id), SharedTags.PublicationHash(s.Data, s.Tags)[..32].ToLowerInvariant(), s.Kind, s.Name, s.Data, s.Attribution)).ToArray();
        SaveSharedPackage(new(PublishTitle.Text.Trim().Length == 0 ? sources[0].Name : PublishTitle.Text.Trim(), entries));
    });
    async void LibraryPublish(object sender, RoutedEventArgs e) => await LibraryWork(cancel => PublishContent(cancel, Confirm));
    async Task PublishContent(CancellationToken cancel, Func<string, bool> confirm)
    {
        using var client = SharingClient();
        var user = Session(client.Root.AbsoluteUri).Load()?["user"]?.AsObject() ?? throw new InvalidOperationException("Sign in with Discord before publishing.");
        string kind = ShareKind, visibility = (string)((ComboBoxItem)PublishVisibility.SelectedItem).Tag, action = (string)((ComboBoxItem)PublishAction.SelectedItem).Tag;
        string title = PublishTitle.Text.Trim(), description = PublishDescription.Text.Trim(), credits = PublishCredits.Text.Trim(), note = PublishNote.Text.Trim();
        bool multi = kind is "batch" or "mapPack";
        if (kind == "batch") { action = "new"; title = "Separate uploads"; }
        if (title.Length is < 1 or > 120 || note.Length == 0)
            throw new InvalidDataException("Enter a title and change note before publishing.");
        var choices = multi ? UploadChoices(kind) : [];
        var sources = multi ? Array.Empty<PublishSource>() : kind == "bundle" ? new[] { LocalMapSource(), LocalModeSource() } : new[] { kind == "map" ? LocalMapSource() : LocalModeSource() };
        if (sources.Any(s => s.Kind == "map") || choices.Any(c => c.Kind == "map"))
        {
            var health = await client.Send("health", cancel: cancel);
            if (health["features"] is not JsonArray features || !features.Any(f => (string?)f == "mapTags") || !features.Any(f => (string?)f == "reuseMapRevision"))
                throw new InvalidOperationException("This sharing service needs an update to support map tags. Portable package export works offline.");
            if (kind == "mapPack" && !features.Any(f => (string?)f == "mapPacks"))
                throw new InvalidOperationException("This sharing service needs a map pack update. You can still export a local pack.");
        }
        var selected = publishingParent ?? SelectedLibraryItem;
        var selectedRevision = publishingRevision ?? LibraryRevisions.SelectedItem as LibraryRevision;
        if (action != "new" && (selected == null || selected.Kind != kind || selectedRevision == null))
            throw new InvalidOperationException("Choose a publication of the same type first.");
        if (action == "update" && selected!.OwnerId != (string?)user["id"])
            throw new InvalidOperationException("Only the publisher can add revisions. Choose My own version for another creator’s item.");
        string summary = multi ? string.Join("\n", choices.Select(c => $"• {c.Name} ({c.Kind})")) : string.Join("\n", sources.Select(s => "• " + s.Name + " (" + s.Kind + ")" + (s.Tags.Length > 0 ? " · Tags: " + string.Join(", ", s.Tags) : "")));
        string details = kind switch
        {
            "mapPack" => "Every map is shared individually at this visibility. The pack pins these versions.",
            "batch" => "Each selection is shared as a separate item.",
            "bundle" => "The map and mode are published as needed and paired at exact revisions.",
            _ => "The selected content and credits will be uploaded."
        };
        if (multi) details += " Unchanged uploads are reused. Changed uploads at the same visibility receive new revisions.";
        if (!confirm($"Publish “{title}” as {visibility}?\n\n{summary}\n\nPublished by {user["displayName"]}\n{note}\n\n{details}"))
            return;
        LibraryStatus.Text = "Publishing selected content…";
        string publicationScope = client.Root.AbsoluteUri + "#" + (string)user["id"]!;
        JsonObject Form(string itemTitle, string[] tags) => new()
        {
            ["requestId"] = Guid.NewGuid().ToString("N"),
            ["title"] = itemTitle,
            ["description"] = description,
            ["credits"] = credits,
            ["changeNote"] = note,
            ["visibility"] = visibility,
            ["tags"] = SharedTags.Array(tags)
        };
        async Task<JsonObject> Content(PublishSource source)
        {
            return source.Kind == "mode" ? new JsonObject { ["payload"] = Json.Read(Encoding.UTF8.GetString(source.Data)) } : new JsonObject { ["uploadId"] = await client.UploadMap(source.Data, cancel) };
        }
        async Task<JsonObject> PublishAsset(PublishSource source, bool bundleDependency)
        {
            var previous = SharedState.Published(publicationScope, source.Kind, source.Id);
            JsonObject form = Form(bundleDependency ? source.Name : title, source.Tags);
            form["kind"] = source.Kind;
            string? updateId = null;
            if (multi && kind == "mapPack") { form["description"] = ""; form["credits"] = ""; }
            if (bundleDependency && previous != null)
            {
                var publishedItem = await client.Item((string)previous["itemId"]!, cancel);
                string currentVisibility = (string)publishedItem.Json["visibility"]!;
                bool compatible = visibility == "private" || visibility == "unlisted" && currentVisibility != "private" || visibility == "public" && currentVisibility == "public";
                // Never update a public item when the host chooses a private collection.
                if (multi) compatible = currentVisibility == visibility;
                if ((string?)previous["contentHash"] == SharedTags.PublicationHash(source.Data, source.Tags) && compatible)
                    return new JsonObject { ["itemId"] = (string)previous["itemId"]!, ["revisionId"] = (string)previous["revisionId"]! };
                if (compatible)
                {
                    updateId = publishedItem.Id;
                    form["expectedRevisionId"] = (string)previous["revisionId"]!;
                    form["visibility"] = currentVisibility;
                }
                else
                    form["forkOf"] = new JsonObject { ["itemId"] = (string)previous["itemId"]!, ["revisionId"] = (string)previous["revisionId"]! };
            }
            else if (!bundleDependency && action == "update")
            {
                updateId = selected!.Id;
                form["expectedRevisionId"] = selected.LatestRevisionId;
            }
            else
            {
                if (!bundleDependency && action == "fork")
                    form["forkOf"] = new JsonObject { ["itemId"] = selected!.Id, ["revisionId"] = selectedRevision!.Id };
                else if (source.Attribution["item"] is JsonObject parent && source.Attribution["revision"] is JsonObject original && LibraryClient.ValidId((string?)parent["id"]) && LibraryClient.ValidId((string?)original["id"]))
                    form["forkOf"] = new JsonObject { ["itemId"] = (string)parent["id"]!, ["revisionId"] = (string)original["id"]! };
                if (source.Attribution["item"]?["source"] is JsonValue url)
                    form["source"] = url.DeepClone();
            }
            if (string.IsNullOrEmpty((string?)form["credits"]))
                form["credits"] = (string?)source.Attribution["item"]?["credits"] ?? (string?)source.Attribution["credits"] ?? "";
            if (source.Kind == "map" && updateId != null)
            {
                string previousRevision = (string)form["expectedRevisionId"]!;
                var descriptor = await client.Send($"items/{updateId}/revisions/{previousRevision}", cancel: cancel);
                form["content"] = string.Equals((string?)descriptor["revision"]?["content"]?["sha256"], Json.Hash(source.Data), StringComparison.OrdinalIgnoreCase)
                    ? new JsonObject { ["reuseRevisionId"] = previousRevision } : await Content(source);
            }
            else form["content"] = await Content(source);
            var result = await client.Send(updateId == null ? "items" : $"items/{updateId}/revisions", form, cancel);
            SharedState.RecordPublication(publicationScope, source.Kind, source.Id, (string)result["itemId"]!, (string)result["revisionId"]!, SharedTags.PublicationHash(source.Data, source.Tags));
            return result;
        }
        static JsonObject Pin(JsonObject item) => new()
        {
            ["itemId"] = (string)item["itemId"]!, ["revisionId"] = (string)item["revisionId"]!
        };
        void InvalidateUploads()
        {
            foreach (var context in browseContexts.Values) context.Loaded = false;
        }
        var pins = new JsonArray();
        var packTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (multi)
        {
            string current = "";
            try
            {
                foreach (var choice in choices)
                {
                    cancel.ThrowIfCancellationRequested();
                    current = choice.Name;
                    LibraryStatus.Text = $"Publishing {pins.Count + 1} of {choices.Length} · {current}";
                    var source = choice.Read();
                    packTags.UnionWith(source.Tags);
                    pins.Add(Pin(await PublishAsset(source, true)));
                    InvalidateUploads();
                }
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (error is LibraryException { Status: System.Net.HttpStatusCode.Unauthorized })
                {
                    Session(client.Root.AbsoluteUri).Clear();
                    RefreshSharingAccount();
                }
                LibraryStatus.Text = $"Finished {pins.Count} of {choices.Length}. " +
                    (cancel.IsCancellationRequested ? "Canceled." : $"Stopped at {current}. {error.Message}") +
                    (kind == "mapPack" ? " The pack was not published." : "") + " Retry to reuse completed uploads.";
                return;
            }
            if (kind == "batch")
            {
                LibraryStatus.Text = $"{pins.Count} items published or reused. See My uploads in Maps and Gamemodes.";
                return;
            }
        }
        if (kind is "bundle" or "mapPack")
        {
            var form = Form(title, kind == "mapPack" ? packTags.Take(MapTags.MaximumTags).ToArray() : sources.Single(s => s.Kind == "map").Tags);
            form["kind"] = kind;
            if (kind == "mapPack")
            {
                LibraryStatus.Text = $"Saving pack with {pins.Count} maps…";
                form["content"] = new JsonObject { ["maps"] = pins };
            }
            else
            {
                var map = await PublishAsset(sources.Single(s => s.Kind == "map"), true);
                var mode = await PublishAsset(sources.Single(s => s.Kind == "mode"), true);
                form["content"] = new JsonObject { ["map"] = Pin(map), ["mode"] = Pin(mode) };
            }
            if (action == "update")
                form["expectedRevisionId"] = selected!.LatestRevisionId;
            if (action == "fork")
                form["forkOf"] = new JsonObject { ["itemId"] = selected!.Id, ["revisionId"] = selectedRevision!.Id };
            await client.Send(action == "update" ? $"items/{selected!.Id}/revisions" : "items", form, cancel);
        }
        else
            await PublishAsset(sources[0], false);
        LibraryStatus.Text = "Published. Your upload is available in My uploads.";
        InvalidateUploads();
    }
}
