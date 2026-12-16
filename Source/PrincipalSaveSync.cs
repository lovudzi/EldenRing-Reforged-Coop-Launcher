namespace EldenRingLauncher;

/// <summary>Sync one verified linked character, never a whole roster and never Steam or an ERR/vanilla conversion.</summary>
internal static class PrincipalSaveSync {
    internal sealed record Outcome(PrincipalCharacter Identity,string Message);
    private sealed record Linked(CharacterSaveStore.SlotInfo Mode,CharacterSaveFormat.Entry Hero,string Digest);
    internal static bool Supports(string? mode)=>mode is "co2" or "voice";
    internal static string Status(bool enabled,PrincipalCharacter? preferred,bool confirmed) {
        if(!enabled)return "Обычный режим сейвов · каждый режим отдельно";
        if(preferred is null||!confirmed)return "ГГ: назначьте героя в модовом сохранении";
        return Supports(preferred.Slot)?$"ГГ: {preferred.Name} · автоперенос между .co2 и .voice":
            $"ГГ: {preferred.Name} · автоперенос ERR пока недоступен";
    }
    internal static PrincipalCharacter Link(PrincipalCharacter preferred,string target,int index,uint seconds) {
        if(!Supports(preferred.Slot)||!Supports(target)||target==preferred.Slot||index is <1 or >10)return preferred;
        var links=preferred.Links is null?new Dictionary<string,int>(StringComparer.Ordinal):new(preferred.Links,StringComparer.Ordinal);
        links[target]=index;
        var minimum=preferred.MinSeconds is null?new Dictionary<string,uint>(StringComparer.Ordinal):new(preferred.MinSeconds,StringComparer.Ordinal);
        minimum[target]=seconds;
        return preferred with {Links=links,MinSeconds=minimum};
    }
    internal static PrincipalCharacter MarkStatEdit(PrincipalCharacter preferred,string account,string slot,
        int index,uint seconds,string before,string after) {
        if(preferred.Account!=account||!Supports(preferred.Slot)||!Supports(slot)||
            (preferred.Slot==slot?preferred.Index:preferred.Links?.GetValueOrDefault(slot))!=index||
            !ValidDigest(before)||!ValidDigest(after)||Same(before,after))return preferred;
        var pending=preferred.StatEdit;
        if(pending is not null&&pending.Slot==slot&&pending.Index==index&&pending.Seconds==seconds&&
            Same(pending.After,before)&&ValidDigest(pending.Before))before=pending.Before;
        return preferred with {StatEdit=new(slot,index,seconds,before,after)};
    }
    private static bool ValidDigest(string? hash)=>hash is {Length:32}&&hash.All(char.IsAsciiHexDigit);
    private static bool Same(string? a,string? b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    internal static bool MatchesEdit(PrincipalStatEdit? edit,string source,int index,uint seconds,string sourceDigest,
        uint targetSeconds,string targetDigest)=>
        edit is not null&&edit.Slot==source&&edit.Index==index&&edit.Seconds==seconds&&seconds==targetSeconds&&
        ValidDigest(edit.Before)&&ValidDigest(edit.After)&&!Same(edit.Before,edit.After)&&
        Same(edit.After,sourceDigest)&&Same(edit.Before,targetDigest);

    internal static Outcome Pull(string account,string target,PrincipalCharacter preferred,CancellationToken ct,
        string? root=null,string? backups=null,Action? closed=null) {
        if(preferred.Account!=account||!Supports(preferred.Slot)||!Supports(target))
            return new(preferred,"Автоперенос ГГ для этих режимов не подтверждён. Сохранения не изменены.");
        var slots=CharacterSaveStore.Inventory(account,root).Where(s=>Supports(s.Slot)&&s.Changed.HasValue).ToArray();
        if(!slots.Any(x=>x.Slot==target))
            return new(preferred,"В целевом режиме ещё нет файла сохранения. Автоперенос ГГ не выполнен.");
        Linked? Identify(CharacterSaveStore.SlotInfo m,int ix) {
            ct.ThrowIfCancellationRequested();
            if(ix is <1 or >10)return null;
            var rows=CharacterSaveFormat.Read(m.Path,true);
            var entry=rows[ix-1];
            if(!entry.Active||entry.Name!=preferred.Name||entry.Seconds<(preferred.MinSeconds?.GetValueOrDefault(m.Slot)??0)||rows.Count(e=>e.Active&&e.Name==entry.Name)!=1)return null;
            var stats=CharacterStatPreview.Read(m.Path,ix);
            return stats.Archetype==preferred.Archetype&&CharacterProvenance.VerifiedDigest(m.Path,ix) is {} digest
                ?new(m,entry,digest):null;
        }
        var anchor=slots.FirstOrDefault(x=>x.Slot==preferred.Slot);
        if(anchor is null||Identify(anchor,preferred.Index) is not {} first)
            return new(preferred,"Назначенный ГГ больше не подтверждается в своей ячейке. Сохранения не изменены.");
        var linked=new List<Linked>{first};
        foreach(var mode in slots.Where(x=>x.Slot!=preferred.Slot)) {
            int stored=preferred.Links?.GetValueOrDefault(mode.Slot)??0;
            if(stored!=0) {
                if(Identify(mode,stored) is {} match)linked.Add(match);
                else if(target==mode.Slot)return new(preferred,"Связанный герой изменился или ячейка занята. Автоперенос остановлен.");
            }else {
                // Initial link requires byte-identical verified body, not merely an equal name.
                var same=CharacterSaveFormat.Read(mode.Path,true).Where(e=>e.Active&&e.Name==preferred.Name).ToArray();
                if(same.Length==1&&Identify(mode,same[0].Index) is {} match&&match.Digest==first.Digest) {
                    preferred=Link(preferred,mode.Slot,match.Hero.Index,match.Hero.Seconds);linked.Add(match);
                }
            }
        }
        var to=linked.SingleOrDefault(x=>x.Mode.Slot==target);
        if(to is null)return new(preferred,"Целевой герой не связан. Сначала перенесите ГГ вручную в менеджере сохранений.");
        var newest=linked.OrderByDescending(x=>x.Hero.Seconds).First();
        PrincipalStatEdit? edit=null;
        if(newest.Hero.Seconds<=to.Hero.Seconds) {
            var edited=linked.FirstOrDefault(x=>x.Mode.Slot!=target&&MatchesEdit(preferred.StatEdit,x.Mode.Slot,x.Hero.Index,
                x.Hero.Seconds,x.Digest,to.Hero.Seconds,to.Digest));
            if(edited is null)
                return new(preferred,"Автоперенос ГГ: более свежего подтверждённого прогресса нет. Разошедшиеся копии не перезаписываются.");
            newest=edited;edit=preferred.StatEdit;
        }else if(newest.Mode.Slot==target)
            return new(preferred,"Автоперенос ГГ: целевая версия уже новее.");
        var result=CharacterSaveStore.SyncLinkedHero(account,newest.Mode.Slot,target,newest.Hero,to.Hero,newest.Digest,to.Digest,ct,root,backups,closed,edit);
        var next=preferred.MinSeconds is null?new Dictionary<string,uint>(StringComparer.Ordinal):new(preferred.MinSeconds,StringComparer.Ordinal);
        next[newest.Mode.Slot]=newest.Hero.Seconds;
        next[target]=newest.Hero.Seconds;
        return new(preferred with {MinSeconds=next,StatEdit=null},result.Message);
    }
}
