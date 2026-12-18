using SGL.Core;
using System.Text.Json.Nodes;

static class HostingMatchRotationChecks
{
    public static void Run(Action<bool,string> check)
    {
        var now=DateTimeOffset.UtcNow;
        HostControlState State(string phase,string game="game",bool ended=false)=>new(phase,"instance",phase=="match"?game:"","ABC123",1,0,[],[],["end","return","select","start"],"")
            {RuntimeSession="runtime",Experience=ended?"Experience.Name.PostGame":"Experience.Name.Primary",RotationSupported=true};
        var match=State("match");var post=State("match",ended:true);var lobby=State("lobby");
        check(HostingRotation.NativeModeSelector("Team Deathmatch",[])==BaseModes.Find("tdm").Variant,"Built-in spinner mode did not use an exact native variant");
        check(HostingRotation.NativeModeSelector("Swat",[])==BaseModes.Find("swat").Variant,"Legacy spinner SWAT did not resolve to its documented base");
        check(HostingRotation.NativeModeSelector("Domination",[])==BaseModes.Find("domination-1-round").Variant,"Spinner Domination must select the exact one-round base rather than saved Domination variants");
        check(HostingRotation.CopyModeName("Domination")=="Domination (1 Round)","Copied Domination name must identify the same base as native rotation");
        check(HostingRotation.NativeModeSelector("Domination",["Domination"])=="Domination","An explicitly installed custom Domination must retain its rules");
        foreach(var (alias,basisId) in new[]{("Shotty Snipers Team","team-shotty-snipers-aeros"),("Classic Takedown","takedown-classic"),
            ("SWAT","swat"),("FFA OITC","ffa-one-in-the-chamber-goliath"),("FFA One in the Chamber","ffa-one-in-the-chamber-goliath")})
        {
            var basis=BaseModes.Find(basisId);
            foreach(string spelling in new[]{alias,alias.ToLowerInvariant(),alias.ToUpperInvariant()})
            {
                check(HostingRotation.NativeModeSelector(spelling,[])==basis.Variant,"Spinner alias mapped to the wrong native preset: "+spelling);
                check(HostingRotation.CopyModeName(spelling)==basis.Name,"Copy name disagrees with native preset: "+spelling);
            }
        }
        check(HostingRotation.NativeModeSelector("One in the Chamber",[])==BaseModes.Find("one-in-the-chamber").Variant,"FFA Goliath change affected team One in the Chamber");
        foreach(var preset in HostingRotation.Defaults())foreach(var mode in preset.Value.Gamemodes)
            check(HostingRotation.NativeModeSelector(mode,[]).StartsWith("PortalWarsGameVariant:",StringComparison.Ordinal),"Default spinner mode fell through to saved-mode selection: "+preset.Key+" / "+mode);
        check(HostingRotation.NativeModeSelector("Team Deathmatch",["Team Deathmatch"])=="Team Deathmatch","Installed custom rules were replaced by a base variant");
        var run=new HostingMatchRotation(match,new("Mode","Map"),"",now);
        check(run.Next(match,now,true)=="end","Manual next did not end its active match");
        check(run.Next(match,now,true)==null,"Pending end request was duplicated");
        run.Acknowledge("end",new("requested",""));
        check(run.Next(match,now.AddSeconds(2),true)==null,"Active match was mistaken for postgame");
        check(run.Next(post,now.AddSeconds(3),false)==null,"Pending capture was skipped");
        check(run.Next(post,now.AddSeconds(13),false)==null,"Unfinished scoreboard could be discarded");
        check(run.Next(post,now.AddSeconds(14),true)=="return","Captured postgame did not return to lobby");
        run.Acknowledge("return",new("requested",""));
        check(run.Next(post,now.AddSeconds(15),true)==null,"Return action was repeated");
        check(run.Next(lobby,now.AddSeconds(16),true)==null,"Lobby was not allowed to settle");
        check(run.Next(lobby with {Actions=[]},now.AddSeconds(17),true)==null,"Rotation selected before lobby controls returned");
        check(run.Next(lobby,now.AddSeconds(18),true)=="select","Next map and mode were not applied");
        string id=new('a',32);run.Acknowledge("select",new("requested",""){RequestId=id});
        check(run.Next(lobby with {Selection=new(new('b',32),"verified","")},now.AddSeconds(19),true)==null,"Old selection acknowledgement started a match");
        check(run.Next(lobby with {Selection=new(id,"pending","")},now.AddSeconds(20),true)==null,"Uncommitted selection started a match");
        check(run.Next(lobby with {Actions=["team"],Selection=new(id,"verified","")},now.AddSeconds(20),true)==null,"Map picker still covered the verified selection");
        check(run.Next(lobby with {Selection=new(id,"verified","")},now.AddSeconds(21),true)=="start","Verified selection did not start");
        run.Acknowledge("start",new("requested",""));
        check(run.Next(lobby,now.AddSeconds(22),true)==null,"Start request was repeated");
        run.Next(State("match","game"),now.AddSeconds(24),true);check(run.Stage=="done","A new match reusing its native object names was not observed");
        var setup=new HostingMatchRotation(lobby,new("Mode","Map"),"",now,startAfterSelection:false);
        setup.Next(lobby,now,true);
        check(setup.Next(lobby,now.AddSeconds(2),true)=="select","Manual start skipped selection");
        setup.Acknowledge("select",new("requested",""){RequestId=id});
        check(setup.Next(lobby with {Selection=new(new('b',32),"verified","")},now.AddSeconds(3),true)==null && !setup.Finished,"Old selection was marked ready");
        check(setup.Next(lobby with {Selection=new(id,"pending","")},now.AddSeconds(4),true)==null && !setup.Finished,"Pending selection was marked ready");
        var ready=lobby with {Selection=new(id,"verified","")};
        check(setup.Next(ready,now.AddSeconds(5),true)==null && setup.Stage=="done" && setup.Message.Contains("Start match"),"Manual start did not finish at verified selection");
        check(setup.Next(ready,now.AddMinutes(2),true)==null && setup.Stage=="done","Waiting in lobby started or timed out the prepared match");
        foreach(var action in new[]{"end","return","select","start"})
        {
            var failed=new HostingMatchRotation(lobby,new("Mode","Map"),"",now);
            failed.Acknowledge(action,new("unconfirmed","No confirmation"));
            check(failed.Stage=="stopped" && failed.Next(lobby,now,true)==null,"Uncertain native action was retried");
        }
        var changed=new HostingMatchRotation(lobby,new("Mode","Map"),"",now);
        changed.Next(lobby with {Code="XYZ123"},now,true);check(changed.Stage=="stopped","Rotation crossed a lobby change");
        var restarted=new HostingMatchRotation(lobby,new("Mode","Map"),"",now);
        restarted.Next(lobby with {RuntimeSession="different"},now,true);check(restarted.Stage=="stopped","Rotation crossed a process/collector restart");
        var timeout=new HostingMatchRotation(lobby,new("Mode","Map"),"",now);
        timeout.Next(HostControlState.Unavailable(),now.AddSeconds(101),true);check(timeout.Stage=="stopped","Missing game did not time out");
        var declined=new HostingMatchRotation(lobby,new("Mode","Map"),"",now);
        declined.Next(lobby,now,true);declined.Next(lobby,now.AddSeconds(2),true);declined.Acknowledge("select",new("requested",""){RequestId=id});
        declined.Next(lobby with {Selection=new(id,"rejected","Unavailable")},now.AddSeconds(3),true);
        check(declined.Stage=="stopped" && declined.Message=="Unavailable","Rejected selection could start a match");
        string wire=lobby.Command(id,now.ToUnixTimeSeconds()+10,"select","Custom Mode","Custom Map",Guid.NewGuid().ToString());
        check(wire.Contains("Custom Mode\nCustom Map\n"),"Selection wire lost bounded names");
        const string catalogId="ncs-2tg-334_cxgplays_portaltown-rainfall";
        check(lobby.Command(id,now.ToUnixTimeSeconds()+10,"select","Custom Mode","Custom Map",catalogId).EndsWith(catalogId+"\n"),"Native map catalog identity was rejected or changed");
        bool invalidId=false;try{lobby.Command(id,1,"select","Mode","Map","../map");}catch(InvalidDataException){invalidId=true;}
        check(invalidId,"Map path was accepted as an identity");
        bool rejected=false;try{match.Command(id,1,"select","Mode","Map");}catch(InvalidDataException){rejected=true;}
        check(rejected,"Selection was permitted in an active match");
        rejected=false;try{match.Command(id,1,"return");}catch(InvalidDataException){rejected=true;}
        check(rejected,"Return could leave an active match");
    }
}
