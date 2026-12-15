namespace EldenRingLauncher;

internal sealed record LayoutMove(string Scope,string Before,string After);
internal static class ModLayoutMove
{
    internal static LayoutMove? Plan(string? scope,string? package) {
        if(scope is null||package is null||!Directory.Exists(scope)||!Directory.Exists(package))return null;
        scope=Path.TrimEndingDirectorySeparator(Disk.Full(scope));package=Path.TrimEndingDirectorySeparator(Disk.Full(package));
        Disk.Check(scope);Disk.Check(package);
        if(!AutoBuilder.Inside(package,scope))return null;
        string rel=Path.GetRelativePath(scope,package);
        if(rel.Split(Path.DirectorySeparatorChar).Length<2)return null; // Already a direct package inside the chosen root.
        string dest=Path.Combine(scope,Path.GetFileName(package));
        if(!SignatureIndex.Eq(Path.GetPathRoot(dest),Path.GetPathRoot(package)))return null;
        Disk.Check(dest);
        if(Directory.Exists(dest)||File.Exists(dest))throw new IOException("Целевая папка уже существует. Она не будет перезаписана.");
        // Vendor profiles/scripts commonly use relative paths from a wrapper.
        // Leave those layouts mounted directly rather than invalidating a working launch route.
        for(string? p=Path.GetDirectoryName(package);p!=null&&SignatureIndex.Below(p,scope);p=Path.GetDirectoryName(p))
            if(Directory.EnumerateFiles(p).Any(f=>Path.GetExtension(f).ToLowerInvariant() is ".me3" or ".bat" or ".cmd"))
                throw new IOException("В обёртке есть готовый профиль или скрипт. Его пути могут сломаться; лаунчер уже использует вложенную папку напрямую.");
        return new(scope,package,dest);
    }
    internal static LauncherConfig Apply(LayoutMove plan,LauncherConfig c,Action<LauncherConfig> save) {
        var current=Plan(plan.Scope,plan.Before);
        if(current!=plan)throw new IOException("Структура каталога изменилась. Проверьте путь ещё раз.");
        if(new[]{c.Game,c.Steam,c.Engine,c.Me3Executable,c.EasyTierCore,Workspace.Root}.Any(p=>p!=null&&SignatureIndex.Below(p,plan.Before)))
            throw new IOException("Внутри находятся файлы игры или самого лаунчера. Перемещение отменено.");
        string? Rewrite(string? path)=>path!=null&&SignatureIndex.Below(path,plan.Before)?
            (SignatureIndex.Eq(path,plan.Before)?plan.After:Path.Combine(plan.After,Path.GetRelativePath(plan.Before,path))):path;
        var next=c with {Reforged=Rewrite(c.Reforged),Voice=Rewrite(c.Voice),VoiceDubPath=Rewrite(c.VoiceDubPath),
            VoiceOverPath=Rewrite(c.VoiceOverPath),Coop=Rewrite(c.Coop),Fps=Rewrite(c.Fps),Quest=Rewrite(c.Quest),
            Me3Profile=Rewrite(c.Me3Profile),VanillaMessages=Rewrite(c.VanillaMessages),Patches=Rewrite(c.Patches)??c.Patches};
        Directory.Move(plan.Before,plan.After);ContentScan.Invalidate();
        try {save(next);return next;}
        catch(Exception ex) {
            try {Directory.Move(plan.After,plan.Before);ContentScan.Invalidate();}
            catch(Exception rollback){throw new IOException("Путь не сохранён, автоматически вернуть папку не удалось. Файлы остались в "+plan.After,new AggregateException(ex,rollback));}
            throw;
        }
    }
}
