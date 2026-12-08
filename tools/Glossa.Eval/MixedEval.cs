using System;
using System.Collections.Generic;
using System.Linq;

namespace Glossa.Eval;

internal sealed class MixedResult
{
    public int Lines;
    public double BoundaryHit, ExtraSpans, CharAccuracy, ShareError, TopRight;
}

internal static class MixedEval
{
    public static MixedResult Run(EvalData data, LanguageDetector det, string langA, string langB, int count, bool useTest, string? fixedA = null)
    {
        var src = useTest ? data.Test : data.Validation;
        var winA = EvalData.Windows(src[langA], 60, 400).Where(s => s.Split(' ').Length >= 5).ToList();
        var winB = EvalData.Windows(src[langB], 60, 400).Where(s => s.Split(' ').Length >= 5).ToList();
        ulong st = 12345;
        int Next(int n) { st = st * 6364136223846793005UL + 1442695040888963407UL; return (int)((st >> 33) % (ulong)n); }

        int lines = 0, hit = 0, boundaries = 0, extra = 0, charOk = 0, charTotal = 0, topRight = 0;
        double shareErr = 0;
        for (int i = 0; i < count && winA.Count > 0 && winB.Count > 0; i++)
        {
            int segs = 2 + Next(2);
            bool startA = Next(2) == 0;
            var sb = new System.Text.StringBuilder();
            var bounds = new List<int>();
            var labels = new List<string>();
            var truth = new List<(int Start, int End, string Lang)>();
            for (int k = 0; k < segs; k++)
            {
                bool useA = (k % 2 == 0) == startA;
                string seg = useA ? winA[Next(winA.Count)] : winB[Next(winB.Count)];
                // Use a random number of words (5 to 12), as long as the segment has them.
                var words = seg.Split(' ');
                int take = Math.Min(words.Length, 5 + Next(8));
                seg = string.Join(' ', words.Take(take));
                if (sb.Length > 0) sb.Append(' ');
                int start = sb.Length;
                sb.Append(seg);
                truth.Add((start, sb.Length, useA ? langA : langB));
            }
            string text = sb.ToString();
            lines++;
            var spans = det.DetectSpans(text);
            // Boundaries.
            for (int k = 1; k < truth.Count; k++)
            {
                boundaries++;
                if (spans.Any(s => Math.Abs(s.Start - truth[k].Start) <= 1)) hit++;
            }
            extra += spans.Count - truth.Count;
            // Per letter.
            double trueA = 0, trueTotal = 0, predA = 0, predTotal = 0;
            foreach (var t in truth)
            {
                for (int p = t.Start; p < t.End; p++)
                {
                    if (!char.IsLetter(text[p])) continue;
                    var sp = spans.FirstOrDefault(s => p >= s.Start && p < s.Start + s.Length);
                    if (sp.Language == null) continue;
                    charTotal++;
                    if (sp.Language.Code == t.Lang) charOk++;
                    trueTotal++;
                    if (t.Lang == langA) trueA++;
                    predTotal++;
                    if (sp.Language.Code == langA) predA++;
                }
            }
            if (trueTotal > 0) shareErr += Math.Abs(trueA / trueTotal - predA / Math.Max(1, predTotal));
            string topTruth = truth.GroupBy(t => t.Lang).OrderByDescending(g => g.Sum(t => text.Substring(t.Start, t.End - t.Start).Count(char.IsLetter))).First().Key;
            var best = det.DetectBest(text);
            if (best != null && best.Value.Language.Code == topTruth) topRight++;
        }
        return new MixedResult
        {
            Lines = lines,
            BoundaryHit = boundaries == 0 ? 0 : (double)hit / boundaries,
            ExtraSpans = lines == 0 ? 0 : (double)extra / lines,
            CharAccuracy = charTotal == 0 ? 0 : (double)charOk / charTotal,
            ShareError = lines == 0 ? 0 : shareErr / lines,
            TopRight = lines == 0 ? 0 : (double)topRight / lines,
        };
    }
}

internal static class SpanTuning
{
    public static void Run(EvalData data)
    {
        foreach (float penalty in new[] { 3f, 6f, 10f, 15f, 20f, 30f })
        {
            LanguageDetector.SwitchPenalty = penalty;
            Console.WriteLine($"penalty {penalty}");
            foreach (var (a, b, set) in new[] { ("rus", "eng", new[] { "rus", "eng" }), ("rus", "eng", Array.Empty<string>()), ("eng", "deu", new[] { "eng", "deu" }), ("eng", "deu", Array.Empty<string>()), ("eng", "fra", new[] { "eng", "fra", "deu", "spa" }) })
            {
                var det = set.Length == 0 ? LanguageDetector.Default : LanguageDetector.Create(set);
                var r = MixedEval.Run(data, det, a, b, 200, useTest: false);
                Console.WriteLine($"  {a}+{b} [{string.Join("/", set)}] boundary={r.BoundaryHit:P0} extra={r.ExtraSpans:F2} char={r.CharAccuracy:P1} share={r.ShareError:P1} top={r.TopRight:P0}");
            }
        }
    }
}
