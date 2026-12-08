using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Glossa.Train;

/// <summary>Parameters of a model; they are tuned on the validation split.</summary>
internal sealed class ModelParams
{
    /// <summary>Bucket bits of a group with five or more languages.</summary>
    public int BucketBits = 15;
    public int ValueBits = 4;
    public int CyrlValueBits = 8;   // 0 = same as ValueBits
    public int ValueBitsFor(byte group) => group == ScriptTable.Cyrl && CyrlValueBits != 0 ? CyrlValueBits : ValueBits;
    /// <summary>Most frequent whole words kept per language (natural text / word lists only); 0 = no word feature.</summary>
    public int WordN = 1500, WordNLists = 300;
    public float WordWeight = 3f, WordDelta = 3f;
    public int WordValueBits = 4;
    /// <summary>Grams kept per language, per order.</summary>
    public int[] Keep = { 300, 2000, 3000, 3000, 3000, 1500, 1500, 1500 };
    public double Lambda = 0.7;
    public bool Cross = false;
    /// <summary>For languages without cross-word statistics: the unseen value of those grams is the global unseen value plus this.</summary>
    public float XNeutral = 4f;
    public int MinCount = 2;
    /// <summary>Log probability of an unseen gram: lowest stored value minus this.</summary>
    public float[] Delta = { 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f };
    public float[] Weights = { 1.2f, 1.1f, 1.0f, 0.9f, 0.8f, 0.6f, 0.5f, 0.4f };
    public float T0 = 2.86f, T1 = 3.25f;

    public ModelParams Clone()
    {
        var c = (ModelParams)MemberwiseClone();
        c.Keep = (int[])Keep.Clone();
        c.Delta = (float[])Delta.Clone();
        c.Weights = (float[])Weights.Clone();
        return c;
    }

    /// <summary>Han, Kana and Hangul text has thousands of distinct characters: it keeps more grams of low orders.</summary>
    public int[] KeepFor(byte group) => group == ScriptTable.Hani ? HanKeep : Keep;

    public int[] HanKeep = { 4000, 12000, 6000, 3000, 1500, 500, 500, 500 };

    public int HanExtra = 2, LatinExtra = 0, CyrlExtra = 0;

    public int BucketBitsFor(byte group, int languages)
    {
        if (group == ScriptTable.Hani) return BucketBits + HanExtra;
        if (group == ScriptTable.Latn) return BucketBits + LatinExtra;
        if (group == ScriptTable.Cyrl) return BucketBits + CyrlExtra;
        if (languages == 1) return BucketBits - 2;
        if (languages <= 4) return BucketBits - 1;
        return BucketBits;
    }

    public override string ToString() =>
        $"bits={BucketBits}(+han {HanExtra}, latin {LatinExtra}, cyrl {CyrlExtra}) vb={ValueBits} lambda={Lambda} cross={Cross} xn={XNeutral} keep=[{string.Join(",", Keep)}] min={MinCount} delta=[{string.Join(",", Delta)}] w=[{string.Join(",", Weights)}] T={T0},{T1}";
}

/// <summary>Builds the model file from n-gram statistics.</summary>
internal static class ModelBuilder
{
    public static byte[] Build(LangCounts?[] counts, ModelParams p, out BuildStats stats)
    {
        var langs = LanguageTable.All;
        var langList = new List<int>();
        for (int i = 0; i < langs.Length; i++) if (counts[i] != null) langList.Add(i);
        // Model language ids follow the table order, restricted to the languages that have data.
        var ids = langList.ToArray();
        var modelId = new Dictionary<int, int>();
        for (int i = 0; i < ids.Length; i++) modelId[ids[i]] = i;

        var groups = ids.GroupBy(i => ScriptTable.GroupOf(ScriptTable.FromName(langs[i].Scripts[0]))).OrderBy(g => g.Key).ToList();
        stats = new BuildStats();

        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Encoding.ASCII, true);
        w.Write(Encoding.ASCII.GetBytes("GLSA"));
        w.Write(Model.Version);
        w.Write((ushort)(p.Cross ? 1 : 0));
        w.Write((byte)GramBuffer.Orders);
        w.Write((byte)groups.Count);
        w.Write((ushort)ids.Length);
        foreach (float x in p.Weights) w.Write(x);
        w.Write(p.T0);
        w.Write(p.T1);
        w.Write(p.WordWeight);
        w.Write((byte)p.WordValueBits);
        foreach (int i in ids)
        {
            w.Write((byte)langs[i].Code.Length);
            w.Write(Encoding.ASCII.GetBytes(langs[i].Code));
        }

        // The log probability of an unseen gram is the same for every language: the lowest stored value of any
        // language minus a margin. (A per-language value makes languages with little training text attractors.)
        var umin = new double[GramBuffer.Orders];
        Array.Fill(umin, 0.0);
        foreach (int i in ids)
        {
            var lc = counts[i]!;
            for (int o = 0; o < GramBuffer.Orders; o++)
            {
                int keep = Kept(lc, o, p, p.KeepFor(ScriptTable.GroupOf(ScriptTable.FromName(langs[i].Scripts[0]))));
                if (keep == 0) continue;
                umin[o] = Math.Min(umin[o], Math.Log(lc.Top[o][keep - 1].Count / Math.Max(1.0, lc.Total[o])));
            }
        }

        // Unseen word value: the same for every language (lowest stored word value of any language minus a margin).
        double wordUnseen = 0;
        if (p.WordN > 0 || p.WordNLists > 0)
        {
            foreach (int i in ids)
            {
                var lc = counts[i]!;
                var top = SelectWords(lc, p);
                if (top.Length == 0) continue;
                wordUnseen = Math.Min(wordUnseen, Math.Log(top[^1].Count / Math.Max(1.0, lc.WordTotal)));
            }
            wordUnseen -= p.WordDelta;
        }

        foreach (var g in groups)
        {
            var members = g.ToArray();
            int[] keepArr = p.KeepFor(g.Key);
            int bits = p.BucketBitsFor(g.Key, members.Length);
            int buckets = 1 << bits;
            uint mask = (uint)buckets - 1;
            int gvb = p.ValueBitsFor(g.Key);
            int stride = gvb == 4 ? (members.Length + 1) / 2 : members.Length;
            var table = new byte[(long)buckets * stride];
            w.Write((byte)bits);
            w.Write((byte)gvb);
            w.Write((ushort)members.Length);
            foreach (int i in members) w.Write((ushort)modelId[i]);
            int levels = (1 << gvb) - 1;

            var prm = new List<float>();
            for (int k = 0; k < members.Length; k++)
            {
                var lc = counts[members[k]]!;
                for (int o = 0; o < GramBuffer.Orders; o++)
                {
                    var top = lc.Top[o];
                    int keep = Kept(lc, o, p, keepArr);
                    if (keep == 0)
                    {
                        prm.Add(-20f); prm.Add(1f); prm.Add(o >= GramBuffer.WordOrders ? (float)(umin[o] - p.Delta[o]) + p.XNeutral : -20f);
                        continue;
                    }
                    double total = Math.Max(1.0, lc.Total[o]);
                    double hi = Math.Log(top[0].Count / total);
                    double lo = Math.Log(top[keep - 1].Count / total);
                    double step = hi > lo ? (hi - lo) / (levels - 1) : 1.0;
                    for (int e = 0; e < keep; e++)
                    {
                        double lp = Math.Log(top[e].Count / total);
                        int v = 1 + (int)Math.Round((lp - lo) / step);
                        if (v > levels) v = levels;
                        int bucket = (int)(top[e].Hash & mask);
                        stats.Entries++;
                        if (gvb == 4)
                        {
                            int idx = bucket * stride + (k >> 1);
                            int shift = (k & 1) << 2;
                            if (((table[idx] >> shift) & 15) != 0) { stats.Collisions++; continue; }
                            table[idx] |= (byte)(v << shift);
                        }
                        else
                        {
                            int idx = bucket * stride + k;
                            if (table[idx] != 0) { stats.Collisions++; continue; }
                            table[idx] = (byte)v;
                        }
                    }
                    prm.Add((float)lo);
                    prm.Add((float)step);
                    prm.Add((float)(umin[o] - p.Delta[o]));
                }
            }
            foreach (float f in prm) w.Write(f);
            w.Write((uint)table.Length);
            w.Write(table);
            stats.TableBytes += table.Length;
            w.Flush();
            long beforeWords = ms.Position;
            WriteWords(w, p, counts, members, g.Key, wordUnseen);
            w.Flush();
            stats.WordBytes += ms.Position - beforeWords;
        }
        w.Flush();
        return ms.ToArray();
    }

    internal static (uint Hash, float Count)[] SelectWords(LangCounts lc, ModelParams p)
    {
        int n = lc.HasNatural ? p.WordN : p.WordNLists;
        return lc.WordTop.Take(n).ToArray();
    }

    /// <summary>Per language an open-addressing table of 16-bit entries: value (1 and up) low, key check above.</summary>
    private static void WriteWords(BinaryWriter w, ModelParams p, LangCounts?[] counts, int[] members, byte group, double unseen)
    {
        bool any = (p.WordN > 0 || p.WordNLists > 0) && members.Length >= 2;
        w.Write((byte)(any ? 1 : 0));
        if (!any) return;
        int vb = p.WordValueBits;
        int levels = (1 << vb) - 1;
        var tables = new List<ushort[]>();
        var hdr = new List<(int Size, float Floor, float Step)>();
        foreach (int i in members)
        {
            var lc = counts[i]!;
            var top = SelectWords(lc, p);
            if (top.Length == 0) { tables.Add(Array.Empty<ushort>()); hdr.Add((0, -20f, 1f)); continue; }
            int size = (int)Math.Ceiling(top.Length / 0.6) + 1;
            var t = new ushort[size];
            double tot = Math.Max(1.0, lc.WordTotal);
            double hi = Math.Log(top[0].Count / tot), lo = Math.Log(top[^1].Count / tot);
            double step = hi > lo ? (hi - lo) / (levels - 1) : 1.0;
            foreach (var (h, c) in top)
            {
                int v = 1 + (int)Math.Round((Math.Log(c / tot) - lo) / step);
                if (v > levels) v = levels;
                uint fp = ((h * 0x9E3779B1u) >> 16) & ((1u << (16 - vb)) - 1);
                int idx = (int)(((ulong)h * (uint)size) >> 32);
                while (t[idx] != 0) { if (++idx == size) idx = 0; }
                t[idx] = (ushort)((fp << vb) | (uint)v);
            }
            tables.Add(t);
            hdr.Add((size, (float)lo, (float)step));
        }
        for (int k = 0; k < members.Length; k++)
        {
            w.Write((ushort)hdr[k].Size);
            w.Write(hdr[k].Floor);
            w.Write(hdr[k].Step);
            w.Write((float)unseen);
        }
        foreach (var t in tables) foreach (ushort e in t) w.Write(e);
    }

    private static int Kept(LangCounts lc, int o, ModelParams p, int[] keepArr)
    {
        var top = lc.Top[o];
        int keep = 0;
        while (keep < top.Length && keep < keepArr[o] && top[keep].Count >= p.MinCount) keep++;
        return keep;
    }

    internal sealed class BuildStats
    {
        public long Entries, Collisions, TableBytes, WordBytes;
    }
}
