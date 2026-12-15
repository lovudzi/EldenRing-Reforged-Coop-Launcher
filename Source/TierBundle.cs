namespace EldenRingLauncher;

internal static class TierBundle {
    private static readonly object Gate=new();
    private static string ArchiveName=>Components.ArchiveName(Components.TierGame);
    internal static string DirectoryPath(string root)=>Path.Combine(root,"tools","easytier-game");
    private static string? Verified(string root,CancellationToken ct)=>
        Components.Verified(Components.TierGame,Path.Combine(DirectoryPath(root),Components.TierGame.Leaf),ct);
    private static string InstallArchive(string root,string archive,CancellationToken ct)=>
        Components.Install(Components.TierGame,archive,ct,DirectoryPath(root));
    internal static void InstallIfProvided(string root,string source,CancellationToken ct) {
        lock(Gate) {
            ct.ThrowIfCancellationRequested();
            if(Verified(root,ct)!=null)return;
            var archive=Path.Combine(source,ArchiveName);
            if(Disk.FileOk(archive))InstallArchive(root,archive,ct);
        }
    }
    internal static string? FindInstalled(CancellationToken ct)=>
        Verified(AppContext.BaseDirectory,ct)??Verified(Workspace.Root,ct)??Components.Find(Components.TierGame,null,null,ct);
    internal static string Default(CancellationToken ct) {
        lock(Gate) {
            ct.ThrowIfCancellationRequested();
            string root=AppContext.BaseDirectory;
            if(FindInstalled(ct) is string already)return already;
            foreach(string folder in new[]{root,Path.Combine(root,"tools"),Workspace.Root}) {
                var archive=Path.Combine(folder,ArchiveName);
                if(!Disk.FileOk(archive))continue;
                try{return InstallArchive(root,archive,ct);}
                catch(Exception e) when(e is UnauthorizedAccessException || e is IOException&&(e.HResult&0xffff)==5){
                    return InstallArchive(Workspace.Root,archive,ct);
                }
            }
            throw new IOException("Не найден проверенный EasyTier Game. Установите его через «Настройки → Компоненты сети» или положите официальный "+ArchiveName+" рядом с лаунчером.");
        }
    }
}
