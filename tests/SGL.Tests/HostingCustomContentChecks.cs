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
    }
}
