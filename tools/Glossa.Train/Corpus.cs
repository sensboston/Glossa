using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Glossa.Train;

/// <summary>Reads the raw corpora, splits them and cuts test samples.</summary>
internal static class Corpus
{
    public const ulong Seed = 0x676C6F737361UL; // "glossa"

    /// <summary>The lines of one language, shuffled with a fixed seed.</summary>
    public static List<string> LoadShuffled(string dataDir, string code)
    {
        string path = Path.Combine(dataDir, "raw", code + ".txt");
        var lines = new List<string>();
        foreach (string l in File.ReadLines(path, Encoding.UTF8))
        {
            string t = l.Replace('\uFFFD', ' ').Trim();
            if (t.Length > 0) lines.Add(t);
        }
        ulong state = Seed ^ Fnv64(code);
        for (int i = lines.Count - 1; i > 0; i--)
        {
            int j = (int)(Next(ref state) % (ulong)(i + 1));
            (lines[i], lines[j]) = (lines[j], lines[i]);
        }
        return lines;
    }

    /// <summary>
    /// Per-language cleaning. The Modern Greek training text contains many polytonic (Ancient Greek) words, which
    /// would make it indistinguishable from the Ancient Greek text; words with polytonic letters are dropped.
    /// </summary>
    private static string Clean(string code, string line)
    {
        if (code != "ell") return line;
        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', Array.FindAll(words, w => !HasPolytonic(w)));
    }

    private static bool HasPolytonic(string w)
    {
        foreach (char c in w)
            if (c >= 'ἀ' && c <= '῿') return true;
        return false;
    }

    /// <summary>
    /// Sentences of the Leipzig corpus of a language (id column removed), shuffled with a fixed seed, or null.
    /// Serbian in Latin script is made from the Cyrillic corpus by transliteration.
    /// </summary>
    public static List<string>? LoadLeipzig(string dataDir, string code)
    {
        string src = code == "srp_latn" ? "srp" : code;
        string path = Path.Combine(dataDir, "leipzig", src + ".txt");
        if (!File.Exists(path)) return null;
        var lines = new List<string>();
        foreach (string l in File.ReadLines(path, Encoding.UTF8))
        {
            int tab = l.IndexOf('\t');
            string t = (tab >= 0 ? l.Substring(tab + 1) : l).Trim();
            if (code == "srp_latn") t = SerbianToLatin(t);
            if (t.Length > 0) lines.Add(t);
        }
        ulong state = Seed ^ Fnv64(code) ^ 0x1234567UL;
        for (int i = lines.Count - 1; i > 0; i--)
        {
            int j = (int)(Next(ref state) % (ulong)(i + 1));
            (lines[i], lines[j]) = (lines[j], lines[i]);
        }
        return lines;
    }

    private const string CyrUpper = "АБВГДЂЕЖЗИЈКЛЉМНЊОПРСТЋУФХЦЧЏШ";
    private static readonly string[] LatUpper = { "A", "B", "V", "G", "D", "Đ", "E", "Ž", "Z", "I", "J", "K", "L", "Lj", "M", "N", "Nj", "O", "P", "R", "S", "T", "Ć", "U", "F", "H", "C", "Č", "Dž", "Š" };

    /// <summary>Serbian Cyrillic to Latin (the two alphabets map letter by letter).</summary>
    public static string SerbianToLatin(string s)
    {
        var sb = new StringBuilder(s.Length + 8);
        foreach (char c in s)
        {
            int u = CyrUpper.IndexOf(c);
            if (u >= 0) { sb.Append(LatUpper[u]); continue; }
            int l = CyrUpper.ToLowerInvariant().IndexOf(c);
            if (l >= 0) { sb.Append(LatUpper[l].ToLowerInvariant()); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Splits shuffled lines: first 80% fit, next 10% validation, last 10% test.</summary>
    public static (List<string> Fit, List<string> Validation, List<string> Test) Split(List<string> lines)
    {
        int n = lines.Count;
        int fit = (int)(n * 0.8);
        int val = (int)(n * 0.9);
        if (n >= 3 && fit == val) val = Math.Min(n - 1, fit + 1);
        return (lines.GetRange(0, fit), lines.GetRange(fit, val - fit), lines.GetRange(val, n - val));
    }

    /// <summary>
    /// Cuts non-overlapping windows of about <paramref name="length"/> characters at word boundaries from the lines
    /// joined in order. A window never exceeds the length unless one word is longer (then it is cut hard).
    /// </summary>
    public static List<string> Windows(IReadOnlyList<string> lines, int length, int max)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        foreach (string line in lines)
        {
            foreach (string tok0 in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string tok = tok0;
                while (tok.Length > 0)
                {
                    if (sb.Length + (sb.Length == 0 ? 0 : 1) + tok.Length <= length)
                    {
                        if (sb.Length > 0) sb.Append(' ');
                        sb.Append(tok);
                        tok = "";
                    }
                    else if (sb.Length > 0)
                    {
                        result.Add(sb.ToString());
                        sb.Clear();
                        if (result.Count >= max) return result;
                    }
                    else
                    {
                        // One word longer than the window: cut hard (not inside a surrogate pair).
                        int cut = length;
                        if (cut < tok.Length && char.IsLowSurrogate(tok[cut])) cut--;
                        result.Add(tok.Substring(0, cut));
                        tok = tok.Substring(cut);
                        if (result.Count >= max) return result;
                    }
                }
            }
        }
        if (sb.Length >= length / 2 && result.Count < max) result.Add(sb.ToString());
        return result;
    }

    private static ulong Fnv64(string s)
    {
        ulong h = 14695981039346656037UL;
        foreach (char c in s) h = (h ^ c) * 1099511628211UL;
        return h;
    }

    private static ulong Next(ref ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        ulong z = x;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
