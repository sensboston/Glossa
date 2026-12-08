using System;
using System.Globalization;
using System.Text;

namespace Glossa;

/// <summary>Information about one word found by <see cref="TextNormalizer"/>.</summary>
internal struct WordInfo
{
    /// <summary>Start of the word in the original text.</summary>
    public int OrigStart;
    /// <summary>End (exclusive) of the word in the original text.</summary>
    public int OrigEnd;
    /// <summary>Start of the word in the normalized buffer (the padding space before it is at NormStart - 1).</summary>
    public int NormStart;
    /// <summary>Number of letters in the normalized word.</summary>
    public int NormLength;
    /// <summary>Dominant script group of the word.</summary>
    public byte Script;
}

/// <summary>
/// Normalizes text for scoring: NFC (when needed), invariant lower case, only letters and combining marks are kept,
/// everything else becomes a single space. The output looks like " word1 word2 ".
/// </summary>
internal static class TextNormalizer
{
    /// <summary>Returns the text in NFC form. Returns the input when it is already normalized or cannot be normalized.</summary>
    public static ReadOnlySpan<char> EnsureNfc(ReadOnlySpan<char> text, out string? owned)
    {
        owned = null;
        bool ascii = true;
        foreach (char c in text)
        {
            if (c >= 0x80) { ascii = false; break; }
        }
        if (ascii) return text;
        try
        {
#if NET10_0_OR_GREATER
            if (text.IsNormalized(NormalizationForm.FormC)) return text;
            owned = text.ToString().Normalize(NormalizationForm.FormC);
#else
            string s = text.ToString();
            if (s.IsNormalized(NormalizationForm.FormC)) return text;
            owned = s.Normalize(NormalizationForm.FormC);
#endif
            return owned;
        }
        catch (PlatformNotSupportedException) { return text; }
        catch (ArgumentException) { return text; }
    }

    /// <summary>The largest buffer needed for a text of the given length.</summary>
    public static int Capacity(int textLength) => textLength + 2;

    /// <summary>
    /// Normalizes <paramref name="text"/> into <paramref name="dest"/> (length at least <see cref="Capacity"/>).
    /// </summary>
    /// <param name="text">Input text (already NFC if wanted).</param>
    /// <param name="dest">Output buffer.</param>
    /// <param name="scriptCounts">Optional, length <see cref="ScriptTable.Count"/>: letters per script are added here.</param>
    /// <param name="words">Optional output for word details.</param>
    /// <param name="wordCount">Number of entries written to <paramref name="words"/>.</param>
    /// <returns>Length of the normalized text (0 when there are no letters).</returns>
    public static int Normalize(ReadOnlySpan<char> text, Span<char> dest, Span<int> scriptCounts, Span<WordInfo> words, out int wordCount)
    {
        int n = 0;
        wordCount = 0;
        bool inWord = false;
        bool wantWords = !words.IsEmpty;
        int wordStartOrig = 0, wordStartNorm = 0, letters = 0;
        Span<int> wordScripts = wantWords ? stackalloc int[ScriptTable.Count] : default;
        dest[n++] = ' ';

        int i = 0;
        while (i <= text.Length)
        {
            bool keep = false;
            char outc = ' ';
            char outc2 = '\0';
            int consumed = 1;
            byte script = ScriptTable.None;
            if (i < text.Length)
            {
                char c = text[i];
                if (c < 0x80)
                {
                    if ((uint)((c | 0x20) - 'a') <= 'z' - 'a')
                    {
                        keep = true;
                        outc = (char)(c | 0x20);
                        script = ScriptTable.Latn;
                    }
                }
                else if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    int cp = char.ConvertToUtf32(c, text[i + 1]);
                    var cat = CharUnicodeInfo.GetUnicodeCategory(cp);
                    if (IsLetterOrMark(cat))
                    {
                        keep = true;
                        outc = c;
                        outc2 = text[i + 1];
                        script = ScriptTable.OfCodePoint(cp);
                    }
                    consumed = 2;
                }
                else
                {
                    var cat = CharUnicodeInfo.GetUnicodeCategory(c);
                    if (IsLetterOrMark(cat))
                    {
                        keep = true;
                        outc = Fold(c);
                        script = ScriptTable.Of(c);
                    }
                }
            }

            if (keep)
            {
                bool isMark = false;
                if (outc2 == '\0') isMark = IsMark(outc);
                if (!inWord)
                {
                    if (isMark)
                    {
                        // A mark with no base letter: drop it.
                        i += consumed;
                        continue;
                    }
                    inWord = true;
                    wordStartOrig = i;
                    wordStartNorm = n;
                    letters = 0;
                    if (wantWords) wordScripts.Clear();
                }
                dest[n++] = outc;
                if (outc2 != '\0') dest[n++] = outc2;
                if (!isMark) letters++;
                if (script != ScriptTable.None)
                {
                    if (!scriptCounts.IsEmpty) scriptCounts[script]++;
                    if (wantWords) wordScripts[ScriptTable.GroupOf(script)]++;
                }
                i += consumed;
            }
            else
            {
                if (inWord)
                {
                    inWord = false;
                    dest[n++] = ' ';
                    if (wantWords && wordCount < words.Length)
                    {
                        byte best = ScriptTable.None;
                        int bestCount = 0;
                        for (int s = 1; s < ScriptTable.Count; s++)
                        {
                            if (wordScripts[s] > bestCount) { bestCount = wordScripts[s]; best = (byte)s; }
                        }
                        words[wordCount++] = new WordInfo
                        {
                            OrigStart = wordStartOrig,
                            OrigEnd = i,
                            NormStart = wordStartNorm,
                            NormLength = n - 1 - wordStartNorm,
                            Script = best,
                        };
                    }
                }
                i += consumed;
            }
        }
        return n == 1 ? 0 : n;
    }

    private static bool IsLetterOrMark(UnicodeCategory cat) =>
        cat is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
            or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter
            or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;

    private static bool IsMark(char c)
    {
        var cat = CharUnicodeInfo.GetUnicodeCategory(c);
        return cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
    }

    /// <summary>Lower case plus a few folds that matter for OCR of old texts.</summary>
    private static char Fold(char c)
    {
        if (c == '\u017F') return 's'; // long s
        if (c == '\u03C2') return '\u03C3'; // final sigma
        return char.ToLowerInvariant(c);
    }
}
