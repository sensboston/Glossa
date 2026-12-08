using System;
using System.Collections.Generic;

namespace Glossa;

/// <summary>
/// Compact Unicode script lookup for the scripts the built-in languages use. The ranges are Unicode block
/// ranges (not the exact Scripts.txt assignment); characters of other scripts map to <see cref="None"/>.
/// </summary>
internal static class ScriptTable
{
    public const byte None = 0;
    public const byte Latn = 1, Cyrl = 2, Grek = 3, Arab = 4, Hebr = 5, Deva = 6, Beng = 7, Guru = 8, Gujr = 9, Orya = 10,
        Taml = 11, Telu = 12, Knda = 13, Mlym = 14, Sinh = 15, Thai = 16, Laoo = 17, Tibt = 18, Mymr = 19, Geor = 20,
        Armn = 21, Ethi = 22, Khmr = 23, Hani = 24, Hira = 25, Kana = 26, Hang = 27, Cher = 28, Cans = 29, Syrc = 30,
        Thaa = 31;

    /// <summary>Number of script ids, including <see cref="None"/>.</summary>
    public const int Count = 32;

    private static readonly string[] s_names =
    {
        "Zzzz", "Latn", "Cyrl", "Grek", "Arab", "Hebr", "Deva", "Beng", "Guru", "Gujr", "Orya", "Taml", "Telu", "Knda",
        "Mlym", "Sinh", "Thai", "Laoo", "Tibt", "Mymr", "Geor", "Armn", "Ethi", "Khmr", "Hani", "Hira", "Kana", "Hang",
        "Cher", "Cans", "Syrc", "Thaa",
    };

    // start, end (inclusive), script. Sorted, non-overlapping.
    private static readonly (int Start, int End, byte Script)[] s_ranges =
    {
        (0x0041, 0x005A, Latn), (0x0061, 0x007A, Latn), (0x00AA, 0x00AA, Latn), (0x00BA, 0x00BA, Latn),
        (0x00C0, 0x00D6, Latn), (0x00D8, 0x00F6, Latn), (0x00F8, 0x02FF, Latn),
        (0x0370, 0x03FF, Grek),
        (0x0400, 0x052F, Cyrl),
        (0x0530, 0x058F, Armn),
        (0x0590, 0x05FF, Hebr),
        (0x0600, 0x06FF, Arab),
        (0x0700, 0x074F, Syrc),
        (0x0750, 0x077F, Arab),
        (0x0780, 0x07BF, Thaa),
        (0x0860, 0x086F, Syrc),
        (0x0870, 0x08FF, Arab),
        (0x0900, 0x097F, Deva),
        (0x0980, 0x09FF, Beng),
        (0x0A00, 0x0A7F, Guru),
        (0x0A80, 0x0AFF, Gujr),
        (0x0B00, 0x0B7F, Orya),
        (0x0B80, 0x0BFF, Taml),
        (0x0C00, 0x0C7F, Telu),
        (0x0C80, 0x0CFF, Knda),
        (0x0D00, 0x0D7F, Mlym),
        (0x0D80, 0x0DFF, Sinh),
        (0x0E00, 0x0E7F, Thai),
        (0x0E80, 0x0EFF, Laoo),
        (0x0F00, 0x0FFF, Tibt),
        (0x1000, 0x109F, Mymr),
        (0x10A0, 0x10FF, Geor),
        (0x1100, 0x11FF, Hang),
        (0x1200, 0x139F, Ethi),
        (0x13A0, 0x13FF, Cher),
        (0x1400, 0x167F, Cans),
        (0x1780, 0x17FF, Khmr),
        (0x18B0, 0x18FF, Cans),
        (0x19E0, 0x19FF, Khmr),
        (0x1C80, 0x1C8F, Cyrl),
        (0x1C90, 0x1CBF, Geor),
        (0x1CD0, 0x1CFF, Deva),
        (0x1D00, 0x1DBF, Latn),
        (0x1E00, 0x1EFF, Latn),
        (0x1F00, 0x1FFF, Grek),
        (0x2C60, 0x2C7F, Latn),
        (0x2D00, 0x2D2F, Geor),
        (0x2D80, 0x2DDF, Ethi),
        (0x2DE0, 0x2DFF, Cyrl),
        (0x2E80, 0x2FDF, Hani),
        (0x3005, 0x3005, Hani), (0x3007, 0x3007, Hani), (0x3021, 0x3029, Hani), (0x3038, 0x303B, Hani),
        (0x3041, 0x309F, Hira),
        (0x30A0, 0x30FF, Kana),
        (0x3130, 0x318F, Hang),
        (0x31F0, 0x31FF, Kana),
        (0x3400, 0x4DBF, Hani),
        (0x4E00, 0x9FFF, Hani),
        (0xA640, 0xA69F, Cyrl),
        (0xA720, 0xA7FF, Latn),
        (0xA8E0, 0xA8FF, Deva),
        (0xA960, 0xA97F, Hang),
        (0xA9E0, 0xA9FF, Mymr),
        (0xAA60, 0xAA7F, Mymr),
        (0xAB00, 0xAB2F, Ethi),
        (0xAB30, 0xAB6F, Latn),
        (0xAB70, 0xABBF, Cher),
        (0xAC00, 0xD7FF, Hang),
        (0xF900, 0xFAFF, Hani),
        (0xFB00, 0xFB06, Latn),
        (0xFB13, 0xFB17, Armn),
        (0xFB1D, 0xFB4F, Hebr),
        (0xFB50, 0xFDFF, Arab),
        (0xFE70, 0xFEFF, Arab),
        (0xFF21, 0xFF3A, Latn), (0xFF41, 0xFF5A, Latn),
        (0xFF66, 0xFF9F, Kana),
        (0xFFA0, 0xFFDC, Hang),
    };

    private static readonly int[] s_starts = BuildStarts();

    private static int[] BuildStarts()
    {
        var a = new int[s_ranges.Length];
        for (int i = 0; i < a.Length; i++) a[i] = s_ranges[i].Start;
        return a;
    }

    /// <summary>Returns the script id of a UTF-16 code unit or <see cref="None"/>.</summary>
    public static byte Of(char c)
    {
        if (c < 0x80) return (uint)((c | 0x20) - 'a') <= 'z' - 'a' ? Latn : None;
        return OfCodePoint(c);
    }

    /// <summary>Returns the script id of a code point or <see cref="None"/>.</summary>
    public static byte OfCodePoint(int cp)
    {
        if (cp >= 0x20000 && cp <= 0x3FFFF) return Hani; // CJK extensions B and later
        int i = Array.BinarySearch(s_starts, cp);
        if (i < 0) i = ~i - 1;
        if (i < 0) return None;
        var r = s_ranges[i];
        return cp <= r.End ? r.Script : None;
    }

    /// <summary>Returns the ISO 15924 code of a script id.</summary>
    public static string Name(byte id) => s_names[id];

    /// <summary>Returns the script id for an ISO 15924 code, or <see cref="None"/> if unknown.</summary>
    public static byte FromName(string name)
    {
        for (byte i = 1; i < s_names.Length; i++)
            if (s_names[i] == name) return i;
        return None;
    }

    /// <summary>Bit mask for a list of script codes.</summary>
    public static uint MaskOf(IEnumerable<string> names)
    {
        uint m = 0;
        foreach (string n in names)
        {
            byte id = FromName(n);
            if (id != None) m |= 1u << id;
        }
        return m;
    }

    /// <summary>
    /// Maps a script to its run group: Han, Hiragana, Katakana and Hangul share one group because
    /// Japanese and Korean text mixes them freely.
    /// </summary>
    public static byte GroupOf(byte script) => script is Hira or Kana or Hang ? Hani : script;
}
