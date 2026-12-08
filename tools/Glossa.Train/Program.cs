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
        string cmd = args.Length > 0 ? args[0] : "help";
        switch (cmd)
        {
            case "fetch":
                {
                    var codes = LanguageTable.All.Select(l => l.Code).ToList();
                    return await Fetch.RunAsync(dataDir, codes);
                }
            case "tune":
                {
                    var tuner = new Tuner(dataDir, false);
                    foreach (string spec in args.Skip(1))
                    {
                        var p = new ModelParams();
                        Tuner.Apply(p, spec);
                        var r = tuner.Evaluate(p);
                        Console.WriteLine($"{p}\n  size={r.Size / 1024} KB coll={r.Collisions:P1} acc10..100: " +
                            string.Join(" ", r.Macro.Select(x => x.ToString("P1"))));
                        if (Environment.GetEnvironmentVariable("GLOSSA_WORST") != null)
                            Console.WriteLine("  worst@100: " + string.Join(" ", r.PerLang.OrderBy(kv => kv.Value[4]).Take(40).Select(kv => $"{kv.Key}:{kv.Value[4]:P0}")));
                        Console.WriteLine("  confusions@100: " + string.Join(" ", tuner.Confusions.OrderByDescending(kv => kv.Value).Take(40).Select(kv => $"{kv.Key}={kv.Value}")));
                        tuner.Confusions.Clear();
                    }
                    return 0;
                }
            case "calibrate":
                {
                    var tuner = new Tuner(dataDir, false);
                    var p = new ModelParams();
                    Tuner.Apply(p, string.Join(' ', args.Skip(1)));
                    tuner.Calibrate(p);
                    return 0;
                }
            case "train":
                {
                    var tuner = new Tuner(dataDir, true);
                    var p = new ModelParams();
                    Tuner.Apply(p, string.Join(' ', args.Skip(1)));
                    byte[] bytes = ModelBuilder.Build(tuner.All, p, out var st);
                    string outPath = Path.Combine(Path.GetDirectoryName(dataDir)!, "src", "Glossa", "Models", "glossa.bin");
                    Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
                    File.WriteAllBytes(outPath, bytes);
                    Console.WriteLine($"{p}\nWrote {outPath}: {bytes.Length} bytes, {st.Entries} entries, {(double)st.Collisions / st.Entries:P1} collisions");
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
