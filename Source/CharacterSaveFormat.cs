using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
namespace EldenRingLauncher;

internal static class CharacterSaveFormat {
    internal sealed record Entry(int Index,string Name,uint Level,uint Seconds) {
        internal bool Active=>Name.Length!=0;
        public override string ToString()=>!Active?$"{Index:00}  ·  Пусто":$"{Index:00}  ·  {Name}   •   Уровень {Level}   •   {Seconds/3600}:{Seconds%3600/60:00}:{Seconds%60:00}";
    }
    private static readonly Encoding StrictUtf16=new UnicodeEncoding(false,false,true);
    private const int Start=0x300,SlotSize=0x280010,SummarySize=0x60010,RegulationSize=0x240020;
    private const int SummaryOffset=Start+10*SlotSize;
    private const int ActiveFlags=0x1901D04-SummaryOffset,Profiles=ActiveFlags+10,ProfileSize=0x24C;
    private static uint U32(ReadOnlySpan<byte> b)=>BinaryPrimitives.ReadUInt32LittleEndian(b);
    internal static Entry[] Read(string path,bool verifyActive=false) {
        Disk.Check(path);
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        return Read(file,verifyActive);
    }
    internal static Entry[] Read(FileStream file,bool verifyActive=false) {
        file.Position=0;
        Span<byte> header=stackalloc byte[0x1C0];
        if(file.Length!=SummaryOffset+SummarySize+RegulationSize)throw new IOException("Неизвестный размер сохранения Elden Ring для ПК.");
        file.ReadExactly(header);
        if(!header[..4].SequenceEqual("BND4"u8)||U32(header[0x0C..])!=12||BinaryPrimitives.ReadUInt64LittleEndian(header[0x10..])!=0x40)
            throw new IOException("Неизвестная структура BND4 сохранения.");
        int offset=Start;
        for(int i=0;i<12;i++){
            int size=i<10?SlotSize:i==10?SummarySize:RegulationSize;
            var entry=header.Slice(0x40+i*0x20,0x20);
            if(BinaryPrimitives.ReadUInt64LittleEndian(entry[8..])!=(ulong)size||U32(entry[0x10..])!=(uint)offset)
                throw new IOException("Неизвестная таблица записей сохранения.");
            offset+=size;
        }
        byte[] summary=new byte[SummarySize];
        file.Position=SummaryOffset;file.ReadExactly(summary);
        if(!CryptographicOperations.FixedTimeEquals(MD5.HashData(summary.AsSpan(16)),summary.AsSpan(0,16)))
            throw new IOException("Некорректная контрольная сумма списка персонажей.");
        uint version=U32(summary.AsSpan(16));
        if(version is not (211 or 212 or 220 or 230 or 240 or 250 or 251 or 252 or 260 or 261 or 262))
            throw new IOException($"Версия списка персонажей {version} не поддерживается.");
        var result=new Entry[10];
        for(int i=0;i<10;i++){
            byte active=summary[ActiveFlags+i];
            if(active==0){result[i]=new(i+1,"",0,0);continue;}
            if(active!=1)throw new IOException("Неизвестный флаг ячейки персонажа.");
            var profile=summary.AsSpan(Profiles+i*ProfileSize,ProfileSize);
            int length=0;
            while(length<32&&BinaryPrimitives.ReadUInt16LittleEndian(profile[length..])!=0)length+=2;
            string name;
            try{name=StrictUtf16.GetString(profile[..length]);}
            catch(DecoderFallbackException e){throw new IOException("Повреждено имя персонажа.",e);}
            uint level=U32(profile[0x22..]);
            if(string.IsNullOrWhiteSpace(name)||name.Any(char.IsControl)||level==0||BinaryPrimitives.ReadUInt16LittleEndian(profile[32..])!=0)
                throw new IOException("Не удалось подтвердить данные активного персонажа.");
            result[i]=new(i+1,name,level,U32(profile[0x26..]));
        }
        if(verifyActive) {
            var bytes=new byte[SlotSize];
            for(int i=0;i<10;i++)if(result[i].Active){
                file.Position=Start+i*SlotSize;file.ReadExactly(bytes);
                if(!CryptographicOperations.FixedTimeEquals(MD5.HashData(bytes.AsSpan(16)),bytes.AsSpan(0,16)))
                    throw new IOException("Контрольная сумма персонажа "+(i+1)+" не совпала. Автосинхронизация отменена.");
            }
        }
        return result;
    }
}
