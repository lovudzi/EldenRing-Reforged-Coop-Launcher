using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using SoulsFormats;

namespace EldenRingLauncher;

internal static class VanillaArchives
{
    private static readonly Lazy<Dictionary<string,string>> Keys=new(()=>{
        // Elden Ring archive public keys, independently parsed as PKCS#1. Reference:
        // https://github.com/Nordgaren/UXM-Selective-Unpack/blob/master/UXM/ArchiveKeys.cs
        using var r=new StreamReader(typeof(VanillaArchives).Assembly.GetManifestResourceStream("EldenRingLauncher.EldenArchivePublicKeys.txt")
            ??throw new IOException("Отсутствуют открытые ключи архивов Elden Ring."));
        return r.ReadToEnd().Replace("\r","").Split("\n\n",StringSplitOptions.RemoveEmptyEntries)
            .Select(block=>block.Split('\n',2)).ToDictionary(x=>x[0],x=>x[1],StringComparer.OrdinalIgnoreCase);
    });

    internal static ulong NameHash(string relative) {
        ulong h=0;
        foreach(char ch in "/"+relative.Replace('\\','/').TrimStart('/').ToLowerInvariant())h=unchecked(h*133+ch);
        return h;
    }

    internal static MemoryStream DecodeIndex(Stream input,RSAParameters pub,CancellationToken ct) {
        int n=pub.Modulus!.Length,d=n-1;
        if(input.Length==0||input.Length%n!=0||input.Length>128*1024*1024)throw new IOException("Некорректный размер индекса BHD.");
        var plain=new MemoryStream((int)(input.Length/n*d));
        try {
            var block=new byte[n];var outBlock=new byte[d];
            var m=new BigInteger(pub.Modulus,isUnsigned:true,isBigEndian:true);
            var e=new BigInteger(pub.Exponent!,isUnsigned:true,isBigEndian:true);
            while(input.Position<input.Length) {
                ct.ThrowIfCancellationRequested();input.ReadExactly(block);
                var value=new BigInteger(block,isUnsigned:true,isBigEndian:true);
                if(value>=m)throw new IOException("Некорректный блок BHD.");
                var bytes=BigInteger.ModPow(value,e,m).ToByteArray(isUnsigned:true,isBigEndian:true);
                if(bytes.Length>d)throw new IOException("Индекс BHD не соответствует открытому ключу.");
                Array.Clear(outBlock);bytes.CopyTo(outBlock,d-bytes.Length);plain.Write(outBlock);
            }
            plain.Position=0;return plain;
        }catch {plain.Dispose();throw;}
    }

    internal static Dictionary<string,string> ReadMessages(string game,IEnumerable<string> paths,string dest,CancellationToken ct) {
        var requests=new Dictionary<ulong,string>();
        foreach(string value in paths) {
            var parts=value.Replace('\\','/').Split('/');
            if(parts.Length!=3||!parts[0].Equals("msg",StringComparison.OrdinalIgnoreCase)||
                !new[]{"rus","engus"}.Contains(parts[1],StringComparer.OrdinalIgnoreCase)||
                !parts[2].EndsWith(".msgbnd.dcx",StringComparison.OrdinalIgnoreCase)||
                parts[2].Any(x=>!char.IsAsciiLetterOrDigit(x)&&x is not ('.' or '_' or '-')))
                throw new IOException("Неподдерживаемый путь локализации: "+value);
            string key=string.Join('/',parts);
            requests.Add(NameHash(key),key);
        }
        var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        if(requests.Count==0)return result;
        foreach(string section in new[]{"Data0","Data1","Data2","Data3","DLC"}) {
            ct.ThrowIfCancellationRequested();
            string bhd=Path.Combine(game,section+".bhd"),bdt=Path.Combine(game,section+".bdt");
            Disk.Check(bhd);Disk.Check(bdt);
            if(!File.Exists(bhd)||!File.Exists(bdt))continue;
            using var indexStream=new FileStream(bhd,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(indexStream.Length<16||indexStream.Length>128*1024*1024)throw new IOException("Некорректный архив игры: "+section);
            var magic=new byte[4];indexStream.ReadExactly(magic);indexStream.Position=0;
            using var rsa=RSA.Create();
            MemoryStream? decoded=null;
            BHD5 index;
            try {
                if(!magic.AsSpan().SequenceEqual("BHD5"u8)) {
                    rsa.ImportFromPem(Keys.Value[section]);
                    decoded=DecodeIndex(indexStream,rsa.ExportParameters(false),ct);
                }
                index=BHD5.Read(decoded is null?indexStream:decoded,BHD5.Game.EldenRing);
            } catch(OperationCanceledException){throw;}
              catch(Exception ex) when(ex is IOException or ArgumentException or CryptographicException or FormatException or InvalidOperationException or OverflowException) {
                throw new IOException("Не удалось прочитать индекс игры "+section+".bhd. Проверьте файлы игры в Steam.",ex);
            } finally {decoded?.Dispose();}
            using var data=new FileStream(bdt,FileMode.Open,FileAccess.Read,FileShare.Read);
            foreach(var bucket in index.Buckets) {
                ct.ThrowIfCancellationRequested();
                foreach(var file in bucket) {
                    if(!requests.TryGetValue(file.FileNameHash,out var relative))continue;
                    if(file.PaddedFileSize<=0||file.PaddedFileSize>128*1024*1024||file.FileOffset<0||
                        file.FileOffset>data.Length-file.PaddedFileSize||file.UnpaddedFileSize<=0||file.UnpaddedFileSize>file.PaddedFileSize)
                        throw new IOException("Некорректный размер файла локализации в архиве: "+relative);
                    byte[] content=file.ReadFile(data);
                    var bytes=content.AsSpan(0,(int)file.UnpaddedFileSize);
                    if(!bytes.StartsWith("DCX\0"u8)&&!bytes.StartsWith("BND4"u8)&&!bytes.StartsWith("DCP\0"u8))
                        throw new IOException("Архив не содержит ожидаемый файл локализации: "+relative);
                    if(result.TryGetValue(relative,out var existing)) {
                        if(!SHA256.HashData(bytes).AsSpan().SequenceEqual(Convert.FromHexString(ConflictValidator.Hash(existing,ct))))
                            throw new IOException("В игровых архивах две разные версии "+relative+". Порядок подмены не угадан.");
                        continue;
                    }
                    var output=Path.Combine(dest,relative.Replace('/',Path.DirectorySeparatorChar));
                    Disk.Check(output);Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                    using(var writer=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None))writer.Write(bytes);
                    result.Add(relative,output);
                }
            }
        }
        return result;
    }
}
