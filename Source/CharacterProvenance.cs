using System.Security.Cryptography;
using System.Text.Json;

namespace EldenRingLauncher;

/// <summary>Local history for verified copies; matching a name alone never establishes provenance.</summary>
internal static class CharacterProvenance {
    private const int Start=0x300,Block=0x280010,Limit=500;
    private static readonly object Gate=new();
    internal sealed record Transfer(string Digest,string FirstSeen,string Destination,DateTime At);
    internal sealed record Description(string OriginLabel,string[] HistoryLabels);
    private static string Ledger(string account) {
        if(!CharacterSaveStore.Account(account))throw new IOException("Некорректный профиль Steam.");
        string file=Path.Combine(Workspace.Root,"character-history",account+".json");
        Disk.Check(file);return file;
    }
    internal static Transfer[] Load(string account) {
        lock(Gate) {
            var path=Ledger(account);
            if(!File.Exists(path))return [];
            try {
                using var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
                if(f.Length>256*1024)return [];
                return (JsonSerializer.Deserialize<Transfer[]>(f)??[])
                    .Where(x=>x!=null&&x.Digest is {Length:32}&&x.Digest.All(Uri.IsHexDigit)&&
                        CharacterSaveStore.Slots.Contains(x.FirstSeen)&&CharacterSaveStore.Slots.Skip(1).Contains(x.Destination))
                    .TakeLast(Limit).ToArray();
            }catch(Exception e) when(ContentScan.Recoverable(e)||e is JsonException){return [];}
        }
    }
    internal static string? VerifiedDigest(string path,int index) {
        if(index is <1 or >10)return null;
        Disk.Check(path);
        using var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(f.Length<Start+10*Block)return null;
        f.Position=Start+(index-1)*Block;
        byte[] data=new byte[Block];f.ReadExactly(data);
        return CryptographicOperations.FixedTimeEquals(MD5.HashData(data.AsSpan(16)),data.AsSpan(0,16))
            ?Convert.ToHexString(data.AsSpan(0,16)):null;
    }
    internal static void Record(string account,string digest,string source,string target) {
        lock(Gate) {
            var path=Ledger(account);var old=Load(account);
            string origin=old.FirstOrDefault(x=>x.Digest==digest)?.FirstSeen??source;
            if(old.Any(x=>x.Digest==digest&&x.Destination==target))return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp=path+"."+Guid.NewGuid().ToString("N");Disk.Check(temp);
            try {
                using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    JsonSerializer.Serialize(f,old.Append(new(digest,origin,target,DateTime.UtcNow)).TakeLast(Limit).ToArray());
                    f.Flush(true);
                }
                File.Move(temp,path,overwrite:true);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
    }
    internal static bool IsMain(PrincipalCharacter? preferred,string account,string slot,CharacterStatPreview.Snapshot hero,
        IReadOnlyList<CharacterSaveFormat.Entry> entries)=>
        slot!="sl2"&&preferred is not null&&preferred.Account==account&&
        (preferred.Slot==slot?preferred.Index:preferred.Links?.GetValueOrDefault(slot))==hero.Slot&&preferred.Name==hero.Name&&preferred.Archetype==hero.Archetype&&
        entries.Count(e=>e.Active&&e.Name==hero.Name)==1&&
        entries.Any(e=>e.Index==hero.Slot&&e.Name==hero.Name&&e.Seconds>=(preferred.MinSeconds?.GetValueOrDefault(slot)??0));

    internal static Description Describe(Transfer[] history,string slot,string? digest) {
        var related=digest is null?[]:history.Where(x=>x.Digest==digest).ToArray();
        string label=slot=="sl2"?"Steam оригинал (.sl2)":
            related.FirstOrDefault()?.FirstSeen switch {
                "sl2"=>"Steam оригинал (.sl2) · импорт подтверждён",
                string seen=>"Первый зафиксированный источник: "+CharacterSaveStore.Title(seen),
                _=>"Изначальный источник не подтверждён"
            };
        return new(label,related.Select(x=>CharacterSaveStore.Title(x.Destination)).Distinct(StringComparer.Ordinal).ToArray());
    }
}
