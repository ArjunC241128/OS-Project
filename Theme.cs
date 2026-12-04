using Microsoft.UI.Xaml.Media;

namespace SchedSim;

/// <summary>Shared, restrained colors. Every process color has at least 4.5:1 contrast with white text.</summary>
public static class Theme
{
    public static readonly byte[][] Palette =
    {
        new byte[] { 0x2B, 0x6C, 0xB0 }, new byte[] { 0xB2, 0x4A, 0x2B }, new byte[] { 0x2F, 0x7D, 0x5B },
        new byte[] { 0x6B, 0x4E, 0x9B }, new byte[] { 0x94, 0x64, 0x14 }, new byte[] { 0x1F, 0x7A, 0x8C },
        new byte[] { 0x9C, 0x3D, 0x6B }, new byte[] { 0x5A, 0x6B, 0x2A }, new byte[] { 0x45, 0x5A, 0x8F },
        new byte[] { 0x7A, 0x4A, 0x2E }, new byte[] { 0x4B, 0x55, 0x63 }, new byte[] { 0xA1, 0x3A, 0x44 },
    };

    public static Windows.UI.Color Blue => Windows.UI.Color.FromArgb(255, 0x2B, 0x6C, 0xB0);
    public static Windows.UI.Color Green => Windows.UI.Color.FromArgb(255, 0x2F, 0x7D, 0x5B);
    public static Windows.UI.Color Red => Windows.UI.Color.FromArgb(255, 0xB4, 0x41, 0x3C);
    public static Windows.UI.Color Ochre => Windows.UI.Color.FromArgb(255, 0x94, 0x64, 0x14);
    public static Windows.UI.Color Gray => Windows.UI.Color.FromArgb(255, 0x7C, 0x82, 0x8C);

    public static SolidColorBrush Pid(int pid)
    {
        var c = Palette[Math.Abs(pid) % Palette.Length];
        return new SolidColorBrush(Windows.UI.Color.FromArgb(255, c[0], c[1], c[2]));
    }

    public static SolidColorBrush Solid(Windows.UI.Color c) => new(c);
    public static SolidColorBrush Tint(Windows.UI.Color c, byte alpha) => new(Windows.UI.Color.FromArgb(alpha, c.R, c.G, c.B));
    public static SolidColorBrush Muted() => new(Windows.UI.Color.FromArgb(255, 0x3F, 0x46, 0x50));
}
