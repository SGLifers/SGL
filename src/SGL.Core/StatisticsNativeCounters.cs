using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.Win32.SafeHandles;

namespace SGL.Core;

public interface INativeCounterMemory
{
    byte[] Read(ulong address, int length);
}

/// <summary>Build-pinned, read-only evidence. Only validated named contexts supply public counts.</summary>
public static partial class StatisticsNativeCounters
{
    public const string Profile = "p2p-native-counters-v1";
    public static readonly string[] Tags = ["GameStats.Player.Assists", "GameStats.Player.ShotsFired", "GameStats.Player.Hits",
        "GameStats.Player.PrecisionHits", "GameStats.Player.Reloads", "GameStats.Player.PortalsFired", "GameStats.Player.PortalsPlaced", "GameStats.Player.Kills", "GameStats.Medal.PrecisionKill",
        "GameStats.Player.MVP.Match", "GameStats.Player.MVP.Team", "GameStats.Player.BestOnTeam", "GameStats.Player.Teabags", "GameStats.Player.QuickSwapKills", "GameStats.Medal.PortalSuicideKill"];
    const int StoreOffset = 1648, EntryStride = 104, ValueOffset = 88, MaxSlots = 1024;
    static ulong U64(byte[] b, int offset) => BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(offset,8));
    static uint U32(byte[] b, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(offset,4));
    static int I32(byte[] b, int offset) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(offset,4));
    static ulong Unsigned(JsonNode? node)
    {
        if(node is JsonValue value)
        {
            if(value.TryGetValue<ulong>(out var large))return large;
            if(value.TryGetValue<long>(out var signed) && signed>=0)return (ulong)signed;
            if(value.TryGetValue<uint>(out var small))return small;
            if(value.TryGetValue<int>(out var integer) && integer>=0)return (ulong)integer;
        }
        throw new InvalidDataException("Invalid native counter integer.");
    }
    static uint Index(JsonNode? node) { ulong value=Unsigned(node);Need(value<=uint.MaxValue,"Invalid native name index.");return (uint)value; }
    static ulong Address(JsonNode? node)
    {
        ulong address=Unsigned(node);Need(address>=0x10000 && address<0x800000000000 && address%8==0,"Invalid native counter address.");return address;
    }
    static void Need(bool value, string message) { if(!value)throw new InvalidDataException(message); }

    sealed class Reader(INativeCounterMemory memory)
    {
        int bytes;
        public byte[] Read(ulong address,int count)
        {
            Need(count>=0 && count<=256*1024 && address>=0x10000 && address<0x800000000000 && address+(ulong)count<0x800000000000,"Counter read exceeds its bounds.");
            bytes=checked(bytes+count);Need(bytes<=8*1024*1024,"Native counter read budget exceeded.");
            var result=memory.Read(address,count);Need(result.Length==count,"Incomplete native counter read.");return result;
        }
        public (byte[] Header,byte[] Slots,bool[] Allocated) Map(ulong address,int stride,int limit,byte[]? supplied=null)
        {
            var header=supplied??Read(address,80);
            int slots=I32(header,8),capacity=I32(header,12),bits=I32(header,40),maxBits=I32(header,44),free=I32(header,52);
            Need(slots>=0 && slots<=limit && capacity>=slots && capacity<=4096 && bits==slots && maxBits>=bits && maxBits<=4096
                && free>=0 && free<=slots,"Invalid sparse counter map.");
            if(slots==0)return(header,[],[]);
            var flags=U64(header,32)==0?header.AsSpan(16,16).ToArray():Read(U64(header,32),((bits+31)/32)*4);
            Need(flags.Length*8>=slots,"Counter allocation flags are truncated.");
            var allocated=Enumerable.Range(0,slots).Select(i=>(flags[i/8]&(1<<(i%8)))!=0).ToArray();
            Need(allocated.Count(x=>x)==slots-free,"Counter allocation count is inconsistent.");
            return(header,Read(U64(header,0),checked(slots*stride)),allocated);
        }
    }

    public static JsonObject ReadSnapshot(JsonObject schema,JsonArray players,INativeCounterMemory memory)
    {
        Need((string?)schema["profile"]==Profile && players.Count<=64,"Unsupported native counter schema.");
        var reader=new Reader(memory);
        var tags=new Dictionary<uint,string>();
        foreach(var tag in schema["tags"]?.AsArray()??throw new InvalidDataException("Missing native counter tags."))
        {
            string? name=(string?)tag?["name"];uint index=Index(tag?["index"]);
            Need(name is not null && Tags.Contains(name) && index>0 && tags.TryAdd(index,name),"Invalid native counter tag dictionary.");
        }
        // Kills extends the original seven-tag schema. Older collectors can
        // continue supplying those counters until the game is restarted.
        Need(Tags[..7].All(tags.Values.Contains) && tags.Values.Distinct().Count()==tags.Count,"Native counter tag dictionary is incomplete.");
        ulong property=Address(schema["contextPropertyAddress"]);
        var meta=reader.Read(property,168);
        Need(I32(meta,56)==80 && I32(meta,76)==8 && I32(meta,136)==8 && I32(meta,140)==16 && I32(meta,144)==20 && I32(meta,148)==24,
            "Unverified native context map layout.");
        var key=reader.Read(U64(meta,120),128);var value=reader.Read(U64(meta,128),128);
        Need(I32(key,56)==8 && I32(key,76)==0 && I32(value,56)==8 && I32(value,76)==8
            && U64(key,120)==Address(schema["gameplayTagStructAddress"])
            && U32(reader.Read(U64(key,8),8),0)==Index(schema["structPropertyTypeIndex"])
            && U32(reader.Read(U64(value,8),8),0)==Index(schema["namePropertyTypeIndex"]),"Unverified native context key/value types.");
        var rows=new JsonArray();
        foreach(var player in players)
        {
            var row=new JsonObject { ["rowId"]=player?["rowId"]?.DeepClone(),["gameName"]=player?["gameName"]?.DeepClone(),["isBot"]=player?["isBot"]?.DeepClone() };
            rows.Add(row);
            try
            {
                var locator=player?["nativeCounterLocator"] as JsonObject;
                if(locator is null)
                {
                    string? issue=(string?)player?["nativeCounterLocatorError"];
                    throw new InvalidDataException("No verified counter locator for this row."+(issue is null?"":" "+issue[..Math.Min(issue.Length,512)]));
                }
                Need((int?)locator["playerTagsOffset"]==1464 && (int?)locator["replicatedStatsOffset"]==1968,"Unverified player-stat field anchors.");
                ulong address=Address(locator["address"]);var objectHeader=reader.Read(address,48);
                Need(I32(objectHeader,8)>=0 && U64(objectHeader,40)==Address(locator["classAddress"])
                    && U64(objectHeader,32)==Address(locator["outerAddress"]) && U32(objectHeader,16)==Index(locator["nameIndex"])
                    && U32(objectHeader,20)==Index(locator["nameNumber"]),"Player-state identity changed before counter read.");
                var map=reader.Map(address+StoreOffset,EntryStride,MaxSlots);
                var entries=new JsonArray();
                for(int slot=0;slot<map.Allocated.Length;slot++)
                {
                    if(!map.Allocated[slot])continue;
                    int offset=slot*EntryStride;
                    if(!tags.TryGetValue(U32(map.Slots,offset),out string? name))continue;
                    Need(U32(map.Slots,offset+4)==0,"Invalid native counter tag number.");
                    double amount=BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(map.Slots.AsSpan(offset+ValueOffset,8)));
                    Need(double.IsFinite(amount) && amount>=0 && amount<=1e12 && amount==Math.Truncate(amount),"Invalid native counter value.");
                    ulong contextAddress=U64(map.Header,0)+(ulong)offset+8;
                    var contextHeader=map.Slots.AsSpan(offset+8,80).ToArray();
                    var context=reader.Map(contextAddress,24,64,contextHeader);
                    var fields=new List<(uint Key,uint KeyNumber,uint Value,uint ValueNumber)>();
                    for(int i=0;i<context.Allocated.Length;i++)
                    {
                        if(!context.Allocated[i])continue;
                        int at=i*24;
                        Need(U32(context.Slots,at)>0 && U32(context.Slots,at+4)==0,"Invalid native stat context tag.");
                        fields.Add((U32(context.Slots,at),U32(context.Slots,at+4),U32(context.Slots,at+8),U32(context.Slots,at+12)));
                    }
                    Need(fields.Select(x=>x.Key).Distinct().Count()==fields.Count,"Duplicate native context keys.");
                    var values=new JsonArray(fields.OrderBy(f=>f.Key).Select(f=>(JsonNode)new JsonObject {
                        ["keyIndex"]=f.Key,["keyNumber"]=f.KeyNumber,["valueIndex"]=f.Value,["valueNumber"]=f.ValueNumber }).ToArray());
                    Need(contextHeader.SequenceEqual(reader.Read(contextAddress,80)),"Counter context changed during read.");
                    string scope=Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(values.ToJsonString())));
                    entries.Add(new JsonObject { ["stat"]=name,["value"]=(long)amount,["contextId"]=scope,["context"]=values,["scopeStatus"]="unverified" });
                    Need(entries.Count<=256,"Too many native counter entries for one player.");
                }
                Need(map.Header.SequenceEqual(reader.Read(address+StoreOffset,80)) && objectHeader.SequenceEqual(reader.Read(address,48)),"Player stat store changed during read.");
                // Compare the selected entry bytes too: values can change without
                // changing the map header. Never publish a torn counter snapshot.
                if(map.Slots.Length>0)Need(map.Slots.SequenceEqual(reader.Read(U64(map.Header,0),map.Slots.Length)),"Native stat values changed during read.");
                row["status"]="collected";row["entries"]=entries;
                row["missingTags"]=new JsonArray(Tags.Where(t=>!entries.Any(e=>(string?)e?["stat"]==t)).Select(t=>(JsonNode?)JsonValue.Create(t)).ToArray());
            }
            catch(Exception error) when(error is IOException or InvalidDataException or InvalidOperationException or OverflowException or ArgumentException)
            { row["status"]="unavailable";row["reason"]=error.Message; }
        }
        Need(meta.SequenceEqual(reader.Read(property,168)),"Native counter metadata changed during read.");
        return new JsonObject { ["profile"]=Profile,["status"]=rows.Any(r=>(string?)r?["status"]=="collected")?"collected":"unavailable",
            ["localOnly"]=true,["scopeStatus"]="unverified",["rows"]=rows };
    }

    public static JsonObject Capture(ScoreboardCaptureRequest request,JsonObject report)
    {
        try
        {
            Need(OperatingSystem.IsWindows(),"Native counter pilot requires Windows.");
            Need(request.Game.ExecutableSha256.Equals(StatisticsScoreboard.VerifiedGameBuild,StringComparison.OrdinalIgnoreCase),"Native counters require the pinned P2P game build.");
            Need((bool?)report["success"]==true && (int?)report["protocolVersion"]==2 && (string?)report["requestId"]==request.Id
                && (string?)report["command"]=="capture","Native counter report does not match this capture request.");
            Need(DateTimeOffset.TryParse((string?)report["capturedAt"],System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.AssumeUniversal,out var captured)
                && captured>=request.RequestedAt.AddSeconds(-2) && captured<=DateTimeOffset.UtcNow.AddSeconds(5) && captured>=DateTimeOffset.UtcNow.AddSeconds(-20),"Native counter report is stale.");
            var data=report["data"] as JsonObject??throw new InvalidDataException("No native scoreboard data.");
            Need((string?)data["status"]=="captured" && (bool?)data["hostAuthority"]==true && (string?)data["phase"]=="Experience.Name.PostGame", "Native counters require a final hosted scoreboard.");
            Need(string.Equals((string?)data["build"]?["gameExecutableSha256"],StatisticsScoreboard.VerifiedGameBuild,StringComparison.OrdinalIgnoreCase),"Native counter report has an unverified game build.");
            using var game=Process.GetProcessById(request.Game.ProcessId);
            Need(Math.Abs((game.StartTime.ToUniversalTime()-request.Game.StartedAt.UtcDateTime).TotalSeconds)<1,"Game process changed before native counter read.");
            string executable=game.MainModule?.FileName??throw new IOException("Cannot verify the native counter process.");
            using(var file=File.OpenRead(executable))Need(Convert.ToHexString(SHA256.HashData(file)).Equals(StatisticsScoreboard.VerifiedGameBuild,StringComparison.OrdinalIgnoreCase),"Native counter process has an unverified executable.");
            var players=new JsonArray(data["boards"]!.AsArray().SelectMany(b=>b!["teams"]!.AsArray()).SelectMany(t=>t!["players"]!.AsArray()).Select(p=>p!.DeepClone()).ToArray());
            using var memory=new ProcessMemory(game.Id);
            var result=ReadSnapshot(data["nativeCounterSchema"] as JsonObject??throw new InvalidDataException("Update the local collector for the native-counter pilot."),players,memory);
            result["runtimeSession"]=report["runtimeSession"]?.DeepClone();result["capturedAt"]=DateTimeOffset.UtcNow.ToString("O");return result;
        }
        catch(Exception error) when(error is IOException or InvalidDataException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
        { return new JsonObject { ["profile"]=Profile,["status"]="unavailable",["localOnly"]=true,["reason"]=error.Message }; }
    }

    sealed class ProcessMemory : INativeCounterMemory,IDisposable
    {
        readonly SafeProcessHandle handle;
        public ProcessMemory(int id)
        {
            handle=OpenProcess(0x1010,false,id); // VM_READ | QUERY_LIMITED_INFORMATION only.
            if(handle.IsInvalid){handle.Dispose();throw new IOException("Could not open read-only native counter access.");}
        }
        public byte[] Read(ulong address,int length)
        {
            var result=new byte[length];
            if(!ReadProcessMemory(handle,(nuint)address,result,(nuint)length,out nuint read) || read!=(nuint)length)
                throw new IOException("Native counter memory became unavailable.");
            return result;
        }
        public void Dispose()=>handle.Dispose();
        [DllImport("kernel32.dll",SetLastError=true)]static extern SafeProcessHandle OpenProcess(uint access,[MarshalAs(UnmanagedType.Bool)]bool inherit,int id);
        [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]static extern bool ReadProcessMemory(SafeProcessHandle process,nuint address,[Out]byte[] buffer,nuint size,out nuint read);
    }
}
