using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Glossa.Eval;

internal sealed partial class Report
{
    private const int TatoebaPerLanguage = 500;
    private static readonly int[] CutLengths = { 0, 30, 20, 10 };   // 0 = full sentence

    private Dictionary<string, string[]>? _tat;
    private Dictionary<string, string[]>? _leipTest;
    private readonly Dictionary<string, string[]> _variants = new();
    private LanguageDetector? _before;

    private string DataDir => Program.FindDataDir();

    private LanguageDetector Before()
    {
        if (_before != null) return _before;
        string path = Path.Combine(DataDir, "model_before.bin");
        _before = new LanguageDetector(Model.Load(File.ReadAllBytes(path)), null);
        return _before;
    }

    private LanguageDetector BeforeRestricted(IEnumerable<string> codes)
    {
        var m = Model.Load(File.ReadAllBytes(Path.Combine(DataDir, "model_before.bin")));
        return new LanguageDetector(m, codes);
    }

    private Dictionary<string, string[]> LoadTatoeba()
    {
        if (_tat != null) return _tat;
        _tat = new Dictionary<string, string[]>();
        string dir = Path.Combine(DataDir, "tatoeba");
        foreach (string file in Directory.EnumerateFiles(dir, "*.txt"))
        {
            string code = Path.GetFileNameWithoutExtension(file);
            var lines = new List<string>();
            foreach (string l in File.ReadLines(file, Encoding.UTF8))
            {
                int tab = l.IndexOf('\t');
                string t = (tab >= 0 ? l.Substring(tab + 1) : l).Trim();
                if (t.Length >= 3) lines.Add(t);
            }
            ulong st = 0x7A7A7A ^ Fnv(code);
            for (int i = lines.Count - 1; i > 0; i--)
            {
                st += 0x9E3779B97F4A7C15UL;
                ulong z = st;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                z ^= z >> 31;
                int j = (int)(z % (ulong)(i + 1));
                (lines[i], lines[j]) = (lines[j], lines[i]);
            }
            _tat[code] = lines.Take(TatoebaPerLanguage).ToArray();
        }
        return _tat;
    }

    private static ulong Fnv(string s)
    {
        ulong h = 14695981039346656037UL;
        foreach (char c in s) h = (h ^ c) * 1099511628211UL;
        return h;
    }

    private string[] Variant(string setName, Dictionary<string, string[]> set, string code, int len, double rate)
    {
        string key = $"{setName}|{code}|{len}|{rate}";
        if (_variants.TryGetValue(key, out var v)) return v;
        var res = set[code].Select((s, i) =>
        {
            string t = len == 0 ? s : (Glossa.Train.Corpus.Windows(new[] { s }, len, 1).FirstOrDefault() ?? s);
            return rate == 0 ? t : Noise.Apply(t, rate, (ulong)(i * 31 + len));
        }).ToArray();
        _variants[key] = res;
        return res;
    }

    /// <summary>Macro accuracy over the languages of a sample set; truth is the canonical ISO 639-3 key.</summary>
    private double Macro(DetectorUnderTest d, string setName, Dictionary<string, string[]> set, IEnumerable<LanguageInfo> langs, int len, double rate)
    {
        var accs = new List<double>();
        foreach (var l in langs)
        {
            if (!set.ContainsKey(l.Code) || set[l.Code].Length == 0) continue;
            string truth = Systems.Canon(l.Iso6393);
            var samples = Variant(setName, set, l.Code, len, rate);
            int ok = 0;
            foreach (string s in samples) if (d.Detect(s) == truth) ok++;
            accs.Add((double)ok / samples.Length);
        }
        return accs.Count == 0 ? double.NaN : accs.Average();
    }

    private IEnumerable<LanguageInfo> TatLangs() => _data.Langs.Where(l => LoadTatoeba().TryGetValue(l.Code, out var s) && s.Length >= 10);

    private string Row4(DetectorUnderTest d, string setName, Dictionary<string, string[]> set, IEnumerable<LanguageInfo> langs, double rate) =>
        string.Join(" | ", CutLengths.Select(len => Pct(Macro(d, setName, set, langs, len, rate))));

    private void Tatoeba()
    {
        var tat = LoadTatoeba();
        var langs = TatLangs().ToArray();
        int sentences = langs.Sum(l => tat[l.Code].Length);
        P("## Tatoeba (independent natural-text benchmark)");
        P();
        P("Sentences from the Tatoeba per-language exports (`downloads.tatoeba.org`, CC BY 2.0 FR; a subset is CC0). They were never used for training or tuning. Up to 500 sentences per language, fixed seed, languages with at least 10 sentences: " +
          $"{langs.Length} languages, {sentences} sentences. \"Full\" is the whole sentence, 30 / 20 / 10 cut it at a word boundary within that many characters; \"5%\" adds synthetic OCR errors. Accuracy is the macro average over languages, in percent; a prediction is right when the ISO 639-3 codes match (Chinese, Norwegian, Kurdish and Serbian script variants count as one language). \"Round 2\" is the previous model (n-grams from langdata mixed with Leipzig sentences); \"round 3\" is the current one (plus whole-word tables, 8-bit Cyrillic values).");
        P();
        var after = LanguageDetector.Default;
        P($"### Glossa on all its languages ({langs.Length} of them have Tatoeba data)");
        P();
        P("| Model | Noise | Full | 30 | 20 | 10 |");
        P("|---|---|---:|---:|---:|---:|");
        foreach (var (name, det) in new[] { ("round 2", Before()), ("round 3", after) })
            foreach (double rate in new[] { 0.0, 0.05 })
                P($"| {name} | {(rate == 0 ? "clean" : "5%")} | {Row4(Systems.Glossa("Glossa " + name, det), "tat", tat, langs, rate)} |");
        P();

        var shared = langs.Where(l => _linguaByKey.ContainsKey(Systems.Canon(l.Iso6393))).ToArray();
        var keys = shared.Select(l => Systems.Canon(l.Iso6393)).Distinct().ToArray();
        P($"### Glossa vs Lingua on the shared languages ({keys.Length} languages; every system sees only these)");
        P();
        P("| System | Noise | Full | 30 | 20 | 10 |");
        P("|---|---|---:|---:|---:|---:|");
        var codes = shared.Select(l => l.Code).ToArray();
        var lingua = Systems.LinguaDetector("Lingua", keys.Select(k => _linguaByKey[k]), _linguaKeys);
        var systems = new[]
        {
            Systems.Glossa("Glossa round 2", BeforeRestricted(codes)),
            Systems.Glossa("Glossa round 3", LanguageDetector.Create(codes)),
            lingua,
        };
        foreach (var d in systems)
            foreach (double rate in new[] { 0.0, 0.05 })
                P($"| {d.Name} | {(rate == 0 ? "clean" : "5%")} | {Row4(d, "tat", tat, shared, rate)} |");
        P();

        var core = langs.Where(l => _ntcLangs.Contains(Systems.Canon(l.Iso6393))).ToArray();
        var coreKeys = core.Select(l => Systems.Canon(l.Iso6393)).Distinct().ToArray();
        P($"### NTextCat Core14 languages ({string.Join(", ", coreKeys.OrderBy(k => k))})");
        P();
        P("| System | Noise | Full | 30 | 20 | 10 |");
        P("|---|---|---:|---:|---:|---:|");
        var coreCodes = core.Select(l => l.Code).ToArray();
        var coreSystems = new[]
        {
            Systems.Glossa("Glossa round 2", BeforeRestricted(coreCodes)),
            Systems.Glossa("Glossa round 3", LanguageDetector.Create(coreCodes)),
            Systems.LinguaDetector("Lingua", coreKeys.Where(_linguaByKey.ContainsKey).Select(k => _linguaByKey[k]), _linguaKeys),
            NtcDetector(null),
        };
        foreach (var d in coreSystems)
            foreach (double rate in new[] { 0.0, 0.05 })
                P($"| {d.Name} | {(rate == 0 ? "clean" : "5%")} | {Row4(d, "tat", tat, core, rate)} |");
        P();

        P("### Restricted candidate sets (Tatoeba)");
        P();
        P("Candidates limited to the listed languages; clean text, full sentence / 30 / 10 characters, then 5% errors at 30. Lingua is shown for the languages it supports.");
        P();
        P("| Candidates | System | Languages | Full | 30 | 10 | 30, 5% |");
        P("|---|---|---:|---:|---:|---:|---:|");
        foreach (var (name, scodes) in ScenarioList)
        {
            var sl = scodes.Select(c => _data.Langs.First(l => l.Code == c)).Where(l => tat.ContainsKey(l.Code) && tat[l.Code].Length >= 10).ToArray();
            if (sl.Length < 2) continue;
            string label = name;
            void Line(DetectorUnderTest d, LanguageInfo[] ls)
            {
                P($"| {label} | {d.Name} | {ls.Length} | {Pct(Macro(d, "tat", tat, ls, 0, 0))} | {Pct(Macro(d, "tat", tat, ls, 30, 0))} | {Pct(Macro(d, "tat", tat, ls, 10, 0))} | {Pct(Macro(d, "tat", tat, ls, 30, 0.05))} |");
                label = "";
            }
            var cs = sl.Select(l => l.Code).ToArray();
            Line(Systems.Glossa("Glossa round 2", BeforeRestricted(cs)), sl);
            Line(Systems.Glossa("Glossa round 3", LanguageDetector.Create(cs)), sl);
            var ll = sl.Where(l => _linguaByKey.ContainsKey(Systems.Canon(l.Iso6393))).ToArray();
            if (ll.Length >= 2)
            {
                var d = Systems.LinguaDetector("Lingua", ll.Select(l => _linguaByKey[Systems.Canon(l.Iso6393)]), _linguaKeys);
                Line(d, ll);
            }
        }
        P();

        P("### Per language (Tatoeba, Glossa round 3, all languages)");
        P();
        P("| Code | Sentences | Full | 30 | 10 | Most confused with (full) |");
        P("|---|---:|---:|---:|---:|---|");
        var key = Systems.Glossa("Glossa round 3", after);
        foreach (var l in langs)
        {
            string truth = Systems.Canon(l.Iso6393);
            var wrong = new Dictionary<string, int>();
            double Acc(int len)
            {
                var s = Variant("tat", tat, l.Code, len, 0);
                int ok = 0;
                foreach (string x in s)
                {
                    string? g = key.Detect(x);
                    if (g == truth) ok++;
                    else if (len == 0) wrong[g ?? "-"] = wrong.GetValueOrDefault(g ?? "-") + 1;
                }
                return (double)ok / s.Length;
            }
            double full = Acc(0), a30 = Acc(30), a10 = Acc(10);
            string conf = wrong.Count == 0 ? "" : wrong.OrderByDescending(kv => kv.Value).First().Key;
            P($"| {l.Code} | {tat[l.Code].Length} | {Pct(full)} | {Pct(a30)} | {Pct(a10)} | {conf} |");
        }
        P();
    }

    private void LeipzigTest()
    {
        if (_leipTest == null)
        {
            _leipTest = new Dictionary<string, string[]>();
            string dir = Path.Combine(DataDir, "test_leipzig");
            foreach (string f in Directory.EnumerateFiles(dir, "*.txt"))
                _leipTest[Path.GetFileNameWithoutExtension(f)] = File.ReadAllLines(f, Encoding.UTF8).Where(x => x.Length > 0).Take(100000).ToArray();
        }
        var langs = _data.Langs.Where(l => _leipTest.ContainsKey(l.Code)).ToArray();
        P("## Leipzig test split (natural text, second held-out set)");
        P();
        P($"The last 10% of the shuffled Leipzig sentences of each language ({langs.Length} languages; never used for training or tuning). Windows are cut from consecutive held-out sentences at word boundaries (up to 100 per language and length). Same metrics as above; ISO 639-3 matching.");
        P();
        var windows = new Dictionary<string, string[]>();
        var bank = new Dictionary<string, string[]>();
        foreach (var l in langs)
            foreach (int len in new[] { 10, 20, 30, 50, 100 })
                bank[$"{l.Code}|{len}"] = Glossa.Train.Corpus.Windows(_leipTest[l.Code], len, 100).ToArray();
        double Acc(DetectorUnderTest d, IEnumerable<LanguageInfo> ls, int len, double rate)
        {
            var accs = new List<double>();
            foreach (var l in ls)
            {
                var s = bank[$"{l.Code}|{len}"];
                if (s.Length == 0) continue;
                if (rate > 0) s = s.Select((x, i) => Noise.Apply(x, rate, (ulong)(i * 17 + len))).ToArray();
                string truth = Systems.Canon(l.Iso6393);
                accs.Add((double)s.Count(x => d.Detect(x) == truth) / s.Length);
            }
            return accs.Count == 0 ? double.NaN : accs.Average();
        }
        int[] lens = { 10, 20, 30, 50, 100 };
        P("| System | Noise | 10 | 20 | 30 | 50 | 100 |");
        P("|---|---|---:|---:|---:|---:|---:|");
        var sh = langs.Where(l => _linguaByKey.ContainsKey(Systems.Canon(l.Iso6393))).ToArray();
        var keys = sh.Select(l => Systems.Canon(l.Iso6393)).Distinct().ToArray();
        var codes = sh.Select(l => l.Code).ToArray();
        var lingua = Systems.LinguaDetector("Lingua", keys.Select(k => _linguaByKey[k]), _linguaKeys);
        var all = new (DetectorUnderTest D, LanguageInfo[] L, string Tag)[]
        {
            (Systems.Glossa("Glossa round 2 (all languages)", Before()), langs, "all"),
            (Systems.Glossa("Glossa round 3 (all languages)", LanguageDetector.Default), langs, "all"),
            (Systems.Glossa("Glossa round 2 (shared set)", BeforeRestricted(codes)), sh, "shared"),
            (Systems.Glossa("Glossa round 3 (shared set)", LanguageDetector.Create(codes)), sh, "shared"),
            (lingua, sh, "shared"),
        };
        foreach (var (d, ls, _) in all)
            foreach (double rate in new[] { 0.0, 0.05 })
                P($"| {d.Name} | {(rate == 0 ? "clean" : "5%")} | {string.Join(" | ", lens.Select(len => Pct(Acc(d, ls, len, rate))))} |");
        P();
        P($"Shared set: {keys.Length} languages the model and Lingua both have.");
        P();
    }
}
