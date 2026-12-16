using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EldenRingLauncher;

internal sealed record UpdatePackageInfo(Version BaseVersion, Version TargetVersion, string BaseSha256,
    string TargetSha256, long TargetSize, string Kind, string PayloadSha256, long PayloadSize);

internal sealed record VerifiedUpdateInstaller(Uri Url, Version Version, string Sha256);

internal sealed class UpdateBaseMismatchException(UpdatePackageInfo package, string message) : IOException(message)
{
    internal UpdatePackageInfo Package { get; } = package;
    internal VerifiedUpdateInstaller? Installer { get; set; }
}

/// <summary>Updates only this launcher's self-contained Windows x64 executable. Never handles game files.</summary>
internal static class LauncherUpdate
{
    internal const string PublicKeyResource = "EldenRingLauncher.UpdatePublicKey.pem";
    internal const string ReleaseApi = "https://api.github.com/repos/lovudzi/EldenRing-Reforged-Coop-Launcher/releases/latest";
    // The Windows host uses this seam to coordinate with the optional native tray.
    internal static Action<string,Action> ReplaceOwnedImage { get; set; } = (_,change) => change();
    internal const string WorkerArgument = "--apply-launcher-update";
    internal const long MaxFileBytes = 768L * 1024 * 1024;
    private const int MaxManifestBytes = 16384;
    private const int MaxReleaseBytes = 2 * 1024 * 1024;
    private const int MaxDeltaOpBytes = 4 * 1024 * 1024;
    private const string StagePrefix = ".elden-launcher-update-";
    internal static Version CurrentVersion => typeof(LauncherUpdate).Assembly.GetName().Version ?? new Version(0, 0, 0, 0);
    internal static bool Availability
    {
        get
        {
            try { using var key = Pin(); return true; }
            catch (Exception ex) when (ex is IOException or InvalidDataException or CryptographicException or ArgumentException) { return false; }
        }
    }

    private static ECDsa Pin()
    {
        using var resource = typeof(LauncherUpdate).Assembly.GetManifestResourceStream(PublicKeyResource)
            ?? throw new InvalidDataException("Публичный ключ обновлений не встроен. Автоматическая установка отключена.");
        if (resource.Length is < 80 or > 4096) throw new InvalidDataException("Некорректный публичный ключ обновлений.");
        using var text = new StreamReader(resource, Encoding.UTF8, false);
        var pem = text.ReadToEnd().Trim();
        if (!pem.StartsWith("-----BEGIN PUBLIC KEY-----", StringComparison.Ordinal) ||
            !pem.EndsWith("-----END PUBLIC KEY-----", StringComparison.Ordinal) ||
            pem.IndexOf("-----BEGIN", 5, StringComparison.Ordinal) >= 0)
            throw new InvalidDataException("Ожидался один публичный ключ ECDSA P-256.");
        var key = ECDsa.Create();
        try
        {
            key.ImportFromPem(pem);
            if (key.ExportParameters(false).Curve.Oid.Value != "1.2.840.10045.3.1.7")
                throw new InvalidDataException("Ключ обновлений не ECDSA P-256.");
            return key;
        }
        catch { key.Dispose(); throw; }
    }

    internal static UpdatePackageInfo InspectLocal(string packagePath)
    {
        using var key = Pin();
        using var stream = OpenPackage(packagePath);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var update = ReadPackage(archive, key, CurrentVersion);
        using var source = File.OpenRead(LauncherExecutable());
        CheckBase(source, update);
        return update;
    }

    internal static async Task<string> DownloadLatestAsync(CancellationToken cancellationToken = default)
    {
        // Abort before networking when no publisher pin is available.
        using (var key = Pin()) { }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(10));
        cancellationToken = deadline.Token;
        using var client = GithubClient(TimeSpan.FromMinutes(10));
        var metadata=await LatestReleaseAsync(client,cancellationToken).ConfigureAwait(false)
            ??throw new IOException("В репозитории GitHub пока нет опубликованных релизов.");
        Version latest=FullReleaseVersion(metadata);
        if(latest<=CurrentVersion)throw new IOException($"Обновлений нет. Текущая версия {CurrentVersion.ToString(3)}; GitHub: {latest.ToString(3)}.");
        var (url,size,revision)=FindReleaseAsset(metadata);
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "EldenRingLauncher", "Updates");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "download-" + Guid.NewGuid().ToString("N") + ".elp");
        try
        {
            using var response = await GetAssetAsync(client, url, cancellationToken).ConfigureAwait(false);
            if (response.Content.Headers.ContentLength is long header && header != size)
                throw new InvalidDataException("Размер файла GitHub отличается от размера в релизе.");
            using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await CopyLimitedAsync(body, output, size, cancellationToken).ConfigureAwait(false);
                if (output.Length != size) throw new InvalidDataException("Загрузка обновления была прервана.");
                output.Flush(true);
            }
            try
            {
                var update = await Task.Run(() => InspectLocal(path), cancellationToken).ConfigureAwait(false);
                if (update.TargetVersion.Major != revision || update.TargetVersion != latest)
                    throw new InvalidDataException("Версия в подписи не соответствует тегу релиза GitHub.");
            }
            catch (UpdateBaseMismatchException failure)
            {
                if (failure.Package.TargetVersion.Major != revision || failure.Package.TargetVersion != latest)
                    throw new InvalidDataException("Версия в подписи не соответствует тегу релиза GitHub.");
                failure.Installer = FindVerifiedInstaller(metadata, failure.Package);
                throw;
            }
            return path;
        }
        catch { TryDelete(path); throw; }
    }

    private static HttpClient GithubClient(TimeSpan timeout) {
        var client=new HttpClient(new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false,AutomaticDecompression=DecompressionMethods.None}){Timeout=timeout};
        client.DefaultRequestHeaders.UserAgent.ParseAdd("EldenRingLauncher-Updater/1.0");
        return client;
    }
    private static async Task<byte[]?> LatestReleaseAsync(HttpClient client,CancellationToken ct) {
        using var request=new HttpRequestMessage(HttpMethod.Get,ReleaseApi);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);
        if(response.StatusCode==HttpStatusCode.NotFound)return null;
        response.EnsureSuccessStatusCode();
        if(response.Content.Headers.ContentLength>MaxReleaseBytes)throw new InvalidDataException("Ответ GitHub превышает допустимый размер.");
        using var body=await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var metadata=new MemoryStream();
        await CopyLimitedAsync(body,metadata,MaxReleaseBytes,ct).ConfigureAwait(false);
        return metadata.ToArray();
    }
    internal static async Task<int?> LatestRevisionAsync(CancellationToken ct) => (await LatestVersionAsync(ct).ConfigureAwait(false))?.Major;

    internal static async Task<Version?> LatestVersionAsync(CancellationToken ct) {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        using var client=GithubClient(TimeSpan.FromSeconds(20));
        try {
            var data=await LatestReleaseAsync(client,deadline.Token).ConfigureAwait(false);
            return data is null?null:FullReleaseVersion(data);
        }catch(OperationCanceledException) when(!ct.IsCancellationRequested) {
            throw new IOException("GitHub не ответил на запрос проверки обновления.");
        }
    }
    internal static int ReleaseRevision(byte[] bytes) {
        using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=20});
        return ReleaseTag(doc.RootElement).Revision;
    }
    internal static Version FullReleaseVersion(byte[] bytes) {
        using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=20});
        return ReleaseTag(doc.RootElement).FullVersion;
    }
    private static (string Tag,string Digits,int Revision,Version FullVersion) ReleaseTag(JsonElement r) {
        if (r.GetProperty("draft").GetBoolean() || r.GetProperty("prerelease").GetBoolean())
            throw new InvalidDataException("GitHub вернул не стабильный релиз.");
        var tag = r.GetProperty("tag_name").GetString() ?? "";
        var parts=tag.StartsWith('R')?[tag[1..],"0","0"]:
            tag.StartsWith('v')?tag[1..].Split('.'):Array.Empty<string>();
        static bool ValidPart(string part) => part.Length is >=1 and <=5 &&
            (part.Length==1 || part[0]!='0') && part.All(char.IsAsciiDigit) &&
            int.TryParse(part,out int number) && number<=65534;
        if(parts.Length!=3||!parts.All(ValidPart)||parts[0]=="0")
            throw new InvalidDataException("Неизвестный тег релиза.");
        int revision=int.Parse(parts[0]),minor=int.Parse(parts[1]),build=int.Parse(parts[2]);
        return (tag,parts[0],revision,new Version(revision,minor,build,0));

    }
    internal static (Uri Url, long Size, int Revision) FindReleaseAsset(byte[] bytes)
    {
        using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=20});
        var r=doc.RootElement;
        var (tag,digits,revision,_)=ReleaseTag(r);
        var prefix = "https://github.com/lovudzi/EldenRing-Reforged-Coop-Launcher/releases/download/";
        var stem = "Launcher_Update_R" + digits;
        Uri? url = null;
        long size = 0;
        foreach (var asset in r.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString();
            if (name != stem + ".zip" && name != stem + ".elp") continue;
            var expected = new Uri(prefix + tag + "/" + name);
            if (url is not null || asset.GetProperty("browser_download_url").GetString() != expected.AbsoluteUri ||
                asset.GetProperty("state").GetString() != "uploaded" ||
                !asset.GetProperty("size").TryGetInt64(out size) || size is < 1 or > MaxFileBytes)
                throw new InvalidDataException("Обновление в релизе GitHub не прошло проверку.");
            url = expected;
        }
        if (url is null) throw new InvalidDataException("В последнем релизе GitHub нет подписанного пакета " + stem + ".zip.");
        return (url, size, revision);
    }

    // GitHub asset metadata alone is not trust: the digest and size must be the exact
    // target EXE bytes already authenticated by the publisher-signed manifest.
    internal static VerifiedUpdateInstaller? FindVerifiedInstaller(byte[] bytes, UpdatePackageInfo signed)
    {
        using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=20});
        var r=doc.RootElement;
        var (tag,_,_,version)=ReleaseTag(r);
        if(version!=signed.TargetVersion||signed.TargetSize is <256 or >MaxFileBytes||
            !r.TryGetProperty("assets",out var assets)||assets.ValueKind!=JsonValueKind.Array)return null;
        const string filename="EldenRingLauncher_Setup.exe";
        var expected=new Uri("https://github.com/lovudzi/EldenRing-Reforged-Coop-Launcher/releases/download/"+tag+"/"+filename);
        VerifiedUpdateInstaller? match=null;
        foreach(var asset in assets.EnumerateArray()) {
            if(asset.ValueKind!=JsonValueKind.Object||!TextEqual(asset,"name",filename))continue;
            if(match is not null||!TextEqual(asset,"browser_download_url",expected.AbsoluteUri)||
                !TextEqual(asset,"state","uploaded")||!asset.TryGetProperty("size",out var size)||
                size.ValueKind!=JsonValueKind.Number||!size.TryGetInt64(out long length)||length!=signed.TargetSize||
                !TextEqual(asset,"digest","sha256:"+signed.TargetSha256,StringComparison.OrdinalIgnoreCase))return null;
            match=new(expected,version,signed.TargetSha256);
        }
        return match;

        static bool TextEqual(JsonElement node,string key,string text,StringComparison comparison=StringComparison.Ordinal)
            =>node.TryGetProperty(key,out var property)&&property.ValueKind==JsonValueKind.String&&
                string.Equals(property.GetString(),text,comparison);
    }

    private static async Task<HttpResponseMessage> GetAssetAsync(HttpClient client, Uri trustedReleaseUrl, CancellationToken ct)
    {
        Uri url = trustedReleaseUrl;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return response;
            var where = response.Headers.Location;
            int status = (int)response.StatusCode;
            response.Dispose();
            if (status is not (301 or 302 or 303 or 307 or 308) || where is null || !where.IsAbsoluteUri ||
                where.Scheme != "https" || where.Host != "release-assets.githubusercontent.com" || !where.IsDefaultPort ||
                where.UserInfo.Length != 0 || !where.AbsolutePath.StartsWith("/github-production-release-asset/", StringComparison.Ordinal))
                throw new HttpRequestException("GitHub не выдал разрешённый адрес загрузки обновления (HTTP " + status + ").");
            url = where;
        }
        throw new HttpRequestException("Слишком много перенаправлений от GitHub.");
    }

    private static async Task CopyLimitedAsync(Stream input, Stream output, long max, CancellationToken ct)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(131072);
        try
        {
            long length = 0;
            int count;
            while ((count = await input.ReadAsync(buffer.AsMemory(0, 131072), ct).ConfigureAwait(false)) != 0)
            {
                length += count;
                if (length > max) throw new InvalidDataException("Превышен допустимый размер загрузки.");
                await output.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static FileStream OpenPackage(string path)
    {
        if (!string.Equals(Path.GetExtension(path), ".elp", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Выберите пакет обновления .elp или .zip.");
        var result = File.OpenRead(path);
        try
        {
            ValidateZipDirectory(result);
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    internal static void ValidateZipDirectory(Stream source)
    {
        if (source.Length is < 22 or > MaxFileBytes)
            throw new InvalidDataException("Недопустимый размер пакета обновления.");
        // Reject directory/entry bombs before ZipArchive allocates its entry table. No ZIP64/multi-volume/comments.
        source.Position = source.Length - 22;
        Span<byte> tail = stackalloc byte[22];
        source.ReadExactly(tail);
        var centralLen = BinaryPrimitives.ReadUInt32LittleEndian(tail[12..]);
        var centralOffset = BinaryPrimitives.ReadUInt32LittleEndian(tail[16..]);
        if (BinaryPrimitives.ReadUInt32LittleEndian(tail) != 0x06054b50 ||
            BinaryPrimitives.ReadUInt32LittleEndian(tail[4..]) != 0 ||
            BinaryPrimitives.ReadUInt16LittleEndian(tail[8..]) != 3 ||
            BinaryPrimitives.ReadUInt16LittleEndian(tail[10..]) != 3 ||
            BinaryPrimitives.ReadUInt16LittleEndian(tail[20..]) != 0 ||
            centralLen is < 138 or > 4096 ||
            (long)centralOffset + centralLen != source.Length - 22)
            throw new InvalidDataException("Недопустимый каталог ZIP в пакете обновления.");
        Span<byte> record = stackalloc byte[46];
        source.Position = centralOffset;
        long remaining = centralLen;
        for (int i = 0; i < 3; i++)
        {
            if (remaining < record.Length) throw new InvalidDataException("Повреждён каталог ZIP.");
            source.ReadExactly(record);
            int next = BinaryPrimitives.ReadUInt16LittleEndian(record[28..]) +
                BinaryPrimitives.ReadUInt16LittleEndian(record[30..]) +
                BinaryPrimitives.ReadUInt16LittleEndian(record[32..]);
            if (BinaryPrimitives.ReadUInt32LittleEndian(record) != 0x02014b50 ||
                BinaryPrimitives.ReadUInt16LittleEndian(record[34..]) != 0 ||
                BinaryPrimitives.ReadUInt32LittleEndian(record[42..]) >= centralOffset ||
                next is < 1 or > 1024 || next > remaining - record.Length)
                throw new InvalidDataException("Повреждена запись каталога ZIP.");
            remaining -= record.Length + next;
            source.Position += next;
        }
        if (remaining != 0) throw new InvalidDataException("Лишние записи каталога ZIP.");
        source.Position = 0;
    }

    internal static UpdatePackageInfo ReadPackage(ZipArchive archive, ECDsa pinnedKey, Version current)
    {
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName is not ("manifest.json" or "manifest.sig" or "launcher.exe" or "launcher.delta")
                || entries.Count >= 3 || !entries.TryAdd(entry.FullName, entry))
                throw new InvalidDataException("Пакет обновлений должен содержать только манифест, подпись и один файл обновления.");
        }
        if (!entries.TryGetValue("manifest.json", out var manifestEntry) || !entries.TryGetValue("manifest.sig", out var signature))
            throw new InvalidDataException("Нет подписанного манифеста обновления.");
        var manifest = ReadSmall(manifestEntry, MaxManifestBytes);
        var sig = ReadSmall(signature, 128);
        if (!pinnedKey.VerifyData(manifest, sig, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
            throw new InvalidDataException("Подпись пакета не соответствует ключу изготовителя лаунчера.");
        using var doc = JsonDocument.Parse(manifest, new JsonDocumentOptions { MaxDepth = 2 });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Манифест не является объектом.");
        var fields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in root.EnumerateObject())
        {
            if (field.Name is not ("format" or "baseVersion" or "targetVersion" or "baseSha256" or "targetSha256" or
                "targetSize" or "kind" or "payloadSha256" or "payloadSize") || !fields.Add(field.Name))
                throw new InvalidDataException("Некорректные поля манифеста.");
        }
        if (fields.Count != 9 || root.GetProperty("format").GetInt32() != 1)
            throw new InvalidDataException("Неизвестный формат манифеста.");
        var parsed = new UpdatePackageInfo(
            ParseVersion(root.GetProperty("baseVersion").GetString()), ParseVersion(root.GetProperty("targetVersion").GetString()),
            ParseHash(root.GetProperty("baseSha256").GetString()), ParseHash(root.GetProperty("targetSha256").GetString()),
            root.GetProperty("targetSize").GetInt64(), root.GetProperty("kind").GetString() ?? "",
            ParseHash(root.GetProperty("payloadSha256").GetString()), root.GetProperty("payloadSize").GetInt64());
        if (parsed.TargetVersion <= current || parsed.TargetVersion <= parsed.BaseVersion)
            throw new InvalidDataException("Пакет пытается установить текущую или более старую версию.");
        string payloadName = parsed.Kind switch
        { "full" => "launcher.exe", "delta" => "launcher.delta", _ => throw new InvalidDataException("Неизвестный тип обновления.") };
        if (parsed.TargetSize is < 256 or > MaxFileBytes || parsed.PayloadSize is < 1 or > MaxFileBytes ||
            !entries.TryGetValue(payloadName, out var payload) || payload.Length != parsed.PayloadSize)
            throw new InvalidDataException("Некорректные файлы или размеры в пакете обновления.");
        if (parsed.Kind == "full" && (parsed.TargetSha256 != parsed.PayloadSha256 || parsed.TargetSize != parsed.PayloadSize))
            throw new InvalidDataException("Хеш или размер полного обновления не соответствует целевому файлу.");
        using var data = payload.Open();
        if (!HashMatches(data, parsed.PayloadSha256, parsed.PayloadSize))
            throw new InvalidDataException("Контрольная сумма пакета обновления не совпадает.");
        if(parsed.BaseVersion!=current)
            throw new UpdateBaseMismatchException(parsed,$"Патч предназначен для R{parsed.BaseVersion.ToString(3)}, а установлена R{current.ToString(3)}.");
        return parsed;
    }

    private static Version ParseVersion(string? value)
    {
        if (value is null || value.Length is < 7 or > 32 || !Version.TryParse(value, out var version) ||
            version.Revision < 0 || version.ToString(4) != value)
            throw new InvalidDataException("Требуется полная версия лаунчера из четырёх чисел.");
        return version;
    }

    private static string ParseHash(string? value)
    {
        if (value is null || value.Length != 64 || !value.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Некорректная контрольная сумма SHA-256.");
        return value.ToUpperInvariant();
    }

    private static byte[] ReadSmall(ZipArchiveEntry entry, int max)
    {
        if (entry.Length is < 1 || entry.Length > max) throw new InvalidDataException("Превышен размер служебного файла обновления.");
        using var input = entry.Open();
        byte[] bytes = new byte[(int)entry.Length];
        input.ReadExactly(bytes);
        if (input.ReadByte() != -1) throw new InvalidDataException("Размер файла не совпадает.");
        return bytes;
    }

    private static bool HashMatches(Stream input, string expected, long exactLength)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] bytes = ArrayPool<byte>.Shared.Rent(131072);
        try
        {
            long count = 0;
            int read;
            while ((read = input.Read(bytes, 0, 131072)) != 0)
            {
                count += read;
                if (count > exactLength) return false;
                hash.AppendData(bytes, 0, read);
            }
            return count == exactLength &&
                CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), Convert.FromHexString(expected));
        }
        finally { ArrayPool<byte>.Shared.Return(bytes); }
    }

    private static void CheckBase(Stream original, UpdatePackageInfo update)
    {
        if (original.Length is <= 0 or > MaxFileBytes || !HashMatches(original, update.BaseSha256, original.Length))
            throw new UpdateBaseMismatchException(update,"Хеш текущего EXE не совпадает с исходной версией пакета.");
        original.Position = 0;
    }

    internal static void BuildTarget(ZipArchive archive, Stream original, Stream output, UpdatePackageInfo update)
    {
        CheckBase(original, update);
        var entry = archive.GetEntry(update.Kind == "full" ? "launcher.exe" : "launcher.delta")
            ?? throw new InvalidDataException("Файл обновления не найден.");
        using var payload = entry.Open();
        if (update.Kind == "full")
        {
            CopyExact(payload, output, update.TargetSize);
            if (payload.ReadByte() != -1) throw new InvalidDataException("Лишние данные в полном обновлении.");
        }
        else ApplyDelta(payload, original, output, update.TargetSize);
        output.Position = 0;
        if (!HashMatches(output, update.TargetSha256, update.TargetSize))
            throw new InvalidDataException("Полученный EXE не совпадает с подписанной контрольной суммой.");
        output.Position = 0;
        CheckWinX64(output);
    }

    internal static void ApplyDelta(Stream delta, Stream original, Stream output, long targetSize)
    {
        Span<byte> header = stackalloc byte[12];
        delta.ReadExactly(header[..4]);
        if (!header[..4].SequenceEqual("ELD1"u8)) throw new InvalidDataException("Неизвестный формат дельта-обновления.");
        long written = 0;
        for (int operations = 0; operations < 100000; operations++)
        {
            int operation = delta.ReadByte();
            if (operation == 255)
            {
                if (written != targetSize || delta.ReadByte() != -1)
                    throw new InvalidDataException("Некорректное завершение дельта-обновления.");
                return;
            }
            long start = 0;
            uint length;
            if (operation == 0)
            {
                delta.ReadExactly(header);
                start = BinaryPrimitives.ReadInt64LittleEndian(header);
                length = BinaryPrimitives.ReadUInt32LittleEndian(header[8..]);
                if (start < 0 || start > original.Length - length)
                    throw new InvalidDataException("Дельта ссылается за пределы исходного файла.");
                original.Position = start;
            }
            else if (operation == 1)
            {
                delta.ReadExactly(header[..4]);
                length = BinaryPrimitives.ReadUInt32LittleEndian(header);
            }
            else throw new InvalidDataException("Недопустимая операция дельты.");
            if (length == 0 || length > MaxDeltaOpBytes || written + length > targetSize)
                throw new InvalidDataException("Недопустимый размер блока дельты.");
            CopyExact(operation == 0 ? original : delta, output, length);
            written += length;
        }
        throw new InvalidDataException("Слишком много операций дельты.");
    }

    private static void CopyExact(Stream input, Stream output, long count)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(131072);
        try
        {
            while (count != 0)
            {
                int chunk = (int)Math.Min(count, 131072);
                input.ReadExactly(buffer.AsSpan(0, chunk));
                output.Write(buffer, 0, chunk);
                count -= chunk;
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static void CheckWinX64(Stream output)
    {
        Span<byte> header = stackalloc byte[64];
        output.ReadExactly(header);
        if (!header[..2].SequenceEqual("MZ"u8)) throw new InvalidDataException("Обновление не содержит Windows EXE.");
        var peOffset = BinaryPrimitives.ReadInt32LittleEndian(header[60..]);
        if (peOffset < 64 || peOffset > output.Length - header.Length)
            throw new InvalidDataException("Повреждён заголовок Windows EXE.");
        output.Position = peOffset;
        output.ReadExactly(header);
        if (!header[..4].SequenceEqual("PE\0\0"u8) || BinaryPrimitives.ReadUInt16LittleEndian(header[4..]) != 0x8664 ||
            (BinaryPrimitives.ReadUInt16LittleEndian(header[22..]) & 0x2002) != 0x0002 ||
            BinaryPrimitives.ReadUInt16LittleEndian(header[24..]) != 0x20b)
            throw new InvalidDataException("Обновление должно содержать Windows x64 EXE, не DLL.");
    }

    private static string LauncherExecutable()
    {
        var target = Environment.ProcessPath ?? throw new InvalidOperationException("Не удалось определить путь лаунчера.");
        if (!IsLauncherName(Path.GetFileName(target))) throw new InvalidOperationException(
            "Чтобы обновиться, запустите EldenRingLauncher.exe или EldenRingLauncher_Setup.exe.");
        CheckNoReparsePoints(target);
        return Path.GetFullPath(target);
    }

    private static bool IsLauncherName(string name) =>
        string.Equals(name, "EldenRingLauncher.exe", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, "EldenRingLauncher_Setup.exe", StringComparison.OrdinalIgnoreCase);

    internal static void StartWorker(string packagePath)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Обновление EXE требует Windows.");
        var target = LauncherExecutable();
        // Copy both inputs to unpredictable sibling names. Never execute a binary from the package as worker.
        using var key = Pin();
        var directory = Path.GetDirectoryName(target)!;
        var prefix = Path.Combine(directory, StagePrefix + Guid.NewGuid().ToString("N"));
        var worker = prefix + ".exe";
        var staged = prefix + ".elp";
        var ready = prefix + ".ready";
        try
        {
            using (var input = OpenPackage(packagePath))
            using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                CopyExact(input, output, input.Length);
                if (input.ReadByte() != -1) throw new InvalidDataException("Пакет изменился при копировании.");
                output.Flush(true);
            }
            InspectLocal(staged);
            File.Copy(target, worker, false);
            var info = new ProcessStartInfo(worker) { WorkingDirectory = directory, UseShellExecute = false };
            using var own = Process.GetCurrentProcess();
            info.ArgumentList.Add(WorkerArgument);
            info.ArgumentList.Add(Path.GetFileName(target));
            info.ArgumentList.Add(own.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            info.ArgumentList.Add(own.StartTime.ToUniversalTime().Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
            using var child = Process.Start(info) ?? throw new InvalidOperationException("Не удалось запустить помощник обновления.");
            var deadline = Stopwatch.StartNew();
            while (!File.Exists(ready))
            {
                if (child.HasExited || deadline.Elapsed > TimeSpan.FromSeconds(15))
                    throw new InvalidOperationException("Помощник обновления не подтвердил запуск. Лаунчер не будет закрыт.");
                Thread.Sleep(30);
            }
            TryDelete(ready);
        }
        catch { TryDelete(ready); TryDelete(staged); TryDelete(worker); throw; }
    }

    internal static bool TryRunWorker(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (args.Length == 0 || args[0] != WorkerArgument)
        {
            // The new launcher, not a shell command, can remove its just-completed worker.
            TryCleanFinishedWorker(args);
            return false;
        }
        exitCode = 1;
        string? failureLog = null;
        Process? original = null;
        try
        {
            if (!OperatingSystem.IsWindows() || args.Length != 4 || !IsLauncherName(args[1]) ||
                !int.TryParse(args[2], out var pid) || pid <= 0 || !long.TryParse(args[3], out var ticks) || ticks <= 0)
                throw new InvalidDataException("Некорректный запрос запуска обновления.");
            var worker = Path.GetFullPath(Environment.ProcessPath ?? "");
            CheckNoReparsePoints(worker);
            var name = Path.GetFileNameWithoutExtension(worker);
            if (!name.StartsWith(StagePrefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(name[StagePrefix.Length..], "N", out _) ||
                !string.Equals(Path.GetExtension(worker), ".exe", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Обновление можно выполнять только в режиме помощника.");
            var directory = Path.GetDirectoryName(worker)!;
            var target = Path.Combine(directory, args[1]);
            var prefix = Path.Combine(directory, name);
            var staged = prefix + ".elp";
            CheckNoReparsePoints(staged);
            CheckNoReparsePoints(target);
            failureLog = prefix + ".error.txt";
            // Parent must exist and match both time and executable. Retain the validated process handle.
            original = Process.GetProcessById(pid);
            var started = original.StartTime.ToUniversalTime().Ticks;
            var originalPath = original.MainModule?.FileName;
            if (started != ticks || !string.Equals(originalPath, target, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Обновление запущено не из этого экземпляра лаунчера.");
            using (var signal = new FileStream(prefix + ".ready", FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            {
                signal.WriteByte(1);
                signal.Flush(true);
            }
            if (!original.WaitForExit(60000)) throw new TimeoutException("Закройте лаунчер для установки обновления.");
            ApplyByWorker(directory, name, worker, target, staged);
            exitCode = 0;
        }
        catch (Exception ex)
        {
            if (failureLog is not null)
            {
                try
                {
                    using var log = new FileStream(failureLog, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                    using var writer = new StreamWriter(log, Encoding.UTF8);
                    writer.WriteLine(ex.Message);
                }
                catch { }
            }
        }
        finally { original?.Dispose(); }
        return true;
    }

    private static void ApplyByWorker(string directory, string stageName, string worker, string target, string staged)
    {
        var prefix = Path.Combine(directory, stageName);
        var replacement = prefix + ".new";
        var backup = prefix + ".old";
        bool didSwap = false;
        try
        {
            using (var key = Pin())
            using (var file = OpenPackage(staged))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Read))
            {
                var update = ReadPackage(archive, key, CurrentVersion);
                using (var duplicate = File.OpenRead(worker)) CheckBase(duplicate, update);
                using var original = File.OpenRead(target);
                using var output = new FileStream(replacement, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                BuildTarget(archive, original, output, update);
                output.Flush(true);
            }
            CheckNoReparsePoints(target);
            CheckNoReparsePoints(replacement);
            if (File.Exists(backup)) throw new IOException("Резервная копия с таким именем уже существует.");
            ReplaceOwnedImage(target,()=>{
                // Check after waiting for the tray and again on sharing-violation retry.
                var games=Process.GetProcessesByName("eldenring");
                try {
                    if(games.Any(p=>!p.HasExited))throw new IOException("Elden Ring запущен. Обновление отложено, EXE не изменён.");
                }finally{foreach(var game in games)game.Dispose();}
                File.Replace(replacement,target,backup,ignoreMetadataErrors:false);
            });
            didSwap = true;
            var start = new ProcessStartInfo(target) { WorkingDirectory = directory, UseShellExecute = false };
            start.ArgumentList.Add("--cleanup-launcher-update");
            start.ArgumentList.Add(stageName);
            start.ArgumentList.Add(Process.GetCurrentProcess().Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            using var newProcess = Process.Start(start) ?? throw new InvalidOperationException("Новая версия лаунчера не запустилась.");
            if (newProcess.WaitForExit(3500) && newProcess.ExitCode != 0)
                throw new InvalidOperationException("Новая версия лаунчера завершилась с кодом " + newProcess.ExitCode + ".");
            // Keep the original in .old, isolated from game and saves, as rollback material.
        }
        catch
        {
            if (didSwap || !File.Exists(target) && File.Exists(backup))
            {
                CheckNoReparsePoints(backup);
                if (File.Exists(target))
                {
                    CheckNoReparsePoints(target);
                    ReplaceOwnedImage(target,()=>File.Replace(backup,target,null,ignoreMetadataErrors:false));
                }
                else File.Move(backup, target);
            }
            // No instance is restarted unless this worker validated and swapped the publisher-signed EXE.
            if (didSwap)
                try { using var recovered = Process.Start(new ProcessStartInfo(target) { WorkingDirectory = directory, UseShellExecute = false }); }
                catch { }
            throw;
        }
        finally
        {
            TryDelete(replacement);
            TryDelete(staged);
        }
    }

    private static void CheckNoReparsePoints(string path)
    {
        var current = Path.GetFullPath(path);
        while (true)
        {
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Обновление не поддерживает символические ссылки и перенаправленные каталоги.");
            var parent = Path.GetDirectoryName(current);
            if (parent is null || parent == current) return;
            current = parent;
        }
    }

    private static void TryCleanFinishedWorker(string[] args)
    {
        if (!OperatingSystem.IsWindows() || args.Length != 3 || args[0] != "--cleanup-launcher-update" ||
            !args[1].StartsWith(StagePrefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(args[1][StagePrefix.Length..], "N", out _)
            || !int.TryParse(args[2], out var pid) || pid <= 0) return;
        try
        {
            var current = LauncherExecutable();
            var path = Path.Combine(Path.GetDirectoryName(current)!, args[1] + ".exe");
            CheckNoReparsePoints(path);
            // Do not block WinForms startup. Remove only the mirrored worker that is actually the caller.
            var caller = Process.GetProcessById(pid);
            if (!string.Equals(caller.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase))
            { caller.Dispose(); return; }
            _ = Task.Run(() =>
            {
                using (caller)
                    if (caller.WaitForExit(15000) && caller.ExitCode == 0) TryDelete(path);
            });
        }
        catch { }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                File.Delete(path);
        }
        catch { }
    }
}
