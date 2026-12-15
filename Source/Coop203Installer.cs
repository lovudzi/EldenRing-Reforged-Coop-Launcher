using System.IO.Compression;
namespace EldenRingLauncher;

internal static class Coop203Installer {
    internal const string Release="https://github.com/yuiamoroll/EldenRingSeamlessCoopRelease/releases/download/v2.0.3/_ersc_release_2_0_3.zip";
    internal const string ArchiveSha="dd784f4fd1ccfb387e6bc4adf85c6192b4becca47b85414f7275f3a489e773fa";
    internal static async Task<string> Install(string? previous,CancellationToken ct) {
        string home=Path.Combine(Workspace.Root,"mods","seamless-coop-2.0.3");
        Disk.Check(home);
        if(Directory.Exists(home)) {
            var selected=ModScanner.CoopDll(home);
            if(selected==null)throw new IOException("Рабочая папка 2.0.3 уже занята. Существующие файлы не изменены.");
            Coop203.VerifyDll(selected,ct);Coop203.ValidateLocale(home,ct);return home;
        }
        var dir=Path.GetDirectoryName(home)!;
        Directory.CreateDirectory(dir);
        string temporary=Path.Combine(dir,".coop-install-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        try {
            string zip=Path.Combine(temporary,"package.zip");
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));var stop=timeout.Token;
            using var client=new HttpClient();
            using var response=await client.GetAsync(Release,HttpCompletionOption.ResponseHeadersRead,stop);
            response.EnsureSuccessStatusCode();
            await using(var source=await response.Content.ReadAsStreamAsync(stop))
            await using(var target=new FileStream(zip,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                byte[] bytes=new byte[65536];int read;long total=0;
                while((read=await source.ReadAsync(bytes.AsMemory(),stop))!=0) {
                    if((total+=read)>32*1024*1024)throw new IOException("Архив Co-op больше ожидаемого.");
                    await target.WriteAsync(bytes.AsMemory(0,read),stop);
                }
            }
            if(!ConflictValidator.Match(ArchiveSha,ConflictValidator.Hash(zip,stop)))throw new IOException("Архив 2.0.3 не прошёл проверку SHA-256.");
            string staged=Path.Combine(temporary,"SeamlessCoop");
            using(var archive=ZipFile.OpenRead(zip))
                foreach(var name in new[]{"ersc.dll","ersc_settings.ini","locale/english.json","crashpad/crashpad_handler.exe"}) {
                    string path=Path.Combine(staged,name);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    var entry=archive.GetEntry("SeamlessCoop/"+name)??throw new IOException("В архиве отсутствует "+name+".");
                    await using var input=entry.Open();
                    await using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                    await input.CopyToAsync(output,stop);
                }
            Coop203.VerifyDll(Path.Combine(staged,"ersc.dll"),stop);
            Coop203.ValidateLocale(staged,stop);
            if(previous!=null&&Disk.Child(previous,"ersc_settings.ini") is string old&&Disk.FileOk(old)) {
                var oldIni=new IniDocument(old);
                if(IniDocument.PasswordOk(oldIni.Get("PASSWORD/cooppassword")))
                    new IniDocument(Path.Combine(staged,"ersc_settings.ini")).Save(new Dictionary<string,string>{{"PASSWORD/cooppassword",oldIni.Get("PASSWORD/cooppassword")!}});
                File.Delete(Path.Combine(staged,"ersc_settings.ini.bak"));
            }
            stop.ThrowIfCancellationRequested();Directory.Move(staged,home);return home;
        }catch(OperationCanceledException) when(!ct.IsCancellationRequested){throw new IOException("GitHub не завершил загрузку Seamless Co-op 2.0.3 вовремя.");}
        finally{Directory.Delete(temporary,true);}
    }
}
