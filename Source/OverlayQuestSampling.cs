using System.Globalization;

namespace EldenRingLauncher;

/// <summary>Shows only validated predicates from a recently read local save. No process access.</summary>
internal sealed class OverlayQuestSampling : IDisposable {
    internal sealed record Source(string? Slot, ulong? CheckedLanAccount, string? Unsupported);
    internal sealed record Line(int Id,string Quest,string Stage);
    internal sealed record Snapshot(Line[] Lines,string Status);
    private static readonly Snapshot Empty=new([],"Ожидание сохранения");
    private static readonly Lazy<Dictionary<int,Line>> Catalog=new(()=>QuestLogReference.Read().SelectMany(
        q=>q.Stages.Select(s=>new Line(s.Id,q.Title,s.Title))).ToDictionary(s=>s.Id));
    private readonly CancellationTokenSource stop=new();
    private readonly Task run;
    private Snapshot latest=Empty;
    private int disposed;
    internal Snapshot Current=>Volatile.Read(ref latest);

    internal static Source SelectSource(PreparedRun launch) {
        var c=launch.Plan.Config;
        if(c.Enabled.HasFlag(Mods.Reforged))
            return new(null,null,"Для сейвов Reforged этапы не подтверждены");
        // Resolve once to this launch. Switching the Steam profile must not
        // make an existing overlay share a different account's quest data.
        ulong? account=c.CheckedLanAccount;
        uint user=c.ExperimentalLan?0:LanStage.ActiveUser();
        if(user!=0)account=76561197960265728UL+user;
        if(account is null)return new(null,null,"Аккаунт сохранения на запуске не подтверждён");
        if(c.Enabled==Mods.None)return new("sl2",account,null);
        if(launch.Plan.Coop is not null && AutoBuilder.CoopSaveExtension(c)=="co2" &&
            (launch.CoopRuntime is not null||c.Mode==LaunchMode.Standard))return new("co2",account,null);
        if(launch.Plan.Coop is null && c.Mode==LaunchMode.ModEngine3 &&
            launch.Toml!=null && c.Enabled.HasFlag(Mods.Voice))return new("voice",account,null);
        return new(null,null,"Формат этого игрового сейва не подтверждён");
    }

    internal OverlayQuestSampling(Source source) {
        if(source.Slot is null) {
            latest=new([],source.Unsupported??"Формат сейва не подтверждён");
            run=Task.CompletedTask;
        }else run=Task.Run(()=>ReadLoop(source,stop.Token));
    }

    // Remote resources contain numeric stage IDs only; render only known official labels.
    internal static Line[] FromIds(IEnumerable<int> ids) {
        try {
            var catalog=Catalog.Value;
            return ids.Take(6).Distinct().Where(catalog.ContainsKey).Select(id=>catalog[id]).Take(2).ToArray();
        }catch(Exception e) when(ContentScan.Recoverable(e)){return [];}
    }

    private static string? Account(Source source)=>source.CheckedLanAccount?.ToString(CultureInfo.InvariantCulture);

    internal static int? SelectIndex(CharacterSaveFormat.Entry[] now,CharacterSaveFormat.Entry[]? prior,int? latched) {
        var occupied=now.Where(x=>x.Active).ToArray();
        if(occupied.Length==1)return occupied[0].Index;
        if(prior is null)return null;
        var evidence=occupied.Where(x=> {
            var old=prior[x.Index-1];
            // Play time is used only when it increased in one matching character.
            return old.Active&&old.Name==x.Name&&x.Seconds>old.Seconds;
        }).ToArray();
        if(evidence.Length==1)return evidence[0].Index;
        if(evidence.Length>1)return null;
        if(latched is int i && i>=1 && i<=now.Length && now[i-1].Active &&
            prior[i-1].Active && now[i-1].Name==prior[i-1].Name && now[i-1].Seconds>=prior[i-1].Seconds)return i;
        return null;
    }

    private async Task ReadLoop(Source source,CancellationToken ct) {
        using var pace=new PeriodicTimer(TimeSpan.FromSeconds(5));
        CharacterSaveFormat.Entry[]? baseline=null;
        int? chosen=null;
        string? lastPath=null;
        (long Time,long Length)? lastComplete=null;
        try {
            do {
                ct.ThrowIfCancellationRequested();
                try {
                    string? id=Account(source);
                    if(id is null || !CharacterSaveStore.Account(id)) {
                        lastPath=null;lastComplete=null;baseline=null;chosen=null;
                        Volatile.Write(ref latest,new([],"Аккаунт сохранения не подтверждён"));continue;
                    }
                    var path=Path.Combine(CoopSaveImport.SavesRoot,id,"ER0000."+source.Slot);
                    if(!SignatureIndex.Eq(lastPath,path)) {
                        lastPath=path;lastComplete=null;baseline=null;chosen=null;
                    }
                    Disk.Check(path);
                    var info=new FileInfo(path);
                    if(!info.Exists) {
                        lastComplete=null;baseline=null;chosen=null;
                        Volatile.Write(ref latest,Empty);continue;
                    }
                    (long Time,long Length) stamp=(info.LastWriteTimeUtc.Ticks,info.Length);
                    if(lastComplete==stamp)continue;
                    // Read-only, with write/delete sharing: never prevent saves or lock a replaced save.
                    using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                    var heroes=CharacterSaveFormat.Read(file);
                    var index=SelectIndex(heroes,baseline,chosen);
                    Snapshot next;
                    if(index is not int found)
                        next=new([],heroes.Any(x=>x.Active)?"Ожидание подтверждения героя":"Ожидание сохранения героя");
                    else {
                        var quests=CharacterQuestProgress.Read(file,heroes[found-1]);
                        var lines=quests.Where(q=>q.State=="confirmed").Select(q=>(Quest:q,Stage:q.Stages.LastOrDefault(s=>s.State=="confirmed")))
                            .Where(x=>x.Stage is {Id:>0}).Take(2)
                            .Select(x=>new Line(x.Stage!.Id,x.Quest.Title,x.Stage.Title)).ToArray();
                        next=new(lines,lines.Length==0?"Нет подтверждённых этапов":"Последний сохранённый прогресс");
                    }
                    info.Refresh();ct.ThrowIfCancellationRequested();
                    if(!info.Exists||info.LastWriteTimeUtc.Ticks!=stamp.Time||info.Length!=stamp.Length) {
                        Volatile.Write(ref latest,Empty);continue;
                    }
                    baseline=heroes;chosen=index;lastComplete=stamp;
                    Volatile.Write(ref latest,next);
                }catch(Exception e) when(ContentScan.Recoverable(e) ||
                    e is InvalidDataException or ArgumentOutOfRangeException or OverflowException or System.Security.SecurityException) {
                    // A concurrently saved or unsupported file is not evidence.
                    lastComplete=null;
                    Volatile.Write(ref latest,new([],"Сейв сейчас не удалось подтвердить"));
                }
            }while(await pace.WaitForNextTickAsync(ct).ConfigureAwait(false));
        }catch(OperationCanceledException) when(ct.IsCancellationRequested){}
    }

    public void Dispose() {
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        stop.Cancel();
        _=run.ContinueWith(t=>{_=t.Exception;stop.Dispose();},TaskScheduler.Default);
        Volatile.Write(ref latest,Empty);
    }
}
