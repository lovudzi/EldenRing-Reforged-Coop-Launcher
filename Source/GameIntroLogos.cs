using System.Diagnostics;

namespace EldenRingLauncher;

/// <summary>ME3's documented Elden Ring logo option; never changes the launch route.</summary>
internal static class GameIntroLogos {
    internal const string SkipFlag="--show-logos=false";
    internal const string ShowFlag="--show-logos=true";

    // Also recognize the descriptor in the already hash-verified ERR fork.
    // Unknown/forked tools without this capability keep their default.
    internal static bool HasVendorMarkers(ReadOnlySpan<byte> cli,ReadOnlySpan<byte> host) =>
        cli.IndexOf("Show game intro logos?show-logos"u8)>=0&&host.IndexOf("me3_mod_host::skip_logos"u8)>=0;

    internal static bool AddArgument(ProcessStartInfo start,bool skip,bool confirmed) {
        if(!confirmed||!Path.GetFileName(start.FileName).Equals("me3.exe",StringComparison.OrdinalIgnoreCase)||
            !start.ArgumentList.Contains("launch",StringComparer.Ordinal)||
            start.ArgumentList.Any(x=>x.Equals("--show-logos",StringComparison.OrdinalIgnoreCase)||
                x.StartsWith("--show-logos=",StringComparison.OrdinalIgnoreCase)))return false;
        start.ArgumentList.Add(skip?SkipFlag:ShowFlag);
        return true;
    }

    internal static string Describe(bool skip,bool applied,string route) =>
        applied
            ? "Заставки игры: "+(skip?"запрошен пропуск":"запрошен показ")+" (проверенный ME3)."
            : "Заставки игры: "+route+" сохраняет штатное поведение; флаг ME3 не передан.";
}
