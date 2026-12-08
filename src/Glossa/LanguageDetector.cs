using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace Glossa;

/// <summary>
/// Identifies the language of a text. Instances are immutable and thread-safe; the model is loaded once, on first use.
/// </summary>
public sealed class LanguageDetector
{
    /// <summary>The longest text that <see cref="Detect"/> looks at, in UTF-16 code units. The rest is ignored.</summary>
    public const int MaxDetectLength = 16384;

    private const int StateCount = 4;
    internal static float SwitchPenalty = 20f;
    internal static float WordMargin = 60f;

    private static readonly Lazy<LanguageDetector> s_default = new(() => new LanguageDetector(Model.Embedded, null));

    private readonly Model _model;
    private readonly bool[] _allowed;
    private readonly LanguageInfo[] _languages;

    /// <summary>A detector over all built-in languages.</summary>
    public static LanguageDetector Default => s_default.Value;

    /// <summary>
    /// Creates a detector restricted to the given candidate languages. Results never contain other languages.
    /// </summary>
    /// <param name="languageCodes">Tesseract language codes, for example "rus", "eng".</param>
    /// <exception cref="ArgumentException">A code is unknown, or the list is empty.</exception>
    public static LanguageDetector Create(IEnumerable<string> languageCodes)
    {
        ArgumentNullException.ThrowIfNull(languageCodes);
        return new LanguageDetector(Model.Embedded, languageCodes);
    }

    /// <summary>
    /// Creates a detector restricted to the given candidate languages. Results never contain other languages.
    /// </summary>
    /// <param name="languageCodes">Tesseract language codes, for example "rus", "eng".</param>
    /// <exception cref="ArgumentException">A code is unknown, or the list is empty.</exception>
    public static LanguageDetector Create(params string[] languageCodes)
    {
        ArgumentNullException.ThrowIfNull(languageCodes);
        return new LanguageDetector(Model.Embedded, languageCodes);
    }

    /// <summary>Looks up a built-in language by its Tesseract code (case-sensitive, for example "rus", "chi_sim").</summary>
    /// <param name="code">The Tesseract language code.</param>
    /// <param name="language">The language, or null when the code is unknown.</param>
    /// <returns>True when the code is known.</returns>
    public static bool TryGetLanguage(string code, [NotNullWhen(true)] out LanguageInfo? language)
    {
        ArgumentNullException.ThrowIfNull(code);
        var model = Model.Embedded;
        int id = model.FindCode(code);
        language = id < 0 ? null : model.Languages[id];
        return language != null;
    }

    internal LanguageDetector(Model model, IEnumerable<string>? codes)
    {
        _model = model;
        _allowed = new bool[model.Languages.Length];
        if (codes == null)
        {
            Array.Fill(_allowed, true);
        }
        else
        {
            int n = 0;
            foreach (string code in codes)
            {
                int id = code == null ? -1 : model.FindCode(code);
                if (id < 0) throw new ArgumentException("Unknown language code: " + code, nameof(codes));
                _allowed[id] = true;
                n++;
            }
            if (n == 0) throw new ArgumentException("The list of language codes is empty.", nameof(codes));
        }
        var list = new List<LanguageInfo>();
        for (int i = 0; i < _allowed.Length; i++)
            if (_allowed[i]) list.Add(model.Languages[i]);
        _languages = list.ToArray();
    }

    /// <summary>
    /// The scripts whose languages are scored: the script group with the most letters that has a language in this
    /// detector. Text in several scripts is therefore decided by the share of letters, the same rule as
    /// <see cref="DetectShares"/>; letters of the other scripts count against nobody (a mixed line is not scored
    /// by how well each language explains the foreign letters).
    /// </summary>
    private uint EligibleScripts(ReadOnlySpan<int> scriptCounts)
    {
        Span<int> byGroup = stackalloc int[ScriptTable.Count];
        byGroup.Clear();
        for (int s = 1; s < ScriptTable.Count; s++) byGroup[ScriptTable.GroupOf((byte)s)] += scriptCounts[s];
        while (true)
        {
            int best = 0;
            for (int g = 1; g < ScriptTable.Count; g++) if (byGroup[g] > byGroup[best]) best = g;
            if (byGroup[best] == 0) return 0;
            uint mask = 0;
            for (int s = 1; s < ScriptTable.Count; s++)
                if (ScriptTable.GroupOf((byte)s) == best) mask |= 1u << s;
            for (int i = 0; i < _allowed.Length; i++)
                if (_allowed[i] && (_model.ScriptMask[i] & mask) != 0) return mask;
            byGroup[best] = 0;
        }
    }

    internal LanguageInfo[] ModelLanguages() => _model.Languages;

    /// <summary>The languages this detector can return, in table order.</summary>
    public IReadOnlyList<LanguageInfo> Languages => _languages;

    /// <summary>
    /// Scores the candidate languages for a text. Candidates are the languages of the script that has most of the letters of the text (the rule of <see cref="DetectShares"/>).
    /// </summary>
    /// <param name="text">The text. Only the first <see cref="MaxDetectLength"/> characters are used.</param>
    /// <param name="maxResults">The largest number of results, at least 1.</param>
    /// <returns>
    /// Languages sorted by confidence, best first. The confidences sum to at most 1. The list is empty when the
    /// text has no letters of a known script or none of the detector's languages uses the script of the text.
    /// </returns>
    public IReadOnlyList<LanguageScore> Detect(ReadOnlySpan<char> text, int maxResults = 5)
    {
        if (maxResults < 1) throw new ArgumentOutOfRangeException(nameof(maxResults));
        if (text.Length > MaxDetectLength) text = text.Slice(0, MaxDetectLength);
        text = TextNormalizer.EnsureNfc(text, out _);

        int cap = TextNormalizer.Capacity(text.Length);
        char[]? rented = null;
        Span<char> buf = cap <= 512 ? stackalloc char[512] : (rented = ArrayPool<char>.Shared.Rent(cap));
        try
        {
            Span<int> scriptCounts = stackalloc int[ScriptTable.Count];
            scriptCounts.Clear();
            int n = TextNormalizer.Normalize(text, buf, scriptCounts, default, out _);
            if (n == 0) return Array.Empty<LanguageScore>();
            int letters = 0;
            for (int s = 1; s < ScriptTable.Count; s++) letters += scriptCounts[s];
            if (letters == 0) return Array.Empty<LanguageScore>();

            uint eligible = EligibleScripts(scriptCounts);

            Span<ushort> cand = stackalloc ushort[_allowed.Length];
            int cc = 0;
            for (int i = 0; i < _allowed.Length; i++)
                if (_allowed[i] && (_model.ScriptMask[i] & eligible) != 0) cand[cc++] = (ushort)i;
            if (cc == 0) return Array.Empty<LanguageScore>();
            cand = cand.Slice(0, cc);

            Span<float> scores = stackalloc float[cc];
            ScoreNormalized(buf.Slice(0, n), cand, scores);
            return TopResults(cand, scores, letters, maxResults);
        }
        finally
        {
            if (rented != null) ArrayPool<char>.Shared.Return(rented);
        }
    }

    /// <summary>Raw scores for tuning: candidate language ids, their scores and the letter count.</summary>
    internal bool TryScore(ReadOnlySpan<char> text, out ushort[] cand, out float[] scores, out int letters)
    {
        cand = Array.Empty<ushort>();
        scores = Array.Empty<float>();
        letters = 0;
        if (text.Length > MaxDetectLength) text = text.Slice(0, MaxDetectLength);
        text = TextNormalizer.EnsureNfc(text, out _);
        char[] buf = new char[TextNormalizer.Capacity(text.Length)];
        Span<int> scriptCounts = stackalloc int[ScriptTable.Count];
        int n = TextNormalizer.Normalize(text, buf, scriptCounts, default, out _);
        if (n == 0) return false;
        for (int s = 1; s < ScriptTable.Count; s++) letters += scriptCounts[s];
        if (letters == 0) return false;
        uint eligible = EligibleScripts(scriptCounts);
        var list = new List<ushort>();
        for (int i = 0; i < _allowed.Length; i++)
            if (_allowed[i] && (_model.ScriptMask[i] & eligible) != 0) list.Add((ushort)i);
        if (list.Count == 0) return false;
        cand = list.ToArray();
        scores = new float[cand.Length];
        ScoreNormalized(buf.AsSpan(0, n), cand, scores);
        return true;
    }

    /// <summary>Returns the best language, or null when there is none or its confidence is below the threshold.</summary>
    /// <param name="text">The text.</param>
    /// <param name="minConfidence">The smallest accepted confidence, from 0 to 1.</param>
    public LanguageScore? DetectBest(ReadOnlySpan<char> text, double minConfidence = 0.0)
    {
        var r = Detect(text, 1);
        if (r.Count == 0 || r[0].Confidence < minConfidence) return null;
        return r[0];
    }

    private IReadOnlyList<LanguageScore> TopResults(ReadOnlySpan<ushort> cand, ReadOnlySpan<float> scores, int letters, int maxResults)
    {
        int cc = cand.Length;
        float max = float.NegativeInfinity;
        for (int i = 0; i < cc; i++) if (scores[i] > max) max = scores[i];
        float temp = Temperature(letters);
        Span<float> p = cc <= 256 ? stackalloc float[cc] : new float[cc];
        float sum = 0;
        for (int i = 0; i < cc; i++)
        {
            float e = MathF.Exp((scores[i] - max) / temp);
            p[i] = e;
            sum += e;
        }
        int k = Math.Min(maxResults, cc);
        var result = new LanguageScore[k];
        for (int r = 0; r < k; r++)
        {
            int best = -1;
            float bp = -1f;
            for (int i = 0; i < cc; i++)
            {
                if (p[i] > bp) { bp = p[i]; best = i; }
            }
            result[r] = new LanguageScore(_model.Languages[cand[best]], bp / sum);
            p[best] = -2f;
        }
        return result;
    }

    private float Temperature(int letters) => Math.Max(0.05f, _model.T0 + _model.T1 * MathF.Log(1f + letters));

    /// <summary>
    /// Scores the normalized text for the given candidate languages (sum of weighted log probabilities).
    /// </summary>
    internal void ScoreNormalized(ReadOnlySpan<char> norm, ReadOnlySpan<ushort> cand, Span<float> scores)
    {
        scores.Clear();
        int region = GramBuffer.RegionSize(norm.Length);
        int need = GramBuffer.Orders * region;
        uint[]? rented = null;
        Span<uint> grams = need <= 1024 ? stackalloc uint[1024] : (rented = ArrayPool<uint>.Shared.Rent(need));
        try
        {
            Span<int> counts = stackalloc int[GramBuffer.Orders];
            GramBuffer.Fill(norm, grams, region, counts, _model.Cross);
            Span<uint> wordHashes = norm.Length <= 1024 ? stackalloc uint[norm.Length / 2 + 1] : new uint[norm.Length / 2 + 1];
            int wordCount = GramBuffer.WordHashes(norm, wordHashes);
            wordHashes = wordHashes.Slice(0, wordCount);

            int groups = _model.Groups.Length;
            Span<int> start = stackalloc int[groups + 1];
            start.Clear();
            for (int i = 0; i < cand.Length; i++) start[_model.GroupOf[cand[i]] + 1]++;
            for (int g = 0; g < groups; g++) start[g + 1] += start[g];
            Span<int> cursor = stackalloc int[groups];
            start.Slice(0, groups).CopyTo(cursor);
            Span<int> pos = cand.Length <= 256 ? stackalloc int[cand.Length] : new int[cand.Length];
            for (int i = 0; i < cand.Length; i++) pos[cursor[_model.GroupOf[cand[i]]]++] = i;

            for (int g = 0; g < groups; g++)
            {
                var members = pos.Slice(start[g], start[g + 1] - start[g]);
                if (members.Length == 0) continue;
                ScoreGroup(_model.Groups[g], cand, members, grams, region, counts, wordHashes, scores);
            }
        }
        finally
        {
            if (rented != null) ArrayPool<uint>.Shared.Return(rented);
        }
    }

    private void ScoreGroup(Model.Group grp, ReadOnlySpan<ushort> cand, ReadOnlySpan<int> members,
        ReadOnlySpan<uint> grams, int region, ReadOnlySpan<int> counts, ReadOnlySpan<uint> wordHashes, Span<float> scores)
    {
        int m = members.Length;
        Span<int> loc = m <= 256 ? stackalloc int[m] : new int[m];
        Span<int> sum = m <= 256 ? stackalloc int[m] : new int[m];
        Span<int> fnd = m <= 256 ? stackalloc int[m] : new int[m];
        for (int k = 0; k < m; k++) loc[k] = _model.LocalOf[cand[members[k]]];
        uint mask = (1u << grp.BucketBits) - 1;
        int stride = grp.RowStride;
        ReadOnlySpan<byte> table = grp.Table;
        float[] prm = grp.Params;
        bool nibble = grp.ValueBits == 4;

        bool simd = grp.Simd && m >= 12;
        Span<int> vsum = simd ? stackalloc int[stride * 2] : default;
        Span<int> vfnd = simd ? stackalloc int[stride * 2] : default;

        for (int o = 0; o < GramBuffer.Orders; o++)
        {
            int cnt = counts[o];
            if (cnt == 0) continue;
            sum.Clear();
            fnd.Clear();
            ReadOnlySpan<uint> hs = grams.Slice(o * region, cnt);
            if (simd)
            {
                vsum.Clear();
                vfnd.Clear();
                SimdScorer.Accumulate(table, stride, mask, hs, vsum, vfnd);
                for (int k = 0; k < m; k++)
                {
                    sum[k] = vsum[loc[k]];
                    fnd[k] = vfnd[loc[k]];
                }
            }
            else if (nibble)
            {
                foreach (uint h in hs)
                {
                    ReadOnlySpan<byte> row = table.Slice((int)(h & mask) * stride, stride);
                    for (int k = 0; k < m; k++)
                    {
                        int j = loc[k];
                        int v = (row[j >> 1] >> ((j & 1) << 2)) & 15;
                        sum[k] += v;
                        fnd[k] += (v + 15) >> 4;
                    }
                }
            }
            else
            {
                foreach (uint h in hs)
                {
                    ReadOnlySpan<byte> row = table.Slice((int)(h & mask) * stride, stride);
                    for (int k = 0; k < m; k++)
                    {
                        int v = row[loc[k]];
                        sum[k] += v;
                        fnd[k] += (v + 255) >> 8;
                    }
                }
            }
            for (int k = 0; k < m; k++)
            {
                int p = (loc[k] * GramBuffer.Orders + o) * 3;
                scores[members[k]] += prm[p] * fnd[k] + prm[p + 1] * sum[k] + prm[p + 2] * (cnt - fnd[k]);
            }
        }

        if (grp.WordSlots != null && wordHashes.Length > 0)
        {
            // Words only matter for languages that are close to the best one by the n-gram score; the others get the
            // all-words-unseen value, which is the lowest word score they could have had.
            int vb = _model.WordValueBits;
            float best = float.NegativeInfinity;
            for (int k = 0; k < m; k++) if (scores[members[k]] > best) best = scores[members[k]];
            float limit = best - WordMargin;
            for (int k = 0; k < m; k++)
            {
                int j = loc[k];
                int fsum = 0, ffound = 0;
                if (scores[members[k]] >= limit)
                {
                    int size = grp.WordSize[j];
                    int off = grp.WordOffset[j];
                    foreach (uint h in wordHashes)
                    {
                        int v = GramBuffer.WordLookup(grp.WordSlots, off, size, h, vb);
                        if (v != 0) { fsum += v; ffound++; }
                    }
                }
                scores[members[k]] += grp.WordParams[j * 3] * ffound + grp.WordParams[j * 3 + 1] * fsum + grp.WordParams[j * 3 + 2] * (wordHashes.Length - ffound);
            }
        }
    }

    // ---- mixed text ----

    private struct Piece
    {
        public int Start, End;        // original text range (End exclusive); filled when pieces are laid out
        public ushort Lang;
        public float Conf;
        public int Letters;
        public int FirstWord, LastWord;
    }

    /// <summary>
    /// Splits mixed text into runs of one language. Runs are found by script first, then by a dynamic programming
    /// pass over the words of each script run that prefers staying in one language. The spans cover the whole input
    /// without gaps or overlaps; spaces and punctuation belong to the span of the word before them.
    /// </summary>
    /// <param name="text">The text. It is used as is (no Unicode normalization), so the indices refer to it.</param>
    /// <returns>The spans in text order. Empty when the text has no letters.</returns>
    public IReadOnlyList<LanguageSpan> DetectSpans(ReadOnlySpan<char> text)
    {
        var pieces = SplitPieces(text, out _);
        if (pieces.Count == 0) return Array.Empty<LanguageSpan>();
        var result = new LanguageSpan[pieces.Count];
        for (int i = 0; i < pieces.Count; i++)
        {
            var p = pieces[i];
            result[i] = new LanguageSpan(p.Start, p.End - p.Start, _model.Languages[p.Lang], p.Conf);
        }
        return result;
    }

    /// <summary>
    /// Returns the share of letters per language, found with <see cref="DetectSpans"/>. The shares sum to 1; the
    /// list is sorted by share, largest first, and empty when the text has no letters.
    /// </summary>
    /// <param name="text">The text.</param>
    public IReadOnlyList<LanguageShare> DetectShares(ReadOnlySpan<char> text)
    {
        var pieces = SplitPieces(text, out _);
        if (pieces.Count == 0) return Array.Empty<LanguageShare>();
        var letters = new Dictionary<ushort, int>();
        long total = 0;
        foreach (var p in pieces)
        {
            letters.TryGetValue(p.Lang, out int c);
            letters[p.Lang] = c + p.Letters;
            total += p.Letters;
        }
        var list = new List<LanguageShare>(letters.Count);
        foreach (var kv in letters)
            list.Add(new LanguageShare(_model.Languages[kv.Key], total == 0 ? 0 : (double)kv.Value / total));
        list.Sort((a, b) =>
        {
            int c = b.Share.CompareTo(a.Share);
            return c != 0 ? c : string.CompareOrdinal(a.Language.Code, b.Language.Code);
        });
        return list;
    }

    private List<Piece> SplitPieces(ReadOnlySpan<char> text, out int wordTotal)
    {
        wordTotal = 0;
        var pieces = new List<Piece>();
        if (text.IsEmpty) return pieces;
        int cap = TextNormalizer.Capacity(text.Length);
        char[] norm = new char[cap];
        var words = new WordInfo[text.Length / 2 + 2];
        int n = TextNormalizer.Normalize(text, norm, default, words, out int wc);
        if (n == 0 || wc == 0) return pieces;
        wordTotal = wc;

        int w = 0;
        while (w < wc)
        {
            // A run: words of the same script group; words of unknown script stay in the current run.
            byte grp = words[w].Script;
            int e = w + 1;
            while (e < wc && (words[e].Script == grp || words[e].Script == ScriptTable.None || grp == ScriptTable.None))
            {
                if (grp == ScriptTable.None) grp = words[e].Script;
                e++;
            }
            AnalyzeRun(norm, words, w, e - 1, grp, pieces);
            w = e;
        }

        // Layout: the first span starts at 0, a span ends where the next one starts, the last ends at the text end.
        for (int i = 0; i < pieces.Count; i++)
        {
            var p = pieces[i];
            p.Start = i == 0 ? 0 : words[p.FirstWord].OrigStart;
            p.End = i + 1 < pieces.Count ? words[pieces[i + 1].FirstWord].OrigStart : text.Length;
            pieces[i] = p;
        }
        // Merge neighbours of the same language.
        for (int i = pieces.Count - 1; i > 0; i--)
        {
            if (pieces[i].Lang != pieces[i - 1].Lang) continue;
            var a = pieces[i - 1];
            var b = pieces[i];
            int la = a.Letters, lb = b.Letters;
            a.End = b.End;
            a.LastWord = b.LastWord;
            a.Letters = la + lb;
            a.Conf = la + lb == 0 ? a.Conf : (a.Conf * la + b.Conf * lb) / (la + lb);
            pieces[i - 1] = a;
            pieces.RemoveAt(i);
        }
        return pieces;
    }

    private void AnalyzeRun(char[] norm, WordInfo[] words, int first, int last, byte scriptGroup, List<Piece> pieces)
    {
        // Languages that use a script of this group.
        uint mask = 0;
        for (int s = 1; s < ScriptTable.Count; s++)
            if (ScriptTable.GroupOf((byte)s) == scriptGroup) mask |= 1u << s;
        var cands = new List<ushort>();
        for (int i = 0; i < _allowed.Length; i++)
            if (_allowed[i] && (_model.ScriptMask[i] & mask) != 0) cands.Add((ushort)i);
        if (cands.Count == 0)
        {
            // No language of this detector uses the script: attach the run to the previous piece if there is one.
            if (pieces.Count > 0)
            {
                var p = pieces[^1];
                p.LastWord = last;
                p.Letters += RunLetters(words, first, last);
                pieces[^1] = p;
            }
            return;
        }
        ushort[] cand = cands.ToArray();

        // Whole-run scores, to pick the states of the dynamic programming pass.
        float[] runScores = new float[cand.Length];
        ReadOnlySpan<char> runText = SliceWords(norm, words, first, last);
        ScoreNormalized(runText, cand, runScores);
        int[] order = TopIndices(runScores, Math.Min(StateCount, cand.Length));
        int[] stateWord = new int[last - first + 1];

        if (order.Length == 1 || last == first)
        {
            AddPiece(norm, words, first, last, cand, runScores, order[0], pieces);
            return;
        }

        int S = order.Length;
        ushort[] stateCand = new ushort[S];
        for (int s = 0; s < S; s++) stateCand[s] = cand[order[s]];
        int W = last - first + 1;
        var emit = new float[W * S];
        var tmp = new float[S];
        for (int i = 0; i < W; i++)
        {
            ScoreNormalized(SliceWords(norm, words, first + i, first + i), stateCand, tmp);
            float mx = float.NegativeInfinity;
            for (int s = 0; s < S; s++) if (tmp[s] > mx) mx = tmp[s];
            for (int s = 0; s < S; s++) emit[i * S + s] = tmp[s] - mx;
        }
        // Viterbi with a constant switch penalty.
        var dp = new float[W * S];
        var back = new int[W * S];
        for (int s = 0; s < S; s++) dp[s] = emit[s] + (s == 0 ? 0f : -0.01f);
        for (int i = 1; i < W; i++)
        {
            int bestPrev = 0;
            for (int s = 1; s < S; s++) if (dp[(i - 1) * S + s] > dp[(i - 1) * S + bestPrev]) bestPrev = s;
            for (int s = 0; s < S; s++)
            {
                float stay = dp[(i - 1) * S + s];
                float sw = dp[(i - 1) * S + bestPrev] - SwitchPenalty;
                if (stay >= sw) { dp[i * S + s] = stay + emit[i * S + s]; back[i * S + s] = s; }
                else { dp[i * S + s] = sw + emit[i * S + s]; back[i * S + s] = bestPrev; }
            }
        }
        int cur = 0;
        for (int s = 1; s < S; s++) if (dp[(W - 1) * S + s] > dp[(W - 1) * S + cur]) cur = s;
        for (int i = W - 1; i >= 0; i--)
        {
            stateWord[i] = cur;
            cur = back[i * S + cur];
        }
        int a = 0;
        while (a < W)
        {
            int b = a;
            while (b + 1 < W && stateWord[b + 1] == stateWord[a]) b++;
            int lang = cand[order[stateWord[a]]];
            // Confidence of the language over the whole group of candidates for this stretch of words.
            var sc = new float[cand.Length];
            ScoreNormalized(SliceWords(norm, words, first + a, first + b), cand, sc);
            int idx = Array.IndexOf(cand, (ushort)lang);
            pieces.Add(new Piece
            {
                Lang = (ushort)lang,
                Conf = ConfidenceOf(sc, idx, RunLetters(words, first + a, first + b)),
                Letters = RunLetters(words, first + a, first + b),
                FirstWord = first + a,
                LastWord = first + b,
            });
            a = b + 1;
        }
    }

    private void AddPiece(char[] norm, WordInfo[] words, int first, int last, ushort[] cand, float[] scores, int best, List<Piece> pieces)
    {
        int letters = RunLetters(words, first, last);
        pieces.Add(new Piece
        {
            Lang = cand[best],
            Conf = ConfidenceOf(scores, best, letters),
            Letters = letters,
            FirstWord = first,
            LastWord = last,
        });
    }

    private float ConfidenceOf(float[] scores, int idx, int letters)
    {
        float max = float.NegativeInfinity;
        foreach (float s in scores) if (s > max) max = s;
        float temp = Temperature(letters);
        float sum = 0, mine = 0;
        for (int i = 0; i < scores.Length; i++)
        {
            float e = MathF.Exp((scores[i] - max) / temp);
            sum += e;
            if (i == idx) mine = e;
        }
        return mine / sum;
    }

    private static int RunLetters(WordInfo[] words, int first, int last)
    {
        int n = 0;
        for (int i = first; i <= last; i++) n += words[i].NormLength;
        return n;
    }

    private static ReadOnlySpan<char> SliceWords(char[] norm, WordInfo[] words, int first, int last)
    {
        int s = words[first].NormStart - 1;
        int e = words[last].NormStart + words[last].NormLength + 1;
        return new ReadOnlySpan<char>(norm, s, e - s);
    }

    private static int[] TopIndices(float[] scores, int k)
    {
        var idx = new int[k];
        var used = new bool[scores.Length];
        for (int r = 0; r < k; r++)
        {
            int best = -1;
            for (int i = 0; i < scores.Length; i++)
                if (!used[i] && (best < 0 || scores[i] > scores[best])) best = i;
            idx[r] = best;
            used[best] = true;
        }
        return idx;
    }
}
