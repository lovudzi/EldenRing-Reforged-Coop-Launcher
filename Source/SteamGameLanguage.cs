using System.Text;

namespace EldenRingLauncher;

internal sealed record SteamLanguageResult(string Summary,bool Pending=false);

internal static class SteamGameLanguage
{
    private const int Max=256*1024;
    private const string Desired="russian";
    private sealed record Token(string Text,int Start,int End,char Kind);
    private sealed record Node(string Key,Token? Value,List<Node>? Children,int Close);

    private static List<Token> Tokens(string text) {
        var tokens=new List<Token>();
        for(int i=0;i<text.Length;) {
            if(char.IsWhiteSpace(text[i])){i++;continue;}
            if(i+1<text.Length&&text[i]=='/'&&text[i+1]=='/') {
                int end=text.IndexOf('\n',i+2);
                i=end>=0?end+1:text.Length;continue;
            }
            int start=i;
            char current=text[i++];
            if(current is '{' or '}') {tokens.Add(new("",start,i,current));continue;}
            if(current!='"')throw new IOException("Неожиданный формат appmanifest_1245620.acf.");
            var b=new StringBuilder();bool complete=false;
            while(i<text.Length) {
                char c=text[i++];
                if(c=='"'){complete=true;break;}
                if(c=='\\'&&i<text.Length&&(text[i] is '\\' or '"'))c=text[i++];
                if(c is '\r' or '\n' or '\0')throw new IOException("Некорректная строка в appmanifest_1245620.acf.");
                b.Append(c);
            }
            if(!complete)throw new IOException("Незакрытая кавычка в appmanifest_1245620.acf.");
            tokens.Add(new(b.ToString(),start,i,'"'));
        }
        return tokens;
    }

    private static Node Read(string text) {
        var tokens=Tokens(text);
        int i=0;
        Node Next(int depth) {
            if(depth>32||i+1>=tokens.Count||tokens[i].Kind!='"')throw new IOException("Некорректная структура Steam ACF.");
            var key=tokens[i++];var value=tokens[i++];
            if(value.Kind=='"')return new(key.Text,value,null,0);
            if(value.Kind!='{')throw new IOException("Некорректная структура Steam ACF.");
            var nodes=new List<Node>();
            while(i<tokens.Count&&tokens[i].Kind!='}')nodes.Add(Next(depth+1));
            if(i==tokens.Count)throw new IOException("В Steam ACF не закрыт блок.");
            return new(key.Text,null,nodes,tokens[i++].Start);
        }
        var app=Next(0);
        if(i!=tokens.Count||!Is(app.Key,"AppState")||app.Children is null)throw new IOException("Не найден единственный блок AppState.");
        return app;
    }

    private static bool Is(string? a,string b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    private static Node? Child(Node node,string key) {
        var matches=node.Children?.Where(x=>Is(x.Key,key)).ToArray()??[];
        if(matches.Length>1)throw new IOException("Повторяющийся параметр Steam ACF: "+key);
        return matches.SingleOrDefault();
    }

    private static string? Manifest(string game) {
        if(!ModScanner.Game(game))return null;
        var full=Path.TrimEndingDirectorySeparator(Disk.Full(game));
        var parent=Path.GetDirectoryName(full);if(parent is null||!Is(Path.GetFileName(full),"Game"))return null;
        var common=Path.GetDirectoryName(parent);if(common is null||!Is(Path.GetFileName(common),"common"))return null;
        var dir=Path.GetDirectoryName(common);if(dir is null||!Is(Path.GetFileName(dir),"steamapps"))return null;
        var file=Path.Combine(dir,"appmanifest_1245620.acf");
        return Disk.FileOk(file)?file:null;
    }

    // Reading the selected app's Steam setting may help ERSC choose its own
    // item/menu translations. This never updates Steam or the game.
    internal static string? ReadConfigured(string game) {
        try {
            var file=Manifest(game);
            if(file is null)return null;
            var app=Read(Disk.ReadText(file,Max));
            if(Child(app,"appid")?.Value?.Text!="1245620"||
                !Is(Child(app,"installdir")?.Value?.Text,Path.GetFileName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Disk.Full(game)))!)))
                return null;
            return Child(app,"UserConfig") is {} user?Child(user,"language")?.Value?.Text:null;
        }catch(Exception e) when(ContentScan.Recoverable(e)){return null;}
    }

    private static readonly object Gate=new();
    internal static SteamLanguageResult Ensure(string? game,Func<bool>? steamRunning=null) {
        lock(Gate)return EnsureCore(game,steamRunning??GameLauncher.SteamRunning);
    }
    private static SteamLanguageResult EnsureCore(string? game,Func<bool> steamRunning) {
        try {
            var file=game is null?null:Manifest(game);
            if(file is null)return new("Steam: манифест выбранной установки Elden Ring не найден. Язык не изменён.");
            byte[] raw=Disk.ReadBytes(file,Max);
            bool bom=raw.AsSpan().StartsWith(new byte[]{239,187,191});
            string text=Disk.Utf8.GetString(raw.AsSpan(bom?3:0));
            var app=Read(text);
            if(Child(app,"appid")?.Value?.Text!="1245620"||
                !Is(Child(app,"installdir")?.Value?.Text,Path.GetFileName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Disk.Full(game!)))!)))
                return new("Steam: манифест не соответствует выбранной установке Elden Ring. Язык не изменён.");
            var user=Child(app,"UserConfig");
            if(user!=null&&user.Children is null)throw new IOException("UserConfig не является блоком.");
            var lang=user is null?null:Child(user,"language");
            if(lang!=null&&lang.Value is null)throw new IOException("language не является строкой.");
            if(Is(lang?.Value?.Text,Desired))return new("Steam: для Elden Ring уже задан русский язык.");
            if(steamRunning())return new("Steam работает: русский язык будет записан после выхода из Steam.",true);
            if(Child(app,"StateFlags")?.Value?.Text is string state&&state!="4")
                return new("Steam: установка игры не в обычном состоянии. Язык не изменён.");
            string nl=text.Contains("\r\n",StringComparison.Ordinal)?"\r\n":"\n";
            string next=lang?.Value is {} value
                ?text[..value.Start]+"\""+Desired+"\""+text[value.End..]
                :user is not null
                    ?text.Insert(user.Close,nl+"\t\t\"language\"\t\t\""+Desired+"\""+nl+"\t")
                    :text.Insert(app.Close,"\t\"UserConfig\""+nl+"\t{"+nl+
                        "\t\t\"language\"\t\t\""+Desired+"\""+nl+"\t}"+nl);
            // Validate again and use an optimistic, atomic replacement. Never rewrite mounted depots.
            if(Child(Child(Read(next),"UserConfig")!,"language")?.Value?.Text!=Desired)
                throw new IOException("Не удалось подтвердить новую запись языка.");
            if(steamRunning())return new("Steam запущен: изменение языка отложено до выхода.",true);
            Disk.Write(file,next,raw,bom);
            var actual=Child(Read(Disk.ReadText(file,Max)),"UserConfig");
            if(actual is null||Child(actual,"language")?.Value?.Text!=Desired)
                throw new IOException("Steam изменил манифест после записи.");
            return new("Steam: задан русский язык Elden Ring. Резервная копия манифеста сохранена.");
        }catch(Exception e) when(ContentScan.Recoverable(e)) {
            return new("Steam: язык не изменён. "+e.Message);
        }
    }
}
