using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace Glossa.Train;

/// <summary>Downloads the first part of each langdata_lstm training text with an HTTP Range request.</summary>
internal static class Fetch
{
    public const string Commit = "07930fd9f246622c26eb5de794d9212ceac432d3";
    public const int MaxBytes = 3 * 1024 * 1024;

    public static async Task<int> RunAsync(string dataDir, IReadOnlyList<string> codes)
    {
        string rawDir = Path.Combine(dataDir, "raw");
        Directory.CreateDirectory(rawDir);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("glossa-fetch/0.1");
        int failed = 0;
        using var gate = new SemaphoreSlim(6);
        var tasks = new List<Task>();
        foreach (string code in codes)
        {
            tasks.Add(Task.Run(async () =>
            {
                await gate.WaitAsync();
                try
                {
                    string target = Path.Combine(rawDir, code + ".txt");
                    if (File.Exists(target)) return;
                    string url = $"https://raw.githubusercontent.com/tesseract-ocr/langdata_lstm/{Commit}/{code}/{code}.training_text";
                    for (int attempt = 1; ; attempt++)
                    {
                        try
                        {
                            using var req = new HttpRequestMessage(HttpMethod.Get, url);
                            req.Headers.Range = new RangeHeaderValue(0, MaxBytes - 1);
                            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
                            resp.EnsureSuccessStatusCode();
                            using var ms = new MemoryStream();
                            await using (var s = await resp.Content.ReadAsStreamAsync())
                                await s.CopyToAsync(ms);
                            byte[] data = ms.ToArray();
                            int len = data.Length;
                            // Cut at the last newline, unless the whole file came back and it has no trailing partial line.
                            bool partial = resp.StatusCode == System.Net.HttpStatusCode.PartialContent && len >= MaxBytes;
                            if (partial)
                            {
                                int nl = Array.LastIndexOf(data, (byte)'\n');
                                if (nl >= 0) len = nl + 1;
                            }
                            // Skip a UTF-8 BOM if present.
                            int start = (len >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) ? 3 : 0;
                            await File.WriteAllBytesAsync(target + ".tmp", data.AsMemory(start, len - start).ToArray());
                            File.Move(target + ".tmp", target, true);
                            Console.WriteLine($"{code}: {len - start} bytes");
                            return;
                        }
                        catch (Exception ex) when (attempt < 4)
                        {
                            Console.Error.WriteLine($"{code}: attempt {attempt} failed: {ex.Message}");
                            await Task.Delay(1500 * attempt);
                        }
                        catch (Exception ex)
                        {
                            Console.Error.WriteLine($"{code}: FAILED: {ex.Message}");
                            Interlocked.Increment(ref failed);
                            return;
                        }
                    }
                }
                finally { gate.Release(); }
            }));
        }
        await Task.WhenAll(tasks);
        return failed == 0 ? 0 : 1;
    }
}
