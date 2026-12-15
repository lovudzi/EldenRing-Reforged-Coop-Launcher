namespace EldenRingLauncher;

internal static class VoiceAutoSave
{
    internal static LauncherConfig Select(LauncherConfig c,VoiceEdition edition) {
        if(ShimonVoice.Find(c.Voice) is {} package) {
            return c with {SelectedVoiceEdition=edition,Voice=package.Root,VoiceDubPath=package.Root,
                VoiceOverPath=package.Overlay is null?null:package.Root,Patch=null,
                Mode=c.Enabled.HasFlag(Mods.Voice)?LaunchMode.ModEngine3:c.Mode};
        }
        var mapped=VoiceEditions.MappedPath(c,edition);
        var other=VoiceEditions.MappedPath(c,edition==VoiceEdition.Dub?VoiceEdition.VoiceOver:VoiceEdition.Dub);
        var path=Directory.Exists(mapped)?mapped:
            ModScanner.VoiceData(c.Voice) is string direct&&!SignatureIndex.Eq(direct,other)?direct:null;
        var next=c with {SelectedVoiceEdition=edition,Voice=path,Patch=null,
            Mode=c.Enabled.HasFlag(Mods.Voice)?LaunchMode.ModEngine3:c.Mode};
        return edition==VoiceEdition.Dub?next with {VoiceDubPath=path}:next with {VoiceOverPath=path};
    }

    internal static void Commit(LauncherConfig next,Action<LauncherConfig> saveConfig) {
        if(next.SelectedVoiceEdition is not VoiceEdition edition||ShimonVoice.Find(next.Voice) is not {} shimon) {
            saveConfig(next);
            return;
        }
        string path=shimon.ModeFile;
        var before=Disk.FileOk(path)?Disk.ReadBytes(path,4096):null;
        ShimonVoice.WriteChoice(shimon,edition);
        var written=Disk.ReadBytes(path,4096);
        try {saveConfig(next);}
        catch(Exception original) {
            try {
                if((before is null||!before.AsSpan().SequenceEqual(written))&&
                    Disk.ReadBytes(path,4096).AsSpan().SequenceEqual(written)) {
                    if(before is null)File.Delete(path);
                    else {
                        bool bom=before.AsSpan().StartsWith(new byte[]{239,187,191});
                        Disk.Write(path,Disk.Utf8.GetString(before.AsSpan(bom?3:0)),written,bom);
                    }
                }
            }catch(Exception rollback) when(ContentScan.Recoverable(rollback)) {
                throw new IOException("Не сохранён выбор озвучки и не удалось вернуть прежний VoiceMode.txt: "+rollback.Message,original);
            }
            throw;
        }
    }
}
