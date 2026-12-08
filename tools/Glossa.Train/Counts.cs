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

    /// <summary>
    /// Counts n-grams of running text line by line, including cross-word grams. Rare grams are dropped from time to
    /// time to bound memory; only the frequent grams matter for the model.
    /// </summary>
    public static LangCounts CountLines(IEnumerable<string> lines, bool cross)
    {
        const int PruneAt = 2_000_000;
        var maps = new Dictionary<uint, int>[GramBuffer.Orders];
        for (int i = 0; i < maps.Length; i++) maps[i] = new Dictionary<uint, int>();
        var lc = new LangCounts();
        char[] norm = new char[4096];
        uint[] grams = new uint[GramBuffer.Orders * 4096];
        int[] counts = new int[GramBuffer.Orders];
        foreach (string line in lines)
        {
            ReadOnlySpan<char> text = TextNormalizer.EnsureNfc(line, out _);
            if (text.Length > 2000) text = text.Slice(0, 2000);
            int n = TextNormalizer.Normalize(text, norm, default, default, out _);
            if (n == 0) continue;
            int region = GramBuffer.RegionSize(n);
            if (grams.Length < GramBuffer.Orders * region) grams = new uint[GramBuffer.Orders * region];
            GramBuffer.Fill(norm.AsSpan(0, n), grams, region, counts, cross);
            for (int o = 0; o < GramBuffer.Orders; o++)
            {
                var map = maps[o];
                for (int k = 0; k < counts[o]; k++)
                {
                    ref int c = ref CollectionsMarshal.GetValueRefOrAddDefault(map, grams[o * region + k], out _);
                    c++;
                }
                lc.Total[o] += counts[o];
                if (map.Count > PruneAt)
                {
                    var keep = map.Where(kv => kv.Value >= 2).ToList();
                    map.Clear();
                    foreach (var kv in keep) map[kv.Key] = kv.Value;
                }
            }
        }
        for (int o = 0; o < GramBuffer.Orders; o++)
        {
            lc.Top[o] = maps[o].Where(kv => kv.Value >= 2).OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key)
                .Take(Pool).Select(kv => (kv.Key, (float)kv.Value)).ToArray();
        }
        return lc;
    }

    /// <summary>
    /// Mixes two sources: probability = lambda * natural + (1 - lambda) * lists. Counts are expressed as
    /// probability * PseudoTotal so that the model builder can treat the result like any other count.
    /// </summary>
    public static LangCounts Merge(LangCounts lists, LangCounts? natural, double lambda)
    {
        const double PseudoTotal = 1e7;
        if (natural == null || lambda <= 0) return lists;
        var r = new LangCounts();
        for (int o = 0; o < GramBuffer.Orders; o++)
        {
            double ta = Math.Max(1.0, lists.Total[o]), tb = Math.Max(1.0, natural.Total[o]);
            bool hasA = lists.Top[o].Length > 0;
            double wa = hasA ? 1 - lambda : 0;
            double wb = hasA || natural.Top[o].Length > 0 ? (hasA ? lambda : 1.0) : 0;
            var d = new Dictionary<uint, double>();
            foreach (var (h, c) in lists.Top[o]) d[h] = wa * c / ta;
            foreach (var (h, c) in natural.Top[o])
            {
                d.TryGetValue(h, out double v);
                d[h] = v + wb * c / tb;
            }
            r.Top[o] = d.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).Take(Pool)
                .Select(kv => (kv.Key, (float)(kv.Value * PseudoTotal))).ToArray();
            r.Total[o] = PseudoTotal;
        }
        return r;
    }
}
