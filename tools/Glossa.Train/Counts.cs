using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Glossa.Train;

/// <summary>N-gram statistics of one language: the most frequent grams per order and the totals.</summary>
internal sealed class LangCounts
{
    public const int Pool = 40000;

    /// <summary>Total number of grams per order (all grams, not only the kept ones).</summary>
    public double[] Total = new double[GramBuffer.Orders];
    /// <summary>Kept grams per order, sorted by count, largest first.</summary>
    public (uint Hash, float Count)[][] Top = new (uint, float)[GramBuffer.Orders][];

    /// <summary>
    /// Counts n-grams. Words are counted first; each distinct word then contributes its grams with the weight
    /// count^alpha. The training texts list words roughly uniformly, much flatter than real text, and alpha above 1
    /// restores some of the Zipf shape so that frequent words weigh more.
    /// </summary>
    public static LangCounts Count(IEnumerable<string> lines, double alpha)
    {
        var words = new Dictionary<string, int>();
        char[] norm = new char[1024];
        foreach (string line in lines)
        {
            ReadOnlySpan<char> text = TextNormalizer.EnsureNfc(line, out _);
            if (text.Length > 1000) text = text.Slice(0, 1000);
            int n = TextNormalizer.Normalize(text, norm, default, default, out _);
            if (n == 0) continue;
            int i = 1;
            while (i < n)
            {
                int j = i;
                while (j < n && norm[j] != ' ') j++;
                if (j > i)
                {
                    string w = new string(norm, i, j - i);
                    CollectionsMarshal.GetValueRefOrAddDefault(words, w, out _)++;
                }
                i = j + 1;
            }
        }

        var maps = new Dictionary<uint, double>[GramBuffer.Orders];
        for (int i = 0; i < maps.Length; i++) maps[i] = new Dictionary<uint, double>();
        var lc = new LangCounts();
        uint[] grams = new uint[GramBuffer.Orders * 2048];
        int[] counts = new int[GramBuffer.Orders];
        char[] padded = new char[1100];
        foreach (var (w, c) in words)
        {
            if (w.Length > 1000) continue;
            padded[0] = ' ';
            w.CopyTo(0, padded, 1, w.Length);
            padded[w.Length + 1] = ' ';
            int n = w.Length + 2;
            int region = GramBuffer.RegionSize(n);
            if (grams.Length < GramBuffer.Orders * region) grams = new uint[GramBuffer.Orders * region];
            GramBuffer.Fill(padded.AsSpan(0, n), grams, region, counts);
            double weight = Math.Pow(c, alpha);
            for (int o = 0; o < GramBuffer.Orders; o++)
            {
                var map = maps[o];
                for (int k = 0; k < counts[o]; k++)
                {
                    ref double d = ref CollectionsMarshal.GetValueRefOrAddDefault(map, grams[o * region + k], out _);
                    d += weight;
                }
                lc.Total[o] += counts[o] * weight;
            }
        }
        for (int o = 0; o < GramBuffer.Orders; o++)
        {
            lc.Top[o] = maps[o].Where(kv => kv.Value >= 2).OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key)
                .Take(Pool).Select(kv => (kv.Key, (float)kv.Value)).ToArray();
        }
        return lc;
    }
}
