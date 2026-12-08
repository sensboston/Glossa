using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Glossa.Train;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        string dataDir = FindDataDir();
        double alpha = 1.0;
        var rest = new System.Collections.Generic.List<string>();
        foreach (string a in args)
        {
            if (a.StartsWith("--alpha=")) alpha = double.Parse(a.Substring(8), System.Globalization.CultureInfo.InvariantCulture);
            else rest.Add(a);
        }
        args = rest.ToArray();
        string cmd = args.Length > 0 ? args[0] : "help";
        switch (cmd)
        {
            case "fetch":
                {
                    var codes = LanguageTable.All.Select(l => l.Code).ToList();
                    return await Fetch.RunAsync(dataDir, codes);
                }
            case "fetch-leipzig":
                return await Downloads.FetchLeipzigAsync(dataDir);
            case "fetch-tatoeba":
                return await Downloads.FetchTatoebaAsync(dataDir);
            case "tune":
                {
                    var tuner = new Tuner(dataDir, false, alpha);
                    foreach (string spec in args.Skip(1))
                    {
                        var p = new ModelParams();
                        Tuner.Apply(p, spec);
                        var r = tuner.Evaluate(p);
                        Console.WriteLine($"{p}\n  size={r.Size / 1024} KB coll={r.Collisions:P1} acc10..100: " +
                            string.Join(" ", r.Macro.Select(x => x.ToString("P1"))) + "\n  leipzig-val: " + string.Join(" ", r.MacroL.Select(x => x.ToString("P1"))) + $" natural: full {r.NaturalFull:P1} cut30 {r.NaturalCut:P1}");
                        Console.WriteLine("  groups@10/30/100 (leipzig val): " + string.Join("  ", r.Scenarios.Select(x => $"{x.Name.Split('/')[0]}.. {x.Acc[0] * 100:F1}/{x.Acc[1] * 100:F1}/{x.Acc[2] * 100:F1}")));
                        if (Environment.GetEnvironmentVariable("GLOSSA_WORST") != null)
                            Console.WriteLine("  worst@100: " + string.Join(" ", r.PerLang.OrderBy(kv => kv.Value[4]).Take(40).Select(kv => $"{kv.Key}:{kv.Value[4]:P0}")));
                        Console.WriteLine("  confusions@100: " + string.Join(" ", tuner.Confusions.OrderByDescending(kv => kv.Value).Take(40).Select(kv => $"{kv.Key}={kv.Value}")));
                        tuner.Confusions.Clear();
                    }
                    return 0;
                }
            case "calibrate":
                {
                    var tuner = new Tuner(dataDir, false, alpha);
                    var p = new ModelParams();
                    Tuner.Apply(p, string.Join(' ', args.Skip(1)));
                    tuner.Calibrate(p);
                    return 0;
                }
            case "train":
                {
                    var tuner = new Tuner(dataDir, true, alpha);
                    var p = new ModelParams();
                    Tuner.Apply(p, string.Join(' ', args.Skip(1)));
                    byte[] bytes = ModelBuilder.Build(Tuner.Mix(tuner.All, tuner.AllL, p), p, out var st);
                    string outPath = Path.Combine(Path.GetDirectoryName(dataDir)!, "src", "Glossa", "Models", "glossa.bin");
                    Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
                    File.WriteAllBytes(outPath, bytes);
                    Console.WriteLine($"{p}\nWrote {outPath}: {bytes.Length} bytes, {st.Entries} entries, {(double)st.Collisions / st.Entries:P1} collisions\nComponents: gram tables {st.TableBytes / 1024} KB, word tables {st.WordBytes / 1024} KB, other (header, language table, parameters) {(bytes.Length - st.TableBytes - st.WordBytes) / 1024} KB");
                    return 0;
                }
            case "scripts":
                {
                    // Checks the declared scripts of each language against the letters of its corpus.
                    foreach (var l in LanguageTable.All)
                    {
                        string path = Path.Combine(dataDir, "raw", l.Code + ".txt");
                        if (!File.Exists(path)) continue;
                        var counts = new int[ScriptTable.Count];
                        var buf = new char[4096];
                        foreach (string line in File.ReadLines(path))
                        {
                            string t = line.Length > 4000 ? line.Substring(0, 4000) : line;
                            TextNormalizer.Normalize(t, buf, counts, default, out _);
                        }
                        long total = counts.Sum(x => (long)x);
                        uint declared = ScriptTable.MaskOf(l.Scripts);
                        long own = 0;
                        for (int s = 1; s < ScriptTable.Count; s++) if ((declared & (1u << s)) != 0) own += counts[s];
                        string top = string.Join(" ", Enumerable.Range(1, ScriptTable.Count - 1).OrderByDescending(s => counts[s]).Take(3).Where(s => counts[s] > 0).Select(s => $"{ScriptTable.Name((byte)s)}={counts[s] * 100.0 / total:F1}%"));
                        Console.WriteLine($"{l.Code,-10} declared {own * 100.0 / Math.Max(1, total),5:F1}%  {top}");
                    }
                    return 0;
                }
            default:
                Console.WriteLine("Commands: fetch, tune <spec>...");
                return cmd == "help" ? 0 : 2;
        }
    }

    internal static string FindDataDir()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "Glossa.slnx"))) dir = Path.GetDirectoryName(dir);
        return Path.Combine(dir ?? Directory.GetCurrentDirectory(), "data");
    }
}
