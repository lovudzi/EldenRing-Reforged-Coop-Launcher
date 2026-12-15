using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EldenRingLauncher;

/// <summary>Localized reference catalog, not an evaluation of the selected character's progress.</summary>
internal static class QuestLogReference
{
    internal const string SourceCommit="154b74f59b6a7f853532a193997ea0735050a8a4";
    internal const string LanguageResource="EldenRingLauncher.QuestLog.Russian";
    private const string LanguageSha256="28D25ADFCD53A6E5BF95910974C37AE87B89023198210D54400615DDB66515B0";
    private static readonly UTF8Encoding StrictUtf8=new(false,true);
    internal sealed record Stage(string Title,string Details,int Id=0);
    internal sealed record Quest(string Title,Stage[] Stages,int Id=0) {
        public override string ToString()=>Title;
    }
    private static readonly Lazy<Quest[]> Catalog=new(Load);

    internal static IReadOnlyList<Quest> Read()=>Catalog.Value;
    private static Quest[] Load() {
        using var resource=typeof(QuestLogReference).Assembly.GetManifestResourceStream(LanguageResource)
            ??throw new IOException("Справочник Quest Log не включён в эту сборку.");
        using var memory=new MemoryStream();
        resource.CopyTo(memory);
        var bytes=memory.ToArray();
        if(!Convert.ToHexString(SHA256.HashData(bytes)).Equals(LanguageSha256,StringComparison.Ordinal))
            throw new IOException("Не совпала контрольная сумма справочника Quest Log.");
        return Parse(StrictUtf8.GetString(bytes));
    }

    private static Quest[] Parse(string resource) {
        var entries=new SortedDictionary<int,string>();
        using var reader=new StringReader(resource);
        while(reader.ReadLine() is string line) {
            line=line.Trim().TrimStart('\ufeff');
            if(line.Length<14||line[0]!='"'||line[9]!='"'||line[10]!=':'||
               !int.TryParse(line.AsSpan(1,8),NumberStyles.None,CultureInfo.InvariantCulture,out int id))
                continue;
            if(id<87010000||id>=87400000)continue;
            string value;
            try {value=JsonSerializer.Deserialize<string>(line[11..].Trim())??"";}
            catch(JsonException error){throw new IOException("Повреждена строка справочника Quest Log.",error);}
            if(!entries.TryAdd(id,value.Trim()))throw new IOException("Повторяющийся номер текста Quest Log.");
        }
        var result=new List<Quest>();
        foreach(var (id,title) in entries) {
            if(id%10000!=0||title.Length==0)continue;
            var stages=new List<Stage>();
            foreach(var (stageId,stageTitle) in entries) {
                if(stageId<=id||stageId>=id+10000||stageId%100!=0||stageTitle.Length==0)continue;
                stages.Add(new(stageTitle,entries.GetValueOrDefault(stageId+1,""),stageId));
            }
            if(stages.Count>0)result.Add(new(title,stages.ToArray(),id));
        }
        if(result.Count<30)throw new IOException("Не удалось прочитать полный справочник Quest Log.");
        return result.ToArray();
    }
}
