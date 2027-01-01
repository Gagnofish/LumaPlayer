namespace Luma.Core;

/// <summary>Segoe Fluent Icons used by both the volume popup and transport.</summary>
public static class VolumeDisplay
{
    public static string Glyph(double volume, bool muted) => muted ? "\uE74F" : volume switch
    {
        <= 0 => "\uE992",
        < 34 => "\uE993",
        < 67 => "\uE994",
        _ => "\uE767"
    };
}
