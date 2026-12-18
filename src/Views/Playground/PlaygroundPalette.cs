using System.Numerics;

namespace OcarinaNotes;

public static class PlaygroundPalette
{
    public static readonly Vector3 Light = Vector3.Normalize(new(-0.7f, 0.65f, -0.35f));
    public static readonly Color FrontTop = Color.FromArgb(0xC9, 0x88, 0x4B);
    public static readonly Color FrontBottom = Color.FromArgb(0x99, 0x4E, 0x25);
    public static readonly Color SideTop = Color.FromArgb(0x86, 0x4A, 0x22);
    public static readonly Color SideBottom = Color.FromArgb(0x5E, 0x2E, 0x13);
    public static readonly Color IronBase = Color.FromArgb(0x2E, 0x24, 0x26);
    public static readonly Color IronLight = Color.FromArgb(0x6A, 0x5F, 0x66);
    public static readonly Color IronDark = Color.FromArgb(0x0C, 0x07, 0x07);

    public static float Linear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    public static Vector3 Linear(Color c) => new(Linear(c.R / 255f), Linear(c.G / 255f), Linear(c.B / 255f));

    public static Vector4 Colour(Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f, 1);
}
