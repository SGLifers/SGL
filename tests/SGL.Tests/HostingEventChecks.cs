using SGL.Core;

static class HostingEventChecks
{
    public static async Task Run(Action<bool,string> check)
    {
        const string stamp="[2026.12.13-21.00.00:123][ 25]";
        foreach(string line in new[]{"LogGF1047Experience: Starting experience load (SERVER): Default__EXP_PostGame_Generic_C",
            "LogGF1047Experience: Starting experience load (CLIENT): Default__EXP_Deathmatch_C","LogLoad: LoadMap: /MAP_Abyss/Abyss_Main",
            "LogNet: Join succeeded: Guest","LogNet: AddClientConnection: Added client connection",
            "LogNet: UNetConnection::Close: Reason"})
            check(HostingGameEvents.Relevant(stamp+line),"Missed lifecycle/roster event: "+line);
        foreach(string line in new[]{"LogChat: LogNet: Join succeeded: Guest","LogGF1047Medal: Awarding MD_Kill to Guest",
            "LogNiagara: Warning: hitch","LogAbilitySystem: GameplayCue fired","LogNet: Some ordinary network update","LogNet: UChannel::Close: Actor channel closing"})
            check(!HostingGameEvents.Relevant(stamp+line),"Noisy or spoofed record requested memory reads");
        check(!HostingGameEvents.Relevant("LogNet: Join succeeded: Guest"),"Unstamped text was accepted as a native notification");
        string root=Path.Combine(Path.GetTempPath(),"sgl-events-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try
        {
            string path=Path.Combine(root,"game.log");
            File.WriteAllText(path,stamp+"LogNet: Join succeeded: Old player\n");
            using var events=new HostingGameEvents(path);
            check(!events.Consume(),"Starting the watcher replayed old events");
            File.AppendAllText(path,stamp+"LogNet: Join succeeded: New player\n");
            async Task<bool> Wait()
            {
                DateTime until=DateTime.UtcNow.AddSeconds(3);
                do{if(events.Consume())return true;await Task.Delay(20);}while(DateTime.UtcNow<until);
                return false;
            }
            check(await Wait(),"File append notification did not invalidate memory");
            check(!events.MatchChanged && events.Joined,"A join was missed or requested expensive match-label/layout discovery");
            check(!events.Consume() && !events.Joined,"Join notification did not expire");
            File.AppendAllText(path,stamp+"LogGF1047Experience: Starting experience load (SERVER): ");
            await Task.Delay(100);check(!events.Consume(),"An incomplete log line was treated as an event");
            File.AppendAllText(path,"Default__EXP_PostGame_Generic_C\n");
            check(await Wait(),"A split event line was lost");
            check(events.MatchChanged,"A phase change failed to request fresh match details");
            File.AppendAllText(path,stamp+"LogGF1047Medal: Awarding MD_Kill to Guest\n");
            await Task.Delay(100);check(!events.Consume(),"Ordinary gameplay caused a full memory read");
            File.WriteAllText(path,"");check(await Wait(),"Log truncation did not request a bounded resynchronization");
        }
        finally {Directory.Delete(root,true);}
    }
}
