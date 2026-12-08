using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Glossa.Train;

namespace Glossa.Eval;

internal static class Program
{
    private static readonly int[] Lengths = { 10, 20, 30, 50, 100 };
    private const int MaxSamples = 100;

    private static int Main(string[] args)
    {
        string dataDir = FindDataDir();
        string cmd = args.Length > 0 ? args[0] : "report";
        var data = new EvalData(dataDir);
        switch (cmd)
        {
            case "spans":
                SpanTuning.Run(data);
                return 0;
            case "misses":
                {
                    var d = LanguageDetector.Default;
                    foreach (var (code, text) in Glossa.Tests.Sentences.All)
                    {
                        string cut = Glossa.Train.Corpus.Windows(new[] { text }, 30, 1).FirstOrDefault() ?? text;
                        var r = d.Detect(cut, 3);
                        if (r[0].Language.Code != code)
                            Console.WriteLine($"{code}: '{cut}' -> {string.Join(", ", r.Select(x => x.Language.Code + " " + x.Confidence.ToString("P0")))}");
                    }
                    return 0;
                }
            case "report":
                {
                    string root = Path.GetDirectoryName(dataDir)!;
                    string md = new Report(data).Build();
                    File.WriteAllText(Path.Combine(root, "docs", "ACCURACY.md"), md, new UTF8Encoding(false));
                    Console.WriteLine(md);
                    return 0;
                }
            default:
                Console.WriteLine("Commands: report, spans");
                return 2;
        }
    }

    internal static string FindDataDir()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "Glossa.slnx"))) dir = Path.GetDirectoryName(dir);
        return Path.Combine(dir ?? Directory.GetCurrentDirectory(), "data");
    }
}

/// <summary>Held-out and validation lines for every language.</summary>
internal sealed class EvalData
{
    public readonly Dictionary<string, List<string>> Test = new();
    public readonly Dictionary<string, List<string>> Validation = new();
    public readonly LanguageInfo[] Langs;

    public EvalData(string dataDir)
    {
        var all = new List<LanguageInfo>();
        foreach (var l in LanguageTable.All)
        {
            string path = Path.Combine(dataDir, "raw", l.Code + ".txt");
            if (!File.Exists(path)) continue;
            var lines = Glossa.Train.Corpus.LoadShuffled(dataDir, l.Code);
            var (_, val, test) = Glossa.Train.Corpus.Split(lines);
            Test[l.Code] = test;
            Validation[l.Code] = val;
            all.Add(l);
        }
        Langs = all.ToArray();
    }

    public static List<string> Windows(List<string> lines, int length, int max) => Glossa.Train.Corpus.Windows(lines, length, max);
}
