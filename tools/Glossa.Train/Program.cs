using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Glossa.Train;

internal static class Program
{
    // Entries that exist in langdata_lstm but are fetched only to inspect them; see docs/MODEL.md for the decision.
    internal static readonly string[] Inspect = { "akk", "enm", "frm", "ita_old", "spa_old", "kat_old", "deu_latf" };

    private static async Task<int> Main(string[] args)
    {
        string dataDir = FindDataDir();
        string cmd = args.Length > 0 ? args[0] : "help";
        switch (cmd)
        {
            case "fetch":
                {
                    var codes = LanguageTable.All.Select(l => l.Code).Concat(Inspect).ToList();
                    return await Fetch.RunAsync(dataDir, codes);
                }
            default:
                Console.WriteLine("Commands: fetch");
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
