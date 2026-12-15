namespace EldenRingLauncher.Properties;

internal static class Resources
{
    internal static Stream? OpenArtwork(string name)=>
        typeof(Resources).Assembly.GetManifestResourceStream("EldenRingLauncher.Art."+name);
}
