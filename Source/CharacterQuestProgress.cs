using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace EldenRingLauncher;

/// <summary>Read-only, vanilla flag-predicate evaluation; not a quest completion simulator.</summary>
internal static class CharacterQuestProgress {
    internal const string RulesResource="EldenRingLauncher.QuestLog.EventRules";
    internal const int FlagBytes=0x1BF99F;
    internal sealed record Stage(string Title,string Details,string State,int Id=0);
    internal sealed record Quest(string Title,string State,Stage[] Stages);
    private sealed record Source(IReadOnlyDictionary<int,(int Byte,byte Mask)> Flags,IReadOnlyDictionary<int,string[]> Conditions);
    private static readonly Lazy<Source> RuleSource=new(LoadRules);

    internal sealed record ReadResult(Quest[] Quests,string Evidence,string? Reason);
    internal static Quest[] Reference()=>Render(null);
    internal static Quest[] Read(string path,int index,string mode)=>Inspect(path,index,mode).Quests;
    internal static ReadResult Inspect(string path,int index,string mode) {
        bool reforged=mode is "err" or "errcoop" or "errlocal";
        if(!reforged&&mode is not ("sl2" or "co2" or "voice"))
            throw new IOException("Режим прогресса квестов не поддерживается.");
        try {return InspectCore(path,index,reforged);}
        catch(Exception e) when(reforged&&(ContentScan.Recoverable(e)||e is OverflowException)){
            return new(Reference(),"unverified-layout",
                "Структура флагов в этом сохранении Reforged не подтверждена. Ниже справочник, а не прогресс героя.");
        }
    }

    private static ReadResult InspectCore(string path,int index,bool reforged) {
        if(index is <1 or >10)throw new IOException("Недопустимый номер ячейки персонажа.");
        Disk.Check(path);
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        return InspectFile(file,CharacterSaveFormat.Read(file)[index-1],reforged);
    }

    // Same checksummed snapshot, and no second file open while the game writes.
    internal static Quest[] Read(FileStream file,CharacterSaveFormat.Entry summary)=>InspectFile(file,summary,false).Quests;
    internal static byte[] ReadCheckedFlags(FileStream file,CharacterSaveFormat.Entry summary) {
        int index=summary.Index;
        if(!summary.Active || index is <1 or >10)throw new IOException("Ячейка персонажа пуста.");
        byte[] entry=new byte[0x280010];
        file.Position=0x300+(index-1)*entry.Length;
        file.ReadExactly(entry);
        var body=entry.AsSpan(16);
        if(!CryptographicOperations.FixedTimeEquals(MD5.HashData(body),entry.AsSpan(0,16)))
            throw new IOException("Контрольная сумма персонажа не совпала.");
        int stats=LocatePlayer(body);
        var values=body.Slice(stats,0x1B0);
        int nameLen=0;
        while(nameLen<32&&U16(values,0x94+nameLen)!=0)nameLen+=2;
        if(U32(values,0x60)!=summary.Level||U16(values,0xB4)!=0||Encoding.Unicode.GetString(values.Slice(0x94,nameLen))!=summary.Name)
            throw new IOException("Данные ячейки не совпали со сводкой персонажа.");
        int eventFlags=LocateFlagBlock(body);
        return body.Slice(eventFlags,FlagBytes).ToArray();
    }
    private static ReadResult InspectFile(FileStream file,CharacterSaveFormat.Entry summary,bool reforged) {
        var flags=ReadCheckedFlags(file,summary);
        // A valid BND4 slot and corroborated block location prove only the layout.
        // Reforged can reuse or repurpose vanilla IDs; evaluate no vanilla
        // predicates without a verified mapping for the producing ERR build.
        if(reforged)return new(Reference(),"unverified-reforged-rules",
            "Блок флагов найден, но значения квестовых флагов этой сборки Reforged не подтверждены. Ниже справочник, а не прогресс героя.");
        return new(Render(flags),"vanilla-rules",null);
    }

    private static string Status(bool? value)=>value switch { true=>"confirmed",false=>"not-confirmed",_=>"unknown" };
    private static Quest[] Render(byte[]? flags) {
        Source? rules=flags is null?null:RuleSource.Value;
        bool? Evaluate(int id)=>rules!=null&&rules.Conditions.TryGetValue(id,out var tokens)?EvaluateCondition(tokens,rules.Flags,flags!):null;
        return QuestLogReference.Read().Select(q=>{
            bool? visible=Evaluate(q.Id);
            var stages=q.Stages.Select(s=>new Stage(s.Title,s.Details,Status(visible is false?null:Evaluate(s.Id)),s.Id)).ToArray();
            return new Quest(q.Title,Status(visible??(stages.Any(s=>s.State=="confirmed")?true:null)),stages);
        }).ToArray();
    }
    private static bool? EvaluateCondition(IEnumerable<string> tokens,IReadOnlyDictionary<int,(int Byte,byte Mask)> lookup,byte[] flags) {
        var stack=new Stack<bool?>();
        foreach(string token in tokens) {
            switch(token) {
                case "N":stack.Push(!stack.Pop());break;
                case "A":{var b=stack.Pop();var a=stack.Pop();stack.Push(a&b);break;}
                case "O":{var b=stack.Pop();var a=stack.Pop();stack.Push(a|b);break;}
                default:
                    int flag=int.Parse(token,CultureInfo.InvariantCulture);
                    stack.Push(lookup.TryGetValue(flag,out var pos)?(flags[pos.Byte]&pos.Mask)!=0:null);
                    break;
            }
        }
        if(stack.Count!=1)throw new IOException("Повреждено условие Quest Log.");
        return stack.Pop();
    }
    private static Source LoadRules() {
        using var resource=typeof(CharacterQuestProgress).Assembly.GetManifestResourceStream(RulesResource)
            ??throw new IOException("Таблица проверяемых триггеров Quest Log отсутствует.");
        using var reader=new StreamReader(resource);
        var map=new Dictionary<int,(int Byte,byte Mask)>();
        var expressions=new Dictionary<int,string[]>();
        while(reader.ReadLine() is string line) {
            if(line.Length==0||line.StartsWith('#'))continue;
            string[] parts=line.Split('\t');
            if(parts is ["P",var id, var offset,var mask]&&int.TryParse(id,out int flag)&&
                int.TryParse(offset,out int index)&&byte.TryParse(mask,out byte bit)&&
                index is >=0 and <FlagBytes&&bit!=0&&(bit&(bit-1))==0&&map.TryAdd(flag,(index,bit)))continue;
            if(parts is ["Q",var idq,var expr]&&int.TryParse(idq,out int quest)&&
                quest is >=87010000 and <87400000&&expressions.TryAdd(quest,expr.Split(' ')))continue;
            throw new IOException("Повреждена таблица проверяемых триггеров Quest Log.");
        }
        if(map.Count<100||expressions.Count<100)throw new IOException("Не удалось прочитать таблицу триггеров Quest Log.");
        return new Source(map,expressions);
    }

    private static uint U32(ReadOnlySpan<byte> b,int offset) {
        if(offset<0||offset>b.Length-4)throw Bad();
        return BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(offset,4));
    }
    private static ushort U16(ReadOnlySpan<byte> b,int offset) {
        if(offset<0||offset>b.Length-2)throw Bad();
        return BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(offset,2));
    }
    private static IOException Bad()=>new("Не удалось подтвердить расположение Event Flags в этом сохранении.");
    private static int Counted(ReadOnlySpan<byte> b,int start,int stride,uint limit) {
        uint count=U32(b,start);
        if(count>limit)throw Bad();
        return checked(start+4+(int)count*stride);
    }
    private static int LocatePlayer(ReadOnlySpan<byte> body) {
        if(body.Length!=0x280000)throw Bad();
        uint version=U32(body,0);
        if(version==0||version>1000)throw Bad();
        int gaitemCount=version<=81?5118:5120, next=0x20;
        for(int i=0;i<gaitemCount;i++){
            uint handle=U32(body,next);
            next+=handle==0?8:(handle>>28) switch {
                8=>21,9=>16,12=>8,_=>throw Bad()
            };
        }
        return next;
    }

    /// <summary>Locate the save's flag region by walking sized sections and validating trailing world chunks.</summary>
    internal static int LocateFlagBlock(ReadOnlySpan<byte> body) {
        int p=LocatePlayer(body);
        p+=0x1B0+0xD0+0x58+0x1C+0x58+0x58+0x9010+0x74+0x8C+0x18;
        p=Counted(body,p,8,8192);
        p+=0x9C+0xC;
        if(!body.Slice(p+4,4).SequenceEqual("FACE"u8)||U32(body,p+8)!=4||U32(body,p+12)!=0x120)throw Bad();
        p+=0x12F+0x6010+0x100;
        p=Counted(body,p,4,8192);
        p+=0x28;
        if(p>=body.Length||body[p]>1)throw Bad();
        // Maintained readers disagree on whether a blank stain retains its fixed record.
        // Accept it only if exactly one candidate is corroborated by the world chunk schema.
        bool stained=body[p++]!=0;
        int a=Candidate(body,p+0x44), b=stained?-1:Candidate(body,p);
        if(a>=0&&b<0)return a;
        if(b>=0&&a<0)return b;
        throw Bad();
    }
    private static int Candidate(ReadOnlySpan<byte> body,int p) {
        try {
            p+=8;
            uint menuSize=U32(body,p+4);
            if(menuSize>0x10000)return -1;
            p+=8+(int)menuSize+0x34+0x1B588;
            uint tutorialSize=U32(body,p+4);
            if(U16(body,p)!=174||U16(body,p+2)!=1||tutorialSize is <4 or >0x10000||(tutorialSize&3)!=0)return -1;
            p+=8+(int)tutorialSize+0x1D;
            int trailer=p+FlagBytes;
            if(trailer>=body.Length||body[trailer]!=0)return -1;
            int world=trailer+1;
            var fieldSize=U32(body,world);
            if(fieldSize>0x10000||fieldSize is >0 and <4)return -1;
            world+=4+(int)fieldSize;
            int markers=0;
            foreach(string magic in new[]{"CHR ","MOEG","FOEG"}) {
                uint size=U32(body,world);world+=4;
                if(size==0)continue;
                if(size<8||size>0x100000||world+(int)size>body.Length)return -1;
                if(!body.Slice(world,4).SequenceEqual(Encoding.ASCII.GetBytes(magic)))return -1;
                markers++;
                world+=(int)size;
            }
            return markers>=1?p:-1;
        }catch(IOException){return -1;}
    }
}
