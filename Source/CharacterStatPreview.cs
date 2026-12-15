using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
namespace EldenRingLauncher;

internal static class CharacterStatPreview {
    internal static readonly string[] Names=["Жизненная сила","Интеллект","Стойкость","Сила","Ловкость","Мудрость","Вера","Колдовство"];
    internal sealed record Snapshot(int Slot,string Name,uint Level,byte Archetype,int[] Values);
    private const int Start=0x300,Block=0x280010;
    private static readonly Encoding Utf16=new UnicodeEncoding(false,false,true);
    private static uint U32(ReadOnlySpan<byte> b)=>BinaryPrimitives.ReadUInt32LittleEndian(b);
    internal static Snapshot Read(string path,int slot) {
        if(slot is <1 or >10)throw new IOException("Недопустимый номер ячейки персонажа.");
        Disk.Check(path);
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        var summary=CharacterSaveFormat.Read(path)[slot-1];
        if(!summary.Active)throw new IOException("Ячейка персонажа пуста.");
        byte[] entry=new byte[Block];
        file.Position=Start+(slot-1)*Block;
        file.ReadExactly(entry);
        var body=entry.AsSpan(16);
        if(!CryptographicOperations.FixedTimeEquals(MD5.HashData(body),entry.AsSpan(0,16)))
            throw new IOException("Контрольная сумма персонажа не совпала.");
        uint version=U32(body);
        if(version==0||version>1000)throw new IOException("Неизвестная версия данных персонажа.");
        int count=version<=81?5118:5120, offset=0x20;
        for(int i=0;i<count;i++){
            uint handle=U32(body[offset..]);
            int size=handle==0?8:(handle>>28) switch {
                8=>21,9=>16,12=>8,_=>throw new IOException("Неизвестная категория записи инвентаря.")
            };
            offset+=size;
        }
        var values=body.Slice(offset,0x1B0);
        uint level=U32(values[0x60..]);
        if(level!=summary.Level||BinaryPrimitives.ReadUInt16LittleEndian(values[0xB4..])!=0)
            throw new IOException("Уровень или структура не совпадают со сводкой персонажа.");
        int len=0;
        while(len<32&&BinaryPrimitives.ReadUInt16LittleEndian(values[(0x94+len)..])!=0)len+=2;
        string name;
        try{name=Utf16.GetString(values.Slice(0x94,len));}catch(DecoderFallbackException e){throw new IOException("Повреждено имя персонажа.",e);}
        if(name!=summary.Name)throw new IOException("Имя не совпадает со сводкой персонажа.");
        int[] stats=new int[8];
        for(int i=0;i<8;i++){
            uint value=U32(values[(0x34+4*i)..]);
            if(value is <1 or >99)throw new IOException("Характеристика выходит за пределы известного формата.");
            stats[i]=(int)value;
        }
        return new(slot,name,level,values[0xB7],stats);
    }
}

internal sealed record CharacterStatCapabilities(bool Writable,string Reason,string? ClassName,int[]? Minimum) {
    internal static CharacterStatCapabilities From(string slot,CharacterStatPreview.Snapshot hero) {
        if(slot is "err" or "errcoop" or "errlocal")
            return new(false,"Для Reforged не подтверждены стартовые минимумы и производные характеристики этого профиля.",null,null);
        if(slot is not ("sl2" or "co2" or "voice"))
            return new(false,"Тип сохранения не поддерживается.",null,null);
        string reason=slot=="sl2"?"Оригинальный Steam-сейв защищён от записи.":
            "Перераспределение доступно как предпросмотр. Сохранение отключено до проверки внутренних контрольных сумм и ресурсов на этой версии.";
        try {
            var budget=new VanillaStatBudget(hero);
            return new(false,reason,budget.ClassName,Enumerable.Range(0,8).Select(budget.Floor).ToArray());
        }catch(IOException) {
            return new(false,slot=="sl2"?reason:"Класс или сумма не совпадают со стандартными порогами. Этот персонаж доступен только для просмотра.",null,null);
        }
    }
}

/// <summary>In-memory planning only. Class floors are vanilla data and must not be used for ERR.</summary>
internal sealed class VanillaStatBudget {
    // Character archetype IDs are not the character-creation menu order.
    private static readonly (string Name,int Level,int[] Minimum)[] Classes=[
        ("Бродяга",9,[15,10,11,14,13,9,9,7]),("Воин",8,[11,12,11,10,16,10,8,9]),
        ("Герой",7,[14,9,12,16,9,7,8,11]),("Бандит",5,[10,11,10,9,13,9,8,14]),
        ("Астролог",6,[9,15,9,8,12,16,7,9]),("Пророк",7,[10,14,8,11,10,7,16,10]),
        ("Духовник",10,[10,13,10,12,12,9,14,9]),("Самурай",9,[12,11,13,12,15,9,8,8]),
        ("Заключённый",9,[11,12,11,11,14,14,6,9]),("Мерзавец",1,[10,10,10,10,10,10,10,10])
    ];
    private readonly int[] values, minimum;
    private readonly int total;
    internal string ClassName{get;}
    internal int Free=>total-values.Sum();
    internal int Value(int index)=>values[index];
    internal int Floor(int index)=>minimum[index];
    internal VanillaStatBudget(CharacterStatPreview.Snapshot source) {
        if(source.Archetype>=Classes.Length||source.Values.Length!=8)throw new IOException("Неизвестный стартовый класс обычной игры.");
        var klass=Classes[source.Archetype];
        ClassName=klass.Name;minimum=klass.Minimum;
        values=(int[])source.Values.Clone();total=values.Sum();
        if(values.Where((v,i)=>v<minimum[i]||v>99).Any()||
            total-minimum.Sum()!=(long)source.Level-klass.Level)
            throw new IOException("Сумма характеристик или минимумы не соответствуют обычной игре.");
    }
    internal bool TryStep(int index,int delta) {
        if(index is <0 or >=8||delta is not (-1 or 1))return false;
        if(delta<0&&values[index]<=minimum[index]||delta>0&&(Free<=0||values[index]>=99))return false;
        values[index]+=delta;return true;
    }
}
