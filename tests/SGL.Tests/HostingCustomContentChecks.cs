using System.Text.Json.Nodes;
using SGL.Core;

static class HostingCustomContentChecks
{
    public static void Run(Action<bool,string> check)
    {
        void Reject(Action action,string message){bool rejected=false;try{action();}catch(InvalidOperationException){rejected=true;}catch(InvalidDataException){rejected=true;}check(rejected,message);}
        var rotation=HostingRotation.Defaults()["Original"].Copy();
        var first=new SavedMap("ncs-test-portaltown","Portaltown","Author","","hash");var duplicate=first with{Id="ncs-test-portaltown-2",Author="Other author"};
        rotation.AddContent(["Sticky Fists KOTH"],[first,duplicate],"Custom maps");
        check(rotation.Assignments["Sticky Fists KOTH"].SequenceEqual(new[]{"Custom maps"}),"Imported mode was not linked to selected maps");
        check(rotation.MapLists["Custom maps"].Count==2&&rotation.MapReferences.Count==2,"Duplicate map names lost their separate identities");
        var selected=rotation.MapLists["Custom maps"].Select(n=>rotation.MapSelection(n,[first,duplicate])).ToArray();
        check(selected.Select(m=>m.FileId).ToHashSet().SetEquals(new[]{first.Id,duplicate.Id})&&selected.All(m=>m.Name=="Portaltown"),"Native selector used the display alias instead of the actual map name/identity");
        var restored=HostingRotation.Read(HostingRotation.Write(new(){["Custom"]=rotation}))["Custom"];
        check(restored.MapSelection(rotation.MapLists["Custom maps"][1],[first,duplicate]).FileId==duplicate.Id,"Map identity was lost after saving/restart");
        var renamed=first with{Name="Portaltown Revised"};
        check(restored.MapSelection("Portaltown",[renamed,duplicate]).Name==renamed.Name,"Stable map identity did not survive a name change");
        Reject(()=>restored.MapSelection("Portaltown",[duplicate]),"Missing pinned map silently selected another map of the same name");
        rotation.AddContent(["Sticky Fists KOTH"],[first],"Custom maps");
        check(rotation.Gamemodes.Count(m=>m=="Sticky Fists KOTH")==1&&rotation.MapLists["Custom maps"].Count==2,"Re-adding installed content changed its rotation weight");
        rotation.AddContent(["Other custom mode"],[],"Arena maps");
        check(rotation.Assignments["Other custom mode"].Contains("Arena maps"),"Mode-only import could not use an existing map list");
        rotation.AddContent([], [first],"Arena maps");
        check(rotation.MapLists["Arena maps"].Contains("Portaltown"),"Map-only import did not append to a linked map list");
        Reject(()=>rotation.Copy().AddContent([], [first],"Unused list"),"Map-only import created a list that can never spin");
        Reject(()=>rotation.Copy().AddContent(["Custom"],[],"Empty list"),"Mode import accepted an empty new map list");
        Reject(()=>rotation.Copy().AddContent([],[],"Arena maps"),"Empty content selection was accepted");
        Reject(()=>rotation.Copy().AddContent(["Custom"],[first with{Id="../map"}],"Custom maps"),"Unsafe custom map identity entered the rotation");
        var legacy=HostingRotation.Defaults()["Original"];
        check(legacy.MapReferences.Count==0&&legacy.MapSelection("Academy",[]).FileId=="","Existing built-in rotation schema was broken");
        Reject(()=>legacy.MapSelection("Portaltown",[first,duplicate]),"Unpinned duplicate names were guessed");
        var old=new HostingRotation{Gamemodes=["Custom"],MapLists=new(){["Old list"]=["Portaltown"]},Assignments=new(){["Custom"]=["Old list"]}};
        old.AddContent([], [first],"Old list");check(old.MapLists["Old list"].Count==1&&old.MapSelection("Portaltown",[first]).FileId==first.Id,"Importing a manually entered map doubled its draw weight");
        var customOnly=new HostingRotation{Gamemodes=["Sticky Fists KOTH"],MapLists=new(){["Custom maps"]=["Portaltown"]},Assignments=new(){["Sticky Fists KOTH"]=["Custom maps"]},MapReferences=new(){["Portaltown"]=new(first.Name,first.Id)}};
        var spin=new HostingSpinner(_=>0).Spin(customOnly,["Sticky Fists KOTH"]);
        check(spin.ModeSelector(["Sticky Fists KOTH"])=="Sticky Fists KOTH"&&customOnly.MapSelection(spin.Map,[first]).FileId==first.Id,"Custom-only rotation did not preserve saved mode rules and exact map identity");

        var savedModes = new[] { "Takedown", "SWAT", "Gun Game", "Team Deathmatch (1 Round)" }
            .Concat(Enumerable.Range(1,25).Select(i => $"Event {i}"))
            .Select(n => new SavedMode(n, n, new JsonObject(), "", "hash")).ToArray();
        var community = first with { Name = "Abyss", Id="ncs-test-portaltown(1)" };
        var me = duplicate with { Name = "Abyss" };
        var manifest = new JsonObject { ["Files"] = new JsonArray(new JsonObject
        {
            ["FileId"] = community.Id, ["ContentType"] = "MapCreator",
            ["Saves"] = new JsonArray(new JsonObject { ["SaveId"] = "custom-map" })
        }) };
        var snapshot = new GameSnapshot("test",manifest,savedModes){Maps=[community, me]};
        var editor = new HostingRotationEditor(legacy, snapshot, true);
        var pool = editor.Pools.Single();
        Reject(() => editor.Build(), "Empty rotation was accepted");
        check(editor.Gamemodes.Count(m=>m.Source=="Official")==89 && editor.Maps.Count(m=>m.Source=="Official")==35,
            "The verified native menu catalog is incomplete");
        check(editor.Maps.Where(m=>m.Name=="Abyss").Select(m=>m.Source).ToHashSet().SetEquals(new[]{"Official","Community","Me"}),
            "Same-title maps from different sources collapsed");
        foreach (var c in editor.Maps.Concat(editor.Gamemodes)) c.Pools.Add(pool);
        var all = editor.Build();
        var reopened = HostingRotation.Read(HostingRotation.Write(new(){["All"] = all}))["All"];
        check(reopened.Gamemodes.Count > 100 && reopened.Gamemodes.Count == editor.Gamemodes.Count,"Large custom catalog lost entries");
        check(reopened.MapLists[pool.Name].Select(m=>reopened.MapSelection(m,snapshot.Maps)).Where(m=>m.Name=="Abyss")
            .Select(m=>m.FileId).ToHashSet().SetEquals(new[]{"",me.Id,community.Id}), "Source pins did not survive save");
        foreach (var option in editor.Gamemodes)
        {
            var single = reopened.Copy();
            single.Gamemodes = [option.Key];
            single.Assignments = new(){[option.Key]=[pool.Name]};
            var selectedMode = new HostingSpinner(n=>0).Spin(single,savedModes.Select(m=>m.Name));
            string actual = selectedMode.ModeSelector(savedModes.Select(m=>m.Name));
            if (option.Source == "Official") check(actual==HostingRotationEditor.OfficialModes[option.Name],"Alias replaced explicit mode "+option.Name);
            if (option.Source == "Group") check(actual==HostingRotation.FactionModes(option.Name)[0].Variant,"Group lost faction draw");
            if (option.Source == "Custom")
            {
                check(actual==option.Name,"Official mode shadowed custom one");
                Reject(()=>selectedMode.ModeSelector([]),"Missing saved mode fell back to official mode");
            }
        }
        var portable = SharedPlaylist.Read(SharedPlaylist.Create("Full catalog",all,snapshot).Bytes());
        check(portable.Playlist.MapReferences.Values.Any(m=>m.FileId==community.Id)
            && portable.Playlist.MapReferences.Values.Any(m=>m.FileId==me.Id), "Shared playlist lost pinned maps");
        var empty = new GameSnapshot("",new JsonObject(),[]);
        check(portable.Review(empty).Contains("Missing or ambiguous"),"Missing custom content not flagged");
        Reject(()=>SharedPlaylist.Read(new byte[SharedPlaylist.MaxBytes+1]),"Oversized import accepted");
        Reject(()=>SharedPlaylist.Read("{}"u8.ToArray()),"Invalid playlist accepted");
        foreach (var preset in HostingRotation.Defaults().Values)
        {
            var shared = SharedPlaylist.Create("Quick Play",preset,empty);
            var imported = SharedPlaylist.Read(shared.Bytes());
            check(imported.UniqueName(["quick play","Quick Play (2)"]) == "Quick Play (3)", "Import overwrote a playlist");
            check(imported.Playlist.Gamemodes.SequenceEqual(preset.Gamemodes), "Playlist order changed");
            check(shared.Publication(true)["content"]!["playlist"]!["mapLists"]!=null,"Shared lists missing");
            foreach(var key in preset.Gamemodes)
                check(imported.Playlist.MapsFor(key).SequenceEqual(preset.MapsFor(key)), "Shared playlist lost assignments");
            var roundtrip = new HostingRotationEditor(preset,empty).Build().Copy();
            foreach (string key in preset.Gamemodes)
            {
                check(roundtrip.MapsFor(key).ToHashSet().SetEquals(preset.MapsFor(key)),"Existing rotation mapping changed");
                if (HostingRotation.FactionModes(key).Count==0)
                    check(new HostingSpin(key,"Core"){Reference=roundtrip.ModeReferences[key]}.ModeSelector([])==HostingRotation.NativeModeSelector(key,[]),"Legacy mode alias changed");
            }
        }
        var byList = new HostingRotationEditor(legacy,empty);
        var arena = byList.Pools.Single(p=>p.Name=="Arena maps");
        var swat = byList.Gamemodes.Single(c=>c.Name=="SWAT");
        swat.Pools.Remove(arena);
        var modified = byList.Build();
        check(!modified.Gamemodes.Contains("Swat") && legacy.Gamemodes.Contains("Swat") && modified.MapsFor("Takedown (OG)").Length==6,
            "Removing the last link changed another list or the original preset");
    }
}
