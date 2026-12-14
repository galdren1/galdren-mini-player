using System.Windows.Media;

internal static class MediaGlyphs
{
    internal static readonly Geometry Play = Parse("M2,1 L13,7 L2,13 Z");
    internal static readonly Geometry Pause = Parse("M2,1 H6 V13 H2 Z M9,1 H13 V13 H9 Z");
    internal static readonly Geometry Previous = Parse("M1,1 H3 V13 H1 Z M13,1 L4,7 L13,13 Z");
    internal static readonly Geometry Next = Parse("M1,1 L10,7 L1,13 Z M11,1 H13 V13 H11 Z");
    internal static readonly Geometry Settings = Parse("M1,3 H13 M1,7 H13 M1,11 H13 M4,1 V5 M9,5 V9 M5,9 V13");

    private static Geometry Parse(string data)
    {
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        return geometry;
    }
}
