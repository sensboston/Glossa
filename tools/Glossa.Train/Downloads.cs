using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ICSharpCode.SharpZipLib.BZip2;

namespace Glossa.Train;

/// <summary>Downloads of the natural-text corpora: Leipzig Corpora Collection (training) and Tatoeba (test only).</summary>
internal static class Downloads
{
    public const string LeipzigHost = "https://downloads.wortschatz-leipzig.de/corpora/";
    public const string TatoebaHost = "https://downloads.tatoeba.org/exports/per_language/";

    /// <summary>Reads tools/Glossa.Train/leipzig.txt: "code corpusName" per line (# comments).</summary>
    public static List<(string Code, string Corpus)> ReadList(string dataDir, string file)
    {
        string path = Path.Combine(Path.GetDirectoryName(dataDir)!, "tools", "Glossa.Train", file);
        var list = new List<(string, string)>();
        foreach (string raw in File.ReadAllLines(path))
        {
            string l = raw.Trim();
            if (l.Length == 0 || l[0] == '#') continue;
            var f = l.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            list.Add((f[0], f[1].Trim()));
        }
        return list;
    }

    public static async Task<int> FetchLeipzigAsync(string dataDir)
    {
        string outDir = Path.Combine(dataDir, "leipzig");
        Directory.CreateDirectory(outDir);
        var list = ReadList(dataDir, "leipzig.txt");
        long total = 0;
        int failed = 0;
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("glossa-fetch/0.1");
        using var gate = new SemaphoreSlim(4);
        await Task.WhenAll(list.Select(async item =>
        {
            await gate.WaitAsync();
            try
            {
                string target = Path.Combine(outDir, item.Code + ".txt");
                if (File.Exists(target)) { Console.WriteLine($"{item.Code}: present"); return; }
                string tmp = Path.Combine(outDir, item.Corpus + ".tar.gz.part");
                for (int attempt = 1; ; attempt++)
                {
                    try
                    {
                        using (var resp = await http.GetAsync(LeipzigHost + item.Corpus + ".tar.gz", HttpCompletionOption.ResponseHeadersRead))
                        {
                            resp.EnsureSuccessStatusCode();
                            await using var fs = File.Create(tmp);
                            await using var s = await resp.Content.ReadAsStreamAsync();
                            await s.CopyToAsync(fs);
                        }
                        long size = new FileInfo(tmp).Length;
                        Interlocked.Add(ref total, size);
                        ExtractSentences(tmp, target + ".tmp");
                        File.Move(target + ".tmp", target, true);
                        File.Delete(tmp);
                        Console.WriteLine($"{item.Code}: {item.Corpus} {size / 1024 / 1024} MB downloaded");
                        return;
                    }
                    catch (Exception ex) when (attempt < 3)
                    {
                        Console.Error.WriteLine($"{item.Code}: attempt {attempt}: {ex.Message}");
                        await Task.Delay(2000 * attempt);
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"{item.Code}: FAILED {ex.Message}");
                        Interlocked.Increment(ref failed);
                        if (File.Exists(tmp)) File.Delete(tmp);
                        return;
                    }
                }
            }
            finally { gate.Release(); }
        }));
        Console.WriteLine($"Total downloaded: {total / 1024.0 / 1024.0:F1} MB; failed: {failed}");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>Keeps only the *-sentences.txt entry of the archive.</summary>
    private static void ExtractSentences(string tarGz, string target)
    {
        using var gz = new GZipStream(File.OpenRead(tarGz), CompressionMode.Decompress);
        using var tar = new TarReader(gz);
        TarEntry? e;
        while ((e = tar.GetNextEntry()) != null)
        {
            if (e.Name.EndsWith("-sentences.txt", StringComparison.Ordinal) && e.DataStream != null)
            {
                using var o = File.Create(target);
                e.DataStream.CopyTo(o);
                return;
            }
        }
        throw new InvalidDataException("No sentences file in " + tarGz);
    }

    public static async Task<int> FetchTatoebaAsync(string dataDir)
    {
        string outDir = Path.Combine(dataDir, "tatoeba");
        Directory.CreateDirectory(outDir);
        var list = ReadList(dataDir, "tatoeba.txt");   // "code tatoebaIso3"
        long total = 0;
        int failed = 0;
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("glossa-fetch/0.1");
        foreach (var (code, iso) in list)
        {
            string target = Path.Combine(outDir, code + ".txt");
            if (File.Exists(target)) { Console.WriteLine($"{code}: present"); continue; }
            try
            {
                using var resp = await http.GetAsync($"{TatoebaHost}{iso}/{iso}_sentences.tsv.bz2");
                resp.EnsureSuccessStatusCode();
                byte[] bytes = await resp.Content.ReadAsByteArrayAsync();
                total += bytes.Length;
                using var bz = new BZip2InputStream(new MemoryStream(bytes));
                using var rd = new StreamReader(bz, Encoding.UTF8);
                using var wr = new StreamWriter(target + ".tmp", false, new UTF8Encoding(false));
                string? line;
                int n = 0;
                while ((line = rd.ReadLine()) != null)
                {
                    var f = line.Split('\t');
                    if (f.Length < 3) continue;
                    wr.WriteLine(f[0] + "\t" + f[2]);
                    n++;
                }
                wr.Close();
                File.Move(target + ".tmp", target, true);
                Console.WriteLine($"{code}: {iso} {bytes.Length / 1024} KB, {n} sentences");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"{code}: FAILED {ex.Message}");
                failed++;
            }
        }
        Console.WriteLine($"Total downloaded: {total / 1024.0 / 1024.0:F1} MB; failed: {failed}");
        return failed == 0 ? 0 : 1;
    }
}
