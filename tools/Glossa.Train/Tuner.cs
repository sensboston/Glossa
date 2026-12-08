using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Glossa.Train;

/// <summary>Counting with a disk cache, and parameter evaluation on the validation split.</summary>
internal sealed class Tuner
{
    private readonly string _dataDir;
    private readonly double _alpha;
    public readonly LanguageInfo[] Langs = LanguageTable.All;
    public readonly LangCounts?[] Fit;
    public readonly LangCounts?[] All;
    public readonly LangCounts?[] FitL;
    public readonly LangCounts?[] AllL;
    private readonly Dictionary<int, Dictionary<int, string[]>> _valL = new();
    private readonly Dictionary<int, Dictionary<int, string[]>> _val = new();
    public readonly Dictionary<string, int> Confusions = new();
    public static readonly string[][] ScenarioSets =
    {
        new[] { "rus", "ukr", "bel", "bul", "srp" }, new[] { "spa", "por", "glg", "cat" }, new[] { "dan", "nor", "swe" },
        new[] { "ces", "slk" }, new[] { "hrv", "srp_latn", "bos" }, new[] { "msa", "ind" }, new[] { "eng", "fra", "deu" },
    };
    public static readonly int[] Lengths = { 10, 20, 30, 50, 100 };

    public Tuner(string dataDir, bool needAll, double alpha)
    {
        _dataDir = dataDir;
        _alpha = alpha;
        Fit = new LangCounts?[Langs.Length];
        All = new LangCounts?[Langs.Length];
        FitL = new LangCounts?[Langs.Length];
        AllL = new LangCounts?[Langs.Length];
        Directory.CreateDirectory(Path.Combine(dataDir, "test"));
        var sw = Stopwatch.StartNew();
        Parallel.For(0, Langs.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, i =>
        {
            string code = Langs[i].Code;
            if (!File.Exists(Path.Combine(dataDir, "raw", code + ".txt"))) return;
            var leip = Corpus.LoadLeipzig(dataDir, code);
            if (leip != null)
            {
                var (lfit, lval, ltest) = Corpus.Split(leip);
                Directory.CreateDirectory(Path.Combine(dataDir, "test_leipzig"));
                File.WriteAllLines(Path.Combine(dataDir, "test_leipzig", code + ".txt"), ltest, new UTF8Encoding(false));
                FitL[i] = CachedL("leip_fit", code, () => lfit);
                if (needAll) AllL[i] = CachedL("leip_all", code, () => lfit.Concat(lval).ToList());
                var dl = new Dictionary<int, string[]>();
                foreach (int len in Lengths) dl[len] = Corpus.Windows(lval, len, 60).ToArray();
                lock (_valL) _valL[i] = dl;
            }
            var lines = Corpus.LoadShuffled(dataDir, code);
            var (fit, val, test) = Corpus.Split(lines);
            File.WriteAllLines(Path.Combine(dataDir, "test", code + ".txt"), test, new UTF8Encoding(false));
            Fit[i] = Cached("fit", code, () => fit);
            if (needAll) All[i] = Cached("all", code, () => fit.Concat(val).ToList());
            var d = new Dictionary<int, string[]>();
            foreach (int len in Lengths) d[len] = Corpus.Windows(val, len, 60).ToArray();
            lock (_val) _val[i] = d;
        });
        Console.WriteLine($"Prepared {Fit.Count(x => x != null)} languages in {sw.Elapsed.TotalSeconds:F1}s");
    }

    private LangCounts Cached(string kind, string code, Func<List<string>> lines)
    {
        string dir = Path.Combine(_dataDir, "cache", kind + "_a" + _alpha.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, code + ".cnt");
        if (File.Exists(path)) return Read(path);
        var lc = LangCounts.Count(lines(), _alpha);
        Write(path, lc);
        return lc;
    }

    private LangCounts CachedL(string kind, string code, Func<List<string>> lines)
    {
        string dir = Path.Combine(_dataDir, "cache", kind);
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, code + ".cnt");
        if (File.Exists(path)) return Read(path);
        var lc = LangCounts.CountLines(lines(), true);
        Write(path, lc);
        return lc;
    }

    /// <summary>Counts for the model builder: lists and natural text mixed, cross-word grams dropped if not wanted.</summary>
    public static LangCounts?[] Mix(LangCounts?[] lists, LangCounts?[] natural, ModelParams p)
    {
        var r = new LangCounts?[lists.Length];
        for (int i = 0; i < r.Length; i++)
        {
            if (lists[i] == null) continue;
            var nat = natural[i];
            if (nat != null && !p.Cross)
            {
                var copy = new LangCounts { WordTotal = nat.WordTotal, WordTop = nat.WordTop, HasNatural = true };
                for (int o = 0; o < GramBuffer.Orders; o++)
                {
                    copy.Total[o] = nat.Total[o];
                    copy.Top[o] = o < GramBuffer.WordOrders ? nat.Top[o] : Array.Empty<(uint, float)>();
                }
                nat = copy;
            }
            r[i] = LangCounts.Merge(lists[i]!, nat, p.Lambda);
        }
        return r;
    }

    private static void Write(string path, LangCounts lc)
    {
        using var w = new BinaryWriter(File.Create(path));
        for (int o = 0; o < GramBuffer.Orders; o++)
        {
            w.Write(lc.Total[o]);
            w.Write(lc.Top[o].Length);
            foreach (var (h, c) in lc.Top[o]) { w.Write(h); w.Write(c); }
        }
        w.Write(lc.WordTotal);
        w.Write(lc.HasNatural);
        w.Write(lc.WordTop.Length);
        foreach (var (h, c) in lc.WordTop) { w.Write(h); w.Write(c); }
    }

    private static LangCounts Read(string path)
    {
        using var r = new BinaryReader(File.OpenRead(path));
        var lc = new LangCounts();
        for (int o = 0; o < GramBuffer.Orders; o++)
        {
            lc.Total[o] = r.ReadDouble();
            int n = r.ReadInt32();
            var a = new (uint, float)[n];
            for (int i = 0; i < n; i++) a[i] = (r.ReadUInt32(), r.ReadSingle());
            lc.Top[o] = a;
        }
        lc.WordTotal = r.ReadDouble();
        lc.HasNatural = r.ReadBoolean();
        int wn = r.ReadInt32();
        var wa = new (uint, float)[wn];
        for (int i = 0; i < wn; i++) wa[i] = (r.ReadUInt32(), r.ReadSingle());
        lc.WordTop = wa;
        return lc;
    }

    public sealed class Result
    {
        public int Size;
        public double[] Macro = new double[Lengths.Length];
        public double[] MacroL = new double[Lengths.Length];
        public Dictionary<string, double[]> PerLang = new();
        public double Collisions;
        public double NaturalFull, NaturalCut;
        public List<(string Name, double[] Acc)> Scenarios = new();
    }

    public Result Evaluate(ModelParams p, LanguageDetector? restricted = null)
    {
        byte[] bytes = ModelBuilder.Build(Mix(Fit, FitL, p), p, out var st);
        var model = Model.Load(bytes);
        var det = new LanguageDetector(model, null);
        var res = new Result { Size = bytes.Length, Collisions = st.Entries == 0 ? 0 : (double)st.Collisions / st.Entries };
        res.Macro = Macro(det, _val, res, false);
        res.MacroL = Macro(det, _valL, res, true);
        int okFull = 0, okCut = 0;
        foreach (var (code, text) in Glossa.Tests.Sentences.All)
        {
            if (det.DetectBest(text)?.Language.Code == code) okFull++;
            string cut = Corpus.Windows(new[] { text }, 30, 1).FirstOrDefault() ?? text;
            if (det.DetectBest(cut)?.Language.Code == code) okCut++;
        }
        foreach (var codes in ScenarioSets)
        {
            var rd = new LanguageDetector(model, codes);
            var acc = new double[3];
            for (int li = 0; li < 3; li++)
            {
                int len = new[] { 10, 30, 100 }[li];
                var accs = new List<double>();
                foreach (string code in codes)
                {
                    int i = Array.FindIndex(Langs, l => l.Code == code);
                    if (i < 0 || !_valL.TryGetValue(i, out var set)) continue;
                    var samples = set[len];
                    if (samples.Length == 0) continue;
                    accs.Add((double)samples.Count(x => rd.DetectBest(x)?.Language.Code == code) / samples.Length);
                }
                acc[li] = accs.Count == 0 ? double.NaN : accs.Average();
            }
            res.Scenarios.Add((string.Join("/", codes), acc));
        }
        res.NaturalFull = (double)okFull / Glossa.Tests.Sentences.All.Length;
        res.NaturalCut = (double)okCut / Glossa.Tests.Sentences.All.Length;
        return res;
    }

    private double[] Macro(LanguageDetector det, Dictionary<int, Dictionary<int, string[]>> sets, Result res, bool leip)
    {
        var perLang = new ConcurrentDictionary<string, double[]>();
        Parallel.For(0, Langs.Length, i =>
        {
            if (!sets.TryGetValue(i, out var set)) return;
            var acc = new double[Lengths.Length];
            for (int li = 0; li < Lengths.Length; li++)
            {
                var samples = set[Lengths[li]];
                if (samples.Length == 0) { acc[li] = double.NaN; continue; }
                int ok = 0;
                foreach (string s in samples)
                {
                    var best = det.DetectBest(s);
                    if (best != null && best.Value.Language.Code == Langs[i].Code) ok++;
                    else if (li == Lengths.Length - 1)
                    {
                        string got = best?.Language.Code ?? "-";
                        lock (Confusions) { Confusions.TryGetValue(Langs[i].Code + ">" + got, out int c); Confusions[Langs[i].Code + ">" + got] = c + 1; }
                    }
                }
                acc[li] = (double)ok / samples.Length;
            }
            perLang[Langs[i].Code] = acc;
        });
        if (!leip) res.PerLang = new Dictionary<string, double[]>(perLang);
        var macro = new double[Lengths.Length];
        for (int li = 0; li < Lengths.Length; li++)
        {
            var vals = perLang.Values.Select(a => a[li]).Where(x => !double.IsNaN(x)).ToArray();
            macro[li] = vals.Length == 0 ? 0 : vals.Average();
        }
        return macro;
    }

    /// <summary>Fits the confidence temperature (T = t0 + t1 ln(1 + letters)) on the validation windows.</summary>
    public (float T0, float T1) Calibrate(ModelParams p)
    {
        byte[] bytes = ModelBuilder.Build(Mix(Fit, FitL, p), p, out _);
        var det = new LanguageDetector(Model.Load(bytes), null);
        var samples = new List<(float[] Scores, int Letters, int Correct)>();
        var lockObj = new object();
        Parallel.For(0, Langs.Length, i =>
        {
            if (Fit[i] == null) return;
            var local = new List<(float[], int, int)>();
            foreach (int len in Lengths)
            {
                var src = _valL.TryGetValue(i, out var vl) ? vl[len] : _val[i][len];
                foreach (string s in src)
                {
                    if (!det.TryScore(s, out var cand, out var scores, out int letters)) continue;
                    int model = Array.FindIndex(det.ModelLanguages(), l => l.Code == Langs[i].Code);
                    int c = Array.IndexOf(cand, (ushort)model);
                    local.Add((scores, letters, c));
                }
            }
            lock (lockObj) samples.AddRange(local);
        });
        Console.WriteLine($"Calibration samples: {samples.Count}");
        double best = double.MaxValue;
        (float, float) bt = (1, 0);
        for (float t0 = 0.1f; t0 <= 30; t0 *= 1.15f)
            for (float t1 = 0; t1 <= 8; t1 += 0.25f)
            {
                double nll = Nll(samples, t0, t1);
                if (nll < best) { best = nll; bt = (t0, t1); }
            }
        Console.WriteLine($"Best T0={bt.Item1:F2} T1={bt.Item2:F2} NLL={best:F4}");
        // Reliability by confidence bin.
        var bins = new (int N, int Ok, double Sum)[10];
        foreach (var (sc, letters, correct) in samples)
        {
            float temp = Math.Max(0.05f, bt.Item1 + bt.Item2 * MathF.Log(1 + letters));
            float mx = sc.Max();
            double z = 0;
            int top = 0;
            for (int k = 0; k < sc.Length; k++) { z += Math.Exp((sc[k] - mx) / temp); if (sc[k] > sc[top]) top = k; }
            double conf = 1.0 / z;
            int b = Math.Min(9, (int)(conf * 10));
            bins[b].N++; bins[b].Sum += conf; if (top == correct) bins[b].Ok++;
        }
        for (int b = 0; b < 10; b++)
            if (bins[b].N > 0)
                Console.WriteLine($"  conf {b * 10}-{b * 10 + 10}%: n={bins[b].N} mean conf={bins[b].Sum / bins[b].N:P1} accuracy={(double)bins[b].Ok / bins[b].N:P1}");
        return bt;
    }

    private static double Nll(List<(float[] Scores, int Letters, int Correct)> samples, float t0, float t1)
    {
        double total = 0;
        foreach (var (sc, letters, correct) in samples)
        {
            float temp = Math.Max(0.05f, t0 + t1 * MathF.Log(1 + letters));
            float mx = sc.Max();
            double z = 0;
            for (int k = 0; k < sc.Length; k++) z += Math.Exp((sc[k] - mx) / temp);
            double pc = correct < 0 ? 1e-6 : Math.Exp((sc[correct] - mx) / temp) / z;
            total -= Math.Log(Math.Max(pc, 1e-6));
        }
        return total / samples.Count;
    }

    public static void Apply(ModelParams p, string spec)
    {
        foreach (string kv in spec.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = kv.IndexOf('=');
            string k = kv.Substring(0, eq), v = kv.Substring(eq + 1);
            switch (k)
            {
                case "bits": p.BucketBits = int.Parse(v); break;
                case "bh": p.HanExtra = int.Parse(v); break;
                case "bl": p.LatinExtra = int.Parse(v); break;
                case "bc": p.CyrlExtra = int.Parse(v); break;
                case "wn": p.WordN = int.Parse(v); break;
                case "wl": p.WordNLists = int.Parse(v); break;
                case "ww": p.WordWeight = float.Parse(v, System.Globalization.CultureInfo.InvariantCulture); break;
                case "wd": p.WordDelta = float.Parse(v, System.Globalization.CultureInfo.InvariantCulture); break;
                case "wv": p.WordValueBits = int.Parse(v); break;
                case "vbc": p.CyrlValueBits = int.Parse(v); break;
                case "vb": p.ValueBits = int.Parse(v); break;
                case "min": p.MinCount = int.Parse(v); break;
                case "keep": p.Keep = Ints(v); break;
                case "hankeep": p.HanKeep = Ints(v); break;
                case "lambda": p.Lambda = double.Parse(v, System.Globalization.CultureInfo.InvariantCulture); break;
                case "cross": p.Cross = v != "0"; break;
                case "xneutral": p.XNeutral = float.Parse(v, System.Globalization.CultureInfo.InvariantCulture); break;
                case "delta": p.Delta = Fill(v); break;
                case "w": p.Weights = Fill(v); break;
                case "t": { var a = v.Split(','); p.T0 = float.Parse(a[0]); p.T1 = a.Length > 1 ? float.Parse(a[1]) : 0; break; }
                default: throw new ArgumentException("Unknown key " + k);
            }
        }
    }

    private static int[] Ints(string v)
    {
        var a = v.Split(',').Select(int.Parse).ToArray();
        return a.Concat(Enumerable.Repeat(0, GramBuffer.Orders - a.Length)).ToArray();
    }

    private static float[] Fill(string v)
    {
        var a = v.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        return a.Length == 1 ? Enumerable.Repeat(a[0], GramBuffer.Orders).ToArray() : a.Concat(Enumerable.Repeat(a[^1], GramBuffer.Orders - a.Length)).ToArray();
    }
}
