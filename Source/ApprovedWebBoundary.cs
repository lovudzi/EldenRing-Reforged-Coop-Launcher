using System.Text.Json;
namespace EldenRingLauncher;

internal static class ApprovedWebBoundary {
    internal const int MaxMessageChars=32768;
    internal static bool IsAssetOrigin(Uri uri)=>uri.IsAbsoluteUri&&uri.Scheme=="https"&&uri.Host=="launcher.invalid"&&
        uri.IsDefaultPort&&uri.UserInfo.Length==0;
    internal static bool IsDocument(string? value)=>Uri.TryCreate(value,UriKind.Absolute,out var uri)&&
        IsAssetOrigin(uri)&&uri.AbsolutePath=="/index.html"&&uri.Query.Length==0;
    internal static bool TryCommand(string json,IReadOnlySet<string> allowed,out string action,out JsonElement message) {
        action="";message=default;
        if(json.Length is 0 or >MaxMessageChars)return false;
        try {
            using var document=JsonDocument.Parse(json,new JsonDocumentOptions{MaxDepth=4});
            var root=document.RootElement;
            if(root.ValueKind!=JsonValueKind.Object)return false;
            var fields=new HashSet<string>(StringComparer.Ordinal);
            string? found=null;
            foreach(var p in root.EnumerateObject()) {
                if(!fields.Add(p.Name))return false;
                switch(p.Name) {
                    case "action" when p.Value.ValueKind==JsonValueKind.String:found=p.Value.GetString();break;
                    case "arg" when p.Value.ValueKind==JsonValueKind.String:break;
                    case "value" when p.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null:break;
                    case "source" or "target" when p.Value.ValueKind==JsonValueKind.String:break;
                    case "token" when p.Value.ValueKind==JsonValueKind.String:break;
                    case "values" when p.Value.ValueKind==JsonValueKind.Array:break;
                    case "index" when p.Value.ValueKind==JsonValueKind.Number:break;
                    default:return false;
                }
            }
            if(found is null||!allowed.Contains(found))return false;
            bool ValidHeroIndex()=>root.GetProperty("index").TryGetInt32(out int ix)&&ix is >=1 and <=10;
            if(found=="hero.transfer") {
                if(!fields.SetEquals(["action","source","target","index"])||!ValidHeroIndex())return false;
            }else if(found=="stat.apply") {
                if(!fields.SetEquals(["action","source","index","token","values"])||!ValidHeroIndex()||
                   root.GetProperty("token").GetString() is not {Length:64} token||!token.All(Uri.IsHexDigit))return false;
                var values=root.GetProperty("values");
                if(values.GetArrayLength()!=8||values.EnumerateArray().Any(v=>v.ValueKind!=JsonValueKind.Number||
                   !v.TryGetInt32(out int x)||x is <1 or >99))return false;
            }else if(fields.Overlaps(["source","target","index","token","values"]))return false;
            action=found;message=root.Clone();return true;
        }catch(JsonException){return false;}
    }
}
