using System;

namespace Glossa;

/// <summary>
/// Character n-grams (orders 1 to 5) of a normalized text. N-grams never cross a word: a gram may include the
/// space before and after one word as a boundary marker, but never letters of two words.
/// </summary>
internal static class GramBuffer
{
    /// <summary>Number of n-gram orders.</summary>
    public const int Orders = 5;

    /// <summary>Capacity of one order region for a normalized text of the given length.</summary>
    public static int RegionSize(int normLength) => normLength + 1;

    /// <summary>
    /// Hash of an n-gram: FNV-1a over the UTF-16 code units, then the order is folded in with one more FNV step
    /// and a murmur3 finalizer mixes the bits (the low bits select the table bucket).
    /// </summary>
    public static uint Finish(uint fnv, int order)
    {
        uint h = (fnv ^ (uint)order) * 16777619u;
        h ^= h >> 16;
        h *= 0x85EBCA6Bu;
        h ^= h >> 13;
        h *= 0xC2B2AE35u;
        h ^= h >> 16;
        return h;
    }

    /// <summary>Hash of a given n-gram string.</summary>
    public static uint HashOf(ReadOnlySpan<char> gram)
    {
        uint h = 2166136261u;
        foreach (char c in gram) h = (h ^ c) * 16777619u;
        return Finish(h, gram.Length);
    }

    /// <summary>
    /// Fills <paramref name="dest"/> with the hashes, order by order: order n (1-based) starts at (n - 1) * region.
    /// </summary>
    /// <param name="norm">Normalized text, for example " word1 word2 ".</param>
    /// <param name="dest">Length at least <see cref="Orders"/> * region.</param>
    /// <param name="region">The size of one order region, from <see cref="RegionSize"/>.</param>
    /// <param name="counts">Receives the number of grams per order (length <see cref="Orders"/>).</param>
    public static void Fill(ReadOnlySpan<char> norm, Span<uint> dest, int region, Span<int> counts)
    {
        counts.Clear();
        int len = norm.Length;
        int i = 0;
        while (i < len)
        {
            if (norm[i] != ' ') { i++; continue; }
            // norm[i] is the space before a word; find the closing space.
            int j = i + 1;
            while (j < len && norm[j] != ' ') j++;
            if (j >= len) break; // no closing space: no word
            if (j == i + 1) { i = j; continue; }
            // Padded word is norm[i..j] inclusive.
            for (int p = i; p <= j; p++)
            {
                uint h = 2166136261u;
                int maxN = Math.Min(Orders, j - p + 1);
                for (int n = 1; n <= maxN; n++)
                {
                    h = (h ^ norm[p + n - 1]) * 16777619u;
                    if (n == 1 && p == i) continue;      // no unigram for the space
                    if (n == 1 && p == j) continue;
                    dest[(n - 1) * region + counts[n - 1]++] = Finish(h, n);
                }
            }
            i = j; // the closing space opens the next word
        }
    }
}
