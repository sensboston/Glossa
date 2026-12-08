using System;

namespace Glossa;

/// <summary>
/// Character n-grams (orders 1 to 5) of a normalized text. N-grams never cross a word: a gram may include the
/// space before and after one word as a boundary marker, but never letters of two words.
/// </summary>
internal static class GramBuffer
{
    /// <summary>Number of word-internal orders (1 to 5).</summary>
    public const int WordOrders = 5;

    /// <summary>
    /// Number of gram slots: five word-internal orders, then three cross-word slots (3 to 5 characters with a space
    /// between two words).
    /// </summary>
    public const int Orders = 8;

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
    /// <param name="cross">Also produce the cross-word grams (slots 5 to 7).</param>
    /// <param name="counts">Receives the number of grams per order (length <see cref="Orders"/>).</param>
    public static void Fill(ReadOnlySpan<char> norm, Span<uint> dest, int region, Span<int> counts, bool cross = false)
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
                int maxN = Math.Min(WordOrders, j - p + 1);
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
        if (cross) FillCross(norm, dest, region, counts);
    }

    // Windows of 3 to 5 characters that contain a space between two letters (so they touch two words).
    private static void FillCross(ReadOnlySpan<char> norm, Span<uint> dest, int region, Span<int> counts)
    {
        int len = norm.Length;
        for (int p = 0; p + 2 < len; p++)
        {
            uint h = 2166136261u;
            h = (h ^ norm[p]) * 16777619u;
            h = (h ^ norm[p + 1]) * 16777619u;
            bool interiorSpace = false;
            int maxN = Math.Min(5, len - p);
            for (int n = 3; n <= maxN; n++)
            {
                // The character at p + n - 2 is interior in the window of length n.
                if (norm[p + n - 2] == ' ') interiorSpace = true;
                h = (h ^ norm[p + n - 1]) * 16777619u;
                if (!interiorSpace) continue;
                int slot = WordOrders + (n - 3);
                dest[slot * region + counts[slot]++] = Finish(h, n);
            }
        }
    }

    /// <summary>Hash of a whole word (letters only, no padding): FNV-1a with the word marker as the order.</summary>
    public static uint WordHash(ReadOnlySpan<char> word)
    {
        uint h = 2166136261u;
        foreach (char c in word) h = (h ^ c) * 16777619u;
        return Finish(h, 31);
    }

    /// <summary>Writes the hashes of the words of a normalized text (" w1 w2 "); returns the count.</summary>
    public static int WordHashes(ReadOnlySpan<char> norm, Span<uint> dest)
    {
        int n = 0, i = 1;
        while (i < norm.Length)
        {
            int j = i;
            while (j < norm.Length && norm[j] != ' ') j++;
            if (j > i && n < dest.Length) dest[n++] = WordHash(norm.Slice(i, j - i));
            i = j + 1;
        }
        return n;
    }

    /// <summary>
    /// Looks a word hash up in an open-addressing table of 16-bit entries (value in the low bits, key check above).
    /// Returns the stored value (1 and up) or 0.
    /// </summary>
    public static int WordLookup(ushort[] slots, int offset, int size, uint hash, int valueBits)
    {
        if (size == 0) return 0;
        int fpBits = 16 - valueBits;
        uint fp = ((hash * 0x9E3779B1u) >> 16) & ((1u << fpBits) - 1);
        int idx = (int)(((ulong)hash * (uint)size) >> 32);
        int mask = (1 << valueBits) - 1;
        for (int probe = 0; probe < size; probe++)
        {
            int e = slots[offset + idx];
            if (e == 0) return 0;
            if ((e >> valueBits) == fp) return e & mask;
            if (++idx == size) idx = 0;
        }
        return 0;
    }
}
