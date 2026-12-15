using Tomlyn;
using Tomlyn.Model;

namespace EldenRingLauncher;

internal enum ErrSettingsGroup { Screen, Network, Mods }

internal sealed record ErrOption(ErrSettingsGroup Group,string Key,string Caption,bool Default);

internal static class ErrSettings
{
    // Flat schema and defaults from the ERR 2.3.10.1 launcher serializer.
    internal static IReadOnlyList<ErrOption> Options { get; } = Array.AsReadOnly<ErrOption>([
        new(ErrSettingsGroup.Screen,"potato_no_grass","Скрыть траву",false),
        new(ErrSettingsGroup.Screen,"potato_no_shadows","Отключить тени",false),
        new(ErrSettingsGroup.Screen,"potato_no_erdtree","Скрыть Древо Эрд и Древо Теней",false),
        new(ErrSettingsGroup.Screen,"disable_mem_patch","Отключить экспериментальный патч памяти ME3",false),
        new(ErrSettingsGroup.Screen,"change_affinity","Не использовать логический процессор № 0",false),
        new(ErrSettingsGroup.Screen,"stutter_fix","Применять исправление микрофризов",true),
        new(ErrSettingsGroup.Network,"display_ping","Показывать значок задержки игроков",true),
        new(ErrSettingsGroup.Network,"display_ping_detail","Показывать задержку числом",false),
        new(ErrSettingsGroup.Network,"flash_taskbar_on_mp","Мигать на панели задач при подборе игроков",true),
        new(ErrSettingsGroup.Network,"foreground_window_on_mp","Выводить окно вперёд при подборе игроков",false),
        new(ErrSettingsGroup.Network,"enable_discord_rich_presence","Показывать активность Reforged в Discord",true),
        new(ErrSettingsGroup.Network,"discord_rpc_name","Discord: показывать имя персонажа",false),
        new(ErrSettingsGroup.Network,"discord_rpc_trivia","Discord: показывать сведения о персонаже",true),
        new(ErrSettingsGroup.Network,"discord_rpc_difficulty","Discord: показывать сложность",false),
        new(ErrSettingsGroup.Network,"discord_rpc_combat","Discord: показывать ход боя",true),
        new(ErrSettingsGroup.Network,"discord_rpc_deaths","Discord: показывать смерти",true),
        new(ErrSettingsGroup.Mods,"disable_ambient_music","Отключить фоновую музыку вне боёв с боссами",false),
        new(ErrSettingsGroup.Mods,"center_status_bars","Вернуть полосы состояния на исходное место",false),
        new(ErrSettingsGroup.Mods,"change_window_icon","Использовать значок Reforged для окна игры",true),
        new(ErrSettingsGroup.Mods,"change_window_name","Переименовать окно игры в ELDEN RING Reforged",false)
    ]);

    private const int MaxBytes=1024*1024;
    internal sealed record Snapshot(string Path,byte[]? Original,TomlTable Model) {
        internal bool Value(ErrOption option)=>Model.TryGetValue(option.Key,out var value)&&value is bool b?b:option.Default;
    }

    internal static Snapshot Read(string root) {
        string path=Path.Combine(root,"internals","modengine","dll","reforged.toml");
        Disk.Check(path);
        if(!Directory.Exists(Path.GetDirectoryName(path)!))throw new IOException("Не найдена папка internals\\modengine\\dll в Reforged.");
        if(Directory.Exists(path))throw new IOException("Путь к reforged.toml занят папкой.");
        byte[] before;
        try {before=Disk.ReadBytes(path,MaxBytes);}
        catch(FileNotFoundException){return new(path,null,Defaults());}
        try {
            var bytes=before.AsSpan();
            if(bytes.StartsWith(new byte[]{239,187,191}))bytes=bytes[3..];
            var parsed=Toml.Parse(Disk.Utf8.GetString(bytes));
            if(parsed.HasErrors)throw new IOException("В reforged.toml есть синтаксическая ошибка. Файл не изменён.");
            var model=parsed.ToModel();
            foreach(var option in Options)RequireType(model,option.Key,v=>v is bool);
            foreach(string extra in new[]{"enable_online","enable_logging","enable_gui","enable_debug_gui"})
                RequireType(model,extra,v=>v is bool);
            RequireType(model,"access_key",v=>v is string);
            RequireType(model,"debug_gui_keybind",v=>v is long l && l>=int.MinValue&&l<=int.MaxValue||v is int);
            return new(path,before,model);
        } catch(System.Text.DecoderFallbackException) {
            throw new IOException("reforged.toml не в UTF-8. Файл не изменён.");
        }
    }

    private static void RequireType(TomlTable model,string key,Func<object,bool> valid) {
        if(model.TryGetValue(key,out var v)&&!valid(v))
            throw new IOException("Недопустимый тип параметра в reforged.toml: "+key+". Файл не изменён.");
    }
    private static TomlTable Defaults() {
        var table=new TomlTable{{"enable_logging",true},{"enable_gui",true}};
        foreach(var option in Options)table[option.Key]=option.Default;
        return table;
    }

    internal static void Save(Snapshot snapshot,ErrSettingsGroup group,IReadOnlyDictionary<string,bool> changes) {
        var allowed=Options.Where(o=>o.Group==group).Select(o=>o.Key).ToHashSet(StringComparer.Ordinal);
        if(changes.Keys.Any(key=>!allowed.Contains(key)))
            throw new IOException("Попытка изменить параметры другой вкладки Reforged.");
        if(changes.Count==0&&snapshot.Original!=null)return;
        var model=new TomlTable();
        foreach(var item in snapshot.Model)model.Add(item.Key,item.Value);
        foreach(var item in changes)model[item.Key]=item.Value;
        Write(snapshot,model);
    }
    internal static bool EnsureInitialized(string root) {
        var snapshot=Read(root);
        if(snapshot.Original!=null)return false;
        Write(snapshot,snapshot.Model);
        return true;
    }
    private static void Write(Snapshot snapshot,TomlTable model) {
        string rendered=Toml.FromModel(model);
        bool bom=snapshot.Original?.AsSpan().StartsWith(new byte[]{239,187,191})==true;
        Disk.Write(snapshot.Path,rendered,snapshot.Original,bom,createOnly:snapshot.Original is null);
    }
}
