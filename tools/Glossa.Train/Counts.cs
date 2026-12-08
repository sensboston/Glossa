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
    public long[] Total = new long[GramBuffer.Orders];
    /// <summary>Kept grams per order, sorted by count, largest first.</summary>
    public (uint Hash, int Count)[][] Top = new (uint, int)[GramBuffer.Orders][];

    public static LangCounts Count(IEnumerable<string> lines)
    {
        var maps = new Dictionary<uint, int>[GramBuffer.Orders];
        for (int i = 0; i < maps.Length; i++) maps[i] = new Dictionary<uint, int>();
        var lc = new LangCounts();
        uint[] grams = new uint[GramBuffer.Orders * 1024];
        char[] norm = new char[1024];
        int[] counts = new int[GramBuffer.Orders];
        foreach (string line in lines)
        {
            ReadOnlySpan<char> text = TextNormalizer.EnsureNfc(line, out _);
            if (text.Length > 1000) text = text.Slice(0, 1000);
            int n = TextNormalizer.Normalize(text, norm, default, default, out _);
            if (n == 0) continue;
            int region = GramBuffer.RegionSize(n);
            if (grams.Length < GramBuffer.Orders * region) grams = new uint[GramBuffer.Orders * region];
            GramBuffer.Fill(norm.AsSpan(0, n), grams, region, counts);
            for (int o = 0; o < GramBuffer.Orders; o++)
            {
                var map = maps[o];
                for (int k = 0; k < counts[o]; k++)
                {
                    ref int c = ref CollectionsMarshal.GetValueRefOrAddDefault(map, grams[o * region + k], out _);
                    c++;
                }
                lc.Total[o] += counts[o];
            }
        }
        for (int o = 0; o < GramBuffer.Orders; o++)
        {
            lc.Top[o] = maps[o].Where(kv => kv.Value >= 2).OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key)
                .Take(Pool).Select(kv => (kv.Key, kv.Value)).ToArray();
        }
        return lc;
    }
}
