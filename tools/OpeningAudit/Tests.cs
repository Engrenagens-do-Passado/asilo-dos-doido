using System.Text;
using helengine.demake.unreal3;

namespace OpeningAudit;

public static partial class Program {
    static int SelfTest() {
        int count=0;
        void Check(bool value,string name){if(!value)throw new InvalidDataException("Test failed: "+name);count++;}
        void Reject(Action action,string name){try{action();}catch(InvalidDataException){count++;return;}throw new InvalidDataException("Expected rejection: "+name);}
        string line="+DebugLevelStarts=(Name=\"FE_NewGame\", LevelNames=\"start Entry?Area=Region,Room_A,Room_A?Flag=1\")";
        var selected=ParseSelection(";ignore\n"+line,"FE_NewGame");
        Check(selected.EntryPackage=="Entry"&&selected.SourceLine==2,"entry with line provenance");
        Check(selected.AreaPackages.SequenceEqual(new[]{"Region","Room_A"}),"distinct areas retain declared order");
        Reject(()=>ParseSelection(line,"Missing"),"missing selection");
        Reject(()=>ParseSelection(line+"\n"+line,"FE_NewGame"),"ambiguous selection");
        Reject(()=>ParseSelection(line.Replace("Region","../Region"),"FE_NewGame"),"unsafe area");
        Reject(()=>ParseSelection(line.Replace("start Entry?Area=Region,Room_A,Room_A?Flag=1","loadgame"),"FE_NewGame"),"non-start selection");
        Reject(()=>ParseSelection(line.Replace("Area=","Other="),"FE_NewGame"),"no explicit areas");
        var options=new Options("FE_NewGame","latin1","BmGame/Config/DefaultGame.ini","BmGame/CookedPC",576,21,["SeqEvent","SeqAct","Sequence","Interp"],["backup","bak","old","archive"]);
        Check(IsExcluded("Maps/backup/Room.umap",options),"backup folder excluded");
        Check(IsExcluded("Maps/Room_old.umap",options),"backup suffix excluded");
        Check(!IsExcluded("Maps/OldTown/Room.umap",options),"non-marker substring preserved");
        Reject(()=>Under(Environment.CurrentDirectory,"../escape"),"root traversal");
        var fixture=Fixture576();
        var table=PackageTable.Open("Synthetic.umap",fixture);
        Check(table.Exports.Length==1&&table.Exports[0].Kind=="SeqEvent_Test","table event class");
        Check(table.ObjectPath(1)=="Synthetic.TestEvent","qualified identity");
        Check(table.Exports[0].Sha256==PackageTable.Hash(BitConverter.GetBytes(2468)),"export payload hash");
        Reject(()=>PackageTable.Open("truncated",fixture[..^1]),"truncated package");
        var neighbor=fixture.ToArray();BitConverter.GetBytes((22<<16)|576).CopyTo(neighbor,4);
        Reject(()=>PackageTable.Open("incompatible",neighbor),"neighbor licensee not accepted");
        var modified=fixture.ToArray();modified[^1]^=1;
        Check(PackageTable.Open("changed",modified).Sha256!=table.Sha256,"changed source hash");
        Check(PackageTable.Open("changed",modified).Exports[0].Sha256!=table.Exports[0].Sha256,"changed export hash");
        Console.WriteLine($"SELFTEST passed={count} fixtures=synthetic no-game-required");return 0;
    }

    // Minimal uncompressed UE3 576/21 table fixture; all names and payload are synthetic.
    static byte[] Fixture576() {
        const int header=109;
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream,Encoding.Latin1,true);
        writer.Write(new byte[header]);
        foreach(var name in new[]{"Core","Class","SeqEvent_Test","TestEvent"}) {
            writer.Write(name.Length+1);writer.Write(Encoding.Latin1.GetBytes(name+"\0"));writer.Write(0L);
        }
        int imports=(int)stream.Position;
        foreach(var word in new[]{0,0,1,0,0,2,0})writer.Write(word);
        int exports=(int)stream.Position;int data=exports+68;
        foreach(var word in new[]{-1,0,0,3,0,0,0,0,4,data,1,0,0,0,0,0,0})writer.Write(word);
        writer.Write(2468);
        stream.Position=0;writer.Write(0x9e2a83c1u);writer.Write((21<<16)|576);writer.Write(data);
        writer.Write(5);writer.Write("None\0"u8);writer.Write(0);
        foreach(var word in new[]{4,header,1,exports,1,imports,data})writer.Write(word);
        stream.Position=69;writer.Write(1);
        return stream.ToArray();
    }
}
