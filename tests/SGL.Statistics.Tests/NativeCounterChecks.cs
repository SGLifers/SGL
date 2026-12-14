using System.Buffers.Binary;
using System.Text.Json.Nodes;
using SGL.Core;

static class NativeCounterChecks
{
    const ulong Property=0x100000,Key=0x110000,Value=0x120000,StructClass=0x130000,NameClass=0x140000,Player=0x200000,Entries=0x300000,Contexts=0x400000;
    sealed class Memory : INativeCounterMemory
    {
        public readonly Dictionary<ulong,byte[]> Blocks=[];
        public readonly List<(ulong Address,int Length)> Reads=[];
        public Action<ulong,int>? BeforeRead;
        public byte[] Read(ulong address,int length)
        {
            Reads.Add((address,length));BeforeRead?.Invoke(address,length);
            foreach(var (start,bytes) in Blocks)
                if(address>=start && address+(ulong)length<=start+(ulong)bytes.Length)
                    return bytes.AsSpan((int)(address-start),length).ToArray();
            throw new IOException("Fixture read outside known memory");
        }
    }
    static void I(byte[] bytes,int offset,int value)=>BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset,4),value);
    static void Q(byte[] bytes,int offset,ulong value)=>BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(offset,8),value);
    static byte[] Map(ulong data,int slots,int capacity,int allocated)
    {
        var b=new byte[80];Q(b,0,data);I(b,8,slots);I(b,12,capacity);I(b,16,allocated);I(b,40,slots);I(b,44,128);
        I(b,48,slots==System.Numerics.BitOperations.PopCount((uint)allocated)?-1:1);I(b,52,slots-System.Numerics.BitOperations.PopCount((uint)allocated));return b;
    }
    static (Memory Memory,JsonObject Schema,JsonArray Players) Fixture()
    {
        var m=new Memory();var meta=new byte[168];I(meta,56,80);I(meta,76,8);Q(meta,120,Key);Q(meta,128,Value);
        I(meta,136,8);I(meta,140,16);I(meta,144,20);I(meta,148,24);m.Blocks[Property]=meta;
        var key=new byte[128];I(key,56,8);Q(key,8,StructClass);Q(key,120,0x150000);m.Blocks[Key]=key;
        var value=new byte[128];I(value,56,8);I(value,76,8);Q(value,8,NameClass);m.Blocks[Value]=value;
        m.Blocks[StructClass]=new byte[8];I(m.Blocks[StructClass],0,100);m.Blocks[NameClass]=new byte[8];I(m.Blocks[NameClass],0,101);
        var ps=new byte[2048];I(ps,8,7);I(ps,16,200);Q(ps,32,0x600000);Q(ps,40,0x500000);Map(Entries,3,4,5).CopyTo(ps,1648);m.Blocks[Player]=ps;
        var entries=new byte[3*104];m.Blocks[Entries]=entries;
        foreach(int slot in new[]{0,2})
        {
            I(entries,slot*104,2);Map(Contexts+(ulong)slot*256,1,4,1).CopyTo(entries,slot*104+8);
            Q(entries,slot*104+88,(ulong)BitConverter.DoubleToInt64Bits(slot==0?12:7));
            var context=new byte[24];I(context,0,1000);I(context,8,2000+slot);m.Blocks[Contexts+(ulong)slot*256]=context;
        }
        // Freed sparse slots are deliberately poisoned and must never be decoded.
        Array.Fill(entries,(byte)255,104,104);
        var schema=new JsonObject { ["profile"]=StatisticsNativeCounters.Profile,["contextPropertyAddress"]=Property,
            ["gameplayTagStructAddress"]=0x150000,["structPropertyTypeIndex"]=100,["namePropertyTypeIndex"]=101,
            ["tags"]=new JsonArray(StatisticsNativeCounters.Tags.Select((name,i)=>(JsonNode)new JsonObject{["name"]=name,["index"]=i+1}).ToArray()) };
        var players=new JsonArray(new JsonObject { ["rowId"]="r1",["gameName"]="Fixture player",["isBot"]=false,
            ["nativeCounterLocator"]=new JsonObject{["address"]=Player,["classAddress"]=0x500000,["outerAddress"]=0x600000,["nameIndex"]=200,["nameNumber"]=0,["playerTagsOffset"]=1464,["replicatedStatsOffset"]=1968} });
        return(m,schema,players);
    }
    static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS "+message);}
    public static void Run()
    {
        var f=Fixture();var report=StatisticsNativeCounters.ReadSnapshot(f.Schema,f.Players,f.Memory);var row=report["rows"]![0]!;
        Check((string?)row["status"]=="collected" && row["entries"]!.AsArray().Count==2,"native counter reader skips freed sparse slots");
        var entries=row["entries"]!.AsArray();
        Check((long?)entries[0]?["value"]==12 && (long?)entries[1]?["value"]==7 && (string?)entries[0]?["contextId"]!=(string?)entries[1]?["contextId"],"native counter contexts stay separate instead of being summed");
        Check(row["missingTags"]!.AsArray().Count==StatisticsNativeCounters.Tags.Length-1 && !row.ToJsonString().Contains("totals"),"missing native counters remain unknown without invented zero totals");
        f=Fixture();Map(0,0,0,0).CopyTo(f.Memory.Blocks[Player],1648);report=StatisticsNativeCounters.ReadSnapshot(f.Schema,f.Players,f.Memory);
        Check(report["rows"]![0]!["entries"]!.AsArray().Count==0 && report["rows"]![0]!["missingTags"]!.AsArray().Count==StatisticsNativeCounters.Tags.Length,"empty valid stat stores do not manufacture zero counters");
        f=Fixture();Q(f.Memory.Blocks[Player],40,0x510000);report=StatisticsNativeCounters.ReadSnapshot(f.Schema,f.Players,f.Memory);
        Check((string?)report["rows"]?[0]?["status"]=="unavailable" && !f.Memory.Reads.Any(r=>r.Address==Entries),"changed player identity blocks pointer traversal");
        f=Fixture();I(f.Memory.Blocks[Player],20,1);report=StatisticsNativeCounters.ReadSnapshot(f.Schema,f.Players,f.Memory);
        Check((string?)report["rows"]?[0]?["status"]=="unavailable" && !f.Memory.Reads.Any(r=>r.Address==Entries),"reused player-state addresses with different name numbers are rejected");
        f=Fixture();I(f.Memory.Blocks[Player],1648+8,4097);report=StatisticsNativeCounters.ReadSnapshot(f.Schema,f.Players,f.Memory);
        Check((string?)report["rows"]?[0]?["status"]=="unavailable" && !f.Memory.Reads.Any(r=>r.Address==Entries),"oversized native maps are rejected before reading slots");
        f=Fixture();int reads=0;var mutable=f.Memory;f.Memory.BeforeRead=(address,length)=>{if(address==Entries && ++reads==2)mutable.Blocks[Entries][88]^=1;};
        report=StatisticsNativeCounters.ReadSnapshot(f.Schema,f.Players,f.Memory);
        Check((string?)report["rows"]?[0]?["status"]=="unavailable","changing native values reject a torn snapshot");
        f=Fixture();I(f.Memory.Blocks[Property],148,32);bool rejected=false;
        try{StatisticsNativeCounters.ReadSnapshot(f.Schema,f.Players,f.Memory);}catch(InvalidDataException){rejected=true;}
        Check(rejected,"unexpected native context layout is rejected");
        f=Fixture();f.Schema["tags"]!.AsArray().RemoveAt(7);
        report=StatisticsNativeCounters.ReadSnapshot(f.Schema,f.Players,f.Memory);
        Check((string?)report["rows"]![0]!["status"]=="collected","older seven-tag collectors keep supplying existing counters");
        f.Schema["tags"]!.AsArray().RemoveAt(0);rejected=false;
        try{StatisticsNativeCounters.ReadSnapshot(f.Schema,f.Players,f.Memory);}catch(InvalidDataException){rejected=true;}
        Check(rejected,"optional kills do not relax required original counter tags");
        f=Fixture();var heapHeader=Map(Entries,129,160,0);Q(heapHeader,32,0x700000);I(heapHeader,44,256);I(heapHeader,48,0);I(heapHeader,52,128);
        heapHeader.CopyTo(f.Memory.Blocks[Player],1648);var heapFlags=new byte[20];I(heapFlags,16,1);f.Memory.Blocks[0x700000]=heapFlags;
        var many=new byte[129*104];I(many,128*104,7);Map(0,0,0,0).CopyTo(many,128*104+8);Q(many,128*104+88,(ulong)BitConverter.DoubleToInt64Bits(4));f.Memory.Blocks[Entries]=many;
        report=StatisticsNativeCounters.ReadSnapshot(f.Schema,f.Players,f.Memory);
        Check((string?)report["rows"]?[0]?["status"]=="collected" && (long?)report["rows"]?[0]?["entries"]?[0]?["value"]==4,"heap allocation flags support sparse stat stores larger than 128 slots");
        f=Fixture();int tagCount=StatisticsNativeCounters.Tags.Length;var all=new byte[tagCount*104];
        for(int i=0;i<tagCount;i++){I(all,i*104,i+1);Map(0,0,0,0).CopyTo(all,i*104+8);Q(all,i*104+88,(ulong)BitConverter.DoubleToInt64Bits(i+10));}
        f.Memory.Blocks[Entries]=all;Map(Entries,tagCount,tagCount,(1<<tagCount)-1).CopyTo(f.Memory.Blocks[Player],1648);
        report=StatisticsNativeCounters.ReadSnapshot(f.Schema,f.Players,f.Memory);
        Check(report["rows"]![0]!["entries"]!.AsArray().Select(e=>(string?)e?["stat"]).SequenceEqual(StatisticsNativeCounters.Tags)
            && report["rows"]![0]!["missingTags"]!.AsArray().Count==0,"all native tags retain their own counter values");
    }
}
