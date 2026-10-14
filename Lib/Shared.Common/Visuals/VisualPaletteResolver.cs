#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace Shared.Common.Visuals;

public static class FColor
{
    public static uint CombineLightDark(uint light, uint dark) =>
        ARGB8888ToRGB565(dark) | (uint)(ARGB8888ToRGB565(light) << 16);

    public static uint ExtractLight(uint combined) =>
        RGB565ToARGB8888((ushort)(combined >> 16));

    public static uint ExtractDark(uint combined) =>
        RGB565ToARGB8888((ushort)combined);

    public static ushort ARGB8888ToRGB565(uint argb) =>
        (ushort)(((((byte)(argb >> 16) >> 3) & 0x1f) << 11) |
                 ((((byte)(argb >> 8) >> 2) & 0x3f) << 5) |
                 (((byte)argb >> 3) & 0x1f));

    public static uint RGB565ToARGB8888(ushort rgb)
    {
        int r = ((rgb >> 11) * 255) + 16;
        int g = (((rgb & 0x07E0) >> 5) * 255) + 32;
        int b = ((rgb & 0x001F) * 255) + 16;
#pragma warning disable CS0675
        return (uint)(0xFF000000 | (byte)(((r / 32) + r) / 32) << 16 | (byte)(((g / 64) + g) / 64) << 8 | (byte)(((b / 32) + b) / 32));
#pragma warning restore CS0675
    }
}

public static class VisualPaletteResolver
{
    // Dummy pink warpaint palette and colors used as legacy placeholders
    public const int DummyPinkWarpaintId = 143225;
    public const long DummyPinkColor0 = 4216738474L;
    public const long DummyPinkGlow = 4162844703L;
    public const uint DummyPinkSkinColor = 4294930822u;

    // Natural skin colors (Combined light/dark RGB565)
    public const uint FemaleNaturalSkinColor = 4273365544u;
    public const uint MaleNaturalSkinColor = 3719561216u;
    public const uint TanSkinColor = 2618110244u;

    // Canonical default chassis warpaint colors extracted directly from clientdb.sd2 SDBUtils.GetChassisWarpaint
    // Frame 76331 (Accord Dreadnaught) - Palette 82666
    public static readonly List<long> DreadnaughtDefaultWarpaintColors =
    [
        3176267776L,
        2079260672L,
        0L,
        1523253248L,
        3323461632L,
        4242540641L,
        4242540641L
    ];

    // Frame 75775 (Accord Engineer) / 75773 (Assault) / 75774 (Biotech) / 76164 (Recon) - Palette 77221
    public static readonly List<long> AccordDefaultWarpaintColors =
    [
        4294909700L,
        2631073792L,
        830865408L,
        1246304256L,
        2494790574L,
        3430953281L,
        3430953281L
    ];

    public static (int WarpaintId, List<long> Colors) GetDefaultWarpaint(int frameSdbId)
    {
        if (frameSdbId == 76331)
        {
            return (82666, new List<long>(DreadnaughtDefaultWarpaintColors));
        }

        return (77221, new List<long>(AccordDefaultWarpaintColors));
    }

    public static uint ResolveSkinColor(int paletteId, int gender)
    {
        return paletteId switch
        {
            118970 => FemaleNaturalSkinColor,
            118967 => TanSkinColor,
            77178 => MaleNaturalSkinColor,
            77179 => MaleNaturalSkinColor,
            77180 => TanSkinColor,
            77181 => 2207914784u,
            118969 => gender == 1 ? FemaleNaturalSkinColor : MaleNaturalSkinColor,
            _ => gender == 1 ? FemaleNaturalSkinColor : MaleNaturalSkinColor
        };
    }

    public static uint ResolveEyeColor(int paletteId)
    {
        return paletteId switch
        {
            118980 or 77182 or 119134 => 1633685600u,
            _ => 1633685600u
        };
    }

    public static uint ResolveHairColor(int paletteId)
    {
        return paletteId switch
        {
            77193 or 124570 => 1917780001u,
            77187 => 1518862368u,
            _ => 1917780001u
        };
    }

    public static uint ResolveLipColor(int paletteId)
    {
        return 4294903873u;
    }

    public static bool IsDummyPinkWarpaint(int warpaintId)
    {
        return warpaintId == DummyPinkWarpaintId;
    }

    public static bool IsDummyPinkWarpaint(uint warpaintId)
    {
        return warpaintId == DummyPinkWarpaintId;
    }

    public static bool IsDummyPinkWarpaint(IEnumerable<uint>? colors)
    {
        if (colors == null)
        {
            return false;
        }

        var list = colors.ToList();
        if (list.Count == 0)
        {
            return false;
        }

        if (list[0] == DummyPinkColor0)
        {
            return true;
        }

        if (list.Count >= 7 && (list[5] == DummyPinkGlow || list[6] == DummyPinkGlow))
        {
            return true;
        }

        return false;
    }

    public static bool IsDummyPinkWarpaint(IEnumerable<long>? colors, int? warpaintId = null)
    {
        if (warpaintId.HasValue && warpaintId.Value == DummyPinkWarpaintId)
        {
            return true;
        }

        if (colors == null)
        {
            return false;
        }

        var list = colors.ToList();
        if (list.Count == 0)
        {
            return false;
        }

        if (list[0] == DummyPinkColor0)
        {
            return true;
        }

        if (list.Count >= 7 && (list[5] == DummyPinkGlow || list[6] == DummyPinkGlow))
        {
            return true;
        }

        return false;
    }
}
