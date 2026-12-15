namespace EldenRingLauncher;

internal static class LayoutSizing
{
    // All widths here are already in device pixels. No hardcoded logical
    // column widths or heights are applied after WinForms scales the font.
    internal static int Columns(int viewportWidth,int minimumCardWidth,int count,int maximum=3) {
        if(count<=0)return 1;
        return Math.Clamp(viewportWidth/Math.Max(1,minimumCardWidth),1,Math.Max(1,Math.Min(maximum,count)));
    }
}
