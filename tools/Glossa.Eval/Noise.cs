using System;
using System.Collections.Generic;
using System.Text;

namespace Glossa.Eval;

/// <summary>Deterministic synthetic OCR errors.</summary>
internal static class Noise
{
    // Pairs (from, to). A character with several entries picks one.
    private static readonly Dictionary<char, string[]> Confusions = new()
    {
        ['m'] = new[] { "rn" },
        ['l'] = new[] { "1", "I", "i" },
        ['1'] = new[] { "l" },
        ['I'] = new[] { "l", "1" },
        ['O'] = new[] { "0" },
        ['0'] = new[] { "O" },
        ['e'] = new[] { "c", "\u0435" },
        ['c'] = new[] { "e", "\u0441" },
        ['a'] = new[] { "\u0430", "o" },
        ['o'] = new[] { "\u043E", "0", "a" },
        ['p'] = new[] { "\u0440" },
        ['x'] = new[] { "\u0445" },
        ['u'] = new[] { "v", "n" },
        ['n'] = new[] { "u", "ri" },
        ['h'] = new[] { "b" },
        ['\u0430'] = new[] { "a" },
        ['\u043E'] = new[] { "o" },
        ['\u0435'] = new[] { "e" },
        ['\u0440'] = new[] { "p" },
        ['\u0441'] = new[] { "c" },
        ['\u0445'] = new[] { "x" },
        ['\u043D'] = new[] { "H", "\u043F" },
        ['\u0438'] = new[] { "\u043D" },
        ['\u0442'] = new[] { "\u0433" },
    };

    public static string Apply(string text, double rate, ulong seed)
    {
        ulong st = seed ^ 0x9E3779B97F4A7C15UL;
        foreach (char c in text) st = (st ^ c) * 1099511628211UL;
        var sb = new StringBuilder(text.Length + 8);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (Uniform(ref st) >= rate) { sb.Append(c); continue; }
            double r = Uniform(ref st);
            if (r < 0.5 && Confusions.TryGetValue(c, out var opts))
            {
                sb.Append(opts[(int)(Uniform(ref st) * opts.Length)]);
            }
            else if (r < 0.65)
            {
                // drop
            }
            else if (r < 0.75)
            {
                sb.Append(c).Append(c);
            }
            else if (r < 0.88)
            {
                // merge words: drop a space, else drop nothing
                if (c != ' ') sb.Append(c);
            }
            else
            {
                // split: insert a space after a letter
                sb.Append(c);
                if (c != ' ') sb.Append(' ');
            }
        }
        return sb.ToString();
    }

    private static double Uniform(ref ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        ulong z = x;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        z ^= z >> 31;
        return (z >> 11) * (1.0 / (1UL << 53));
    }
}
