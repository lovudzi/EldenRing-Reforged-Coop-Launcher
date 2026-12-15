using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SoulsFormats;
using SoulsFormats.Cryptography;

namespace EldenRingLauncher;

internal static class CoopTradePatch
{
    // Bit locations derived from soulsmods/Paramdex commit ff7245e524329bc3eab00036723d2bd53384cedf,
    // ER/Defs/EquipParam*.xml. Offsets and masks are factual schema data, not a copied XML definition.
    private const string Recipe = "coop-trade-1-paramdex-ff7245e";
    private sealed record Layout(string Name, string Type, short Version, int Size, int DropOffset, byte DropMask, int ShareOffset, byte ShareMask, bool ForceDrop = false);
    private static readonly Layout[] Layouts =
    [
        new("EquipParamGoods", "EQUIP_PARAM_GOODS_ST", 3, 176, 111, 1, 74, 8, true),
        new("EquipParamWeapon", "EQUIP_PARAM_WEAPON_ST", 6, 664, 265, 4, 265, 1),
        new("EquipParamProtector", "EQUIP_PARAM_PROTECTOR_ST", 6, 416, 227, 2, 227, 4),
        new("EquipParamAccessory", "EQUIP_PARAM_ACCESSORY_ST", 2, 96, 64, 16, 64, 4),
        new("EquipParamGem", "EQUIP_PARAM_GEM_ST", 3, 96, 52, 2, 52, 8)
    ];
    private sealed record Manifest(string Recipe, string Input, string Output, string Result);
    private static readonly object CacheGate = new();

    internal static string Build(string sourceRegulation, string cacheRoot, Action<string>? log = null, CancellationToken ct = default)
    {
        sourceRegulation = Disk.Full(sourceRegulation);
        lock (CacheGate)
        {
            ct.ThrowIfCancellationRequested();
            string sha = ConflictValidator.Hash(sourceRegulation, ct);
            string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Recipe + ":" + sha)));
            string dir = Path.Combine(Disk.Full(cacheRoot), "coop-trade-" + key);
            Disk.Check(dir);
            Directory.CreateDirectory(dir);
            string result = Path.Combine(dir, "regulation.bin");
            string meta = Path.Combine(dir, "trade_meta.json");
            Disk.Check(result);
            Disk.Check(meta);
            if (string.Equals(result, sourceRegulation, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Патч обмена: исходный и выходной файл совпадают.");
            Manifest? saved = null;
            if (Disk.FileOk(meta) && Disk.FileOk(result))
                try { saved = JsonSerializer.Deserialize<Manifest>(Disk.ReadText(meta, 32768)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
            if (saved?.Recipe == Recipe && ConflictValidator.Match(saved.Input, sha) &&
                ConflictValidator.Match(saved.Output, ConflictValidator.Hash(result, ct)))
            {
                log?.Invoke("Патч обмена Co-op: проверен SHA-256 кэша " + saved.Output + "; " + saved.Result);
                return result;
            }

            string tmp = result + "." + Guid.NewGuid().ToString("N") + ".tmp";
            Disk.Check(tmp);
            try
            {
                var bundle = RegulationDecryptor.DecryptERRegulation(sourceRegulation);
                var edits = new List<string>();
                foreach (var layout in Layouts)
                {
                    ct.ThrowIfCancellationRequested();
                    var matches = bundle.Files.Where(f => Path.GetFileName(f.Name.Replace('\\', '/')).Equals(layout.Name + ".param", StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                    if (matches.Length != 1)
                        throw new IOException("Патч обмена: ожидалась одна таблица " + layout.Name + ", найдено " + matches.Length + ".");
                    var file = matches[0];
                    file.Bytes = Apply(file.Bytes, layout, ct, out string report);
                    edits.Add(report);
                }

                RegulationDecryptor.EncryptERRegulation(tmp, bundle);
                var readback = RegulationDecryptor.DecryptERRegulation(tmp);
                if (readback.Version != bundle.Version || readback.Format != bundle.Format ||
                    readback.Files.Count != bundle.Files.Count ||
                    !readback.Files.Zip(bundle.Files).All(x => x.First.ID == x.Second.ID &&
                    x.First.Flags == x.Second.Flags && x.First.Name == x.Second.Name &&
                    x.First.Bytes.AsSpan().SequenceEqual(x.Second.Bytes)))
                    throw new IOException("Патч обмена: проверка записи regulation.bin не пройдена.");
                if (!ConflictValidator.Match(sha, ConflictValidator.Hash(sourceRegulation, ct)))
                    throw new IOException("Патч обмена: исходный regulation.bin изменился, повторите запуск.");
                var output = ConflictValidator.Hash(tmp, ct);
                string reportText = string.Join("; ", edits);
                ct.ThrowIfCancellationRequested();
                File.Move(tmp, result, true);
                Disk.Write(meta, JsonSerializer.Serialize(new Manifest(Recipe, sha, output, reportText)));
                log?.Invoke("Патч обмена Co-op: SHA-256 " + output + "; " + reportText);
                return result;
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }

    private static byte[] Apply(byte[] original, Layout layout, CancellationToken ct, out string report)
    {
        const int rowTableStart = 0x40, entrySize = 24;
        var param = PARAM.Read(original);
        if (original.Length < rowTableStart || param.BigEndian || param.HeaderlessRows || param.UnnamedRows ||
            param.Format2D != (PARAM.FormatFlags1.LongDataOffset | PARAM.FormatFlags1.OffsetParamType | PARAM.FormatFlags1.Flag01) ||
            !string.Equals(param.ParamType, layout.Type, StringComparison.Ordinal) || param.ParamdefDataVersion != layout.Version ||
            param.DetectedSize != layout.Size || param.Rows.Count < 2)
            throw new IOException("Патч обмена: неподдерживаемая схема " + layout.Name + " (тип " +
                param.ParamType + ", версия " + param.ParamdefDataVersion + ", размер строки " + param.DetectedSize +
                ", формат " + param.Format2D + "). Исходник не изменён.");

        int tableEnd = checked(rowTableStart + param.Rows.Count * entrySize);
        long dataStart = BinaryPrimitives.ReadInt64LittleEndian(original.AsSpan(0x30));
        long typeOffset = BinaryPrimitives.ReadInt64LittleEndian(original.AsSpan(0x10));
        if (dataStart < tableEnd || dataStart >= original.Length || typeOffset < dataStart || typeOffset >= original.Length)
            throw new IOException("Патч обмена: недопустимые границы данных " + layout.Name + ".");
        var changed = (byte[])original.Clone();
        int drops = 0, shares = 0;
        long previous = dataStart - layout.Size;
        for (int i = 0; i < param.Rows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            int header = rowTableStart + i * entrySize;
            long offset = BinaryPrimitives.ReadInt64LittleEndian(original.AsSpan(header + 8));
            long nameOffset = BinaryPrimitives.ReadInt64LittleEndian(original.AsSpan(header + 16));
            if (BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(header)) != param.Rows[i].ID ||
                offset != previous + layout.Size || offset > typeOffset - layout.Size ||
                (nameOffset != 0 && nameOffset != original.Length && (nameOffset < typeOffset || nameOffset >= original.Length)))
                throw new IOException("Патч обмена: недопустимая строка " + layout.Name + "/" + param.Rows[i].ID + ".");
            previous = offset;
            int drop = checked((int)offset + layout.DropOffset);
            int share = checked((int)offset + layout.ShareOffset);
            if (layout.ForceDrop && (changed[drop] & layout.DropMask) == 0)
            {
                changed[drop] |= layout.DropMask;
                drops++;
            }
            if ((changed[drop] & layout.DropMask) != 0 && (changed[share] & layout.ShareMask) != 0)
            {
                changed[share] = (byte)(changed[share] & ~layout.ShareMask);
                shares++;
            }
        }
        report = $"{layout.Name}: isDrop +{drops}, disableMultiDropShare −{shares}";
        return changed;
    }
}
