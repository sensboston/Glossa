using System;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Glossa;

/// <summary>
/// Adds up the 4-bit table values of all languages of a big script group in one pass per n-gram, 16 table bytes
/// (32 languages) at a time, using portable 128-bit vectors.
/// </summary>
internal static class SimdScorer
{
    /// <summary>True when 128-bit vectors are accelerated on this machine.</summary>
    public static bool IsSupported => Vector128.IsHardwareAccelerated;

    /// <summary>
    /// For every language slot j of the group, adds the stored value to <paramref name="sum"/>[j] and 1 to
    /// <paramref name="found"/>[j] when the value is not zero, for each gram of <paramref name="grams"/>.
    /// </summary>
    /// <param name="table">Rows of <paramref name="stride"/> bytes (a multiple of 16), two 4-bit values per byte.</param>
    /// <param name="stride">Row size in bytes.</param>
    /// <param name="mask">Bucket mask.</param>
    /// <param name="grams">Hashes of the grams of one order.</param>
    /// <param name="sum">Output, at least 2 * stride entries; added to.</param>
    /// <param name="found">Output, at least 2 * stride entries; added to.</param>
    public static void Accumulate(ReadOnlySpan<byte> table, int stride, uint mask, ReadOnlySpan<uint> grams, Span<int> sum, Span<int> found)
    {
        int chunks = stride >> 4;
        Span<ushort> accS = stackalloc ushort[stride * 2];
        Span<byte> accF = stackalloc byte[stride * 2];
        accS.Clear();
        accF.Clear();
        ref ushort aS = ref MemoryMarshal.GetReference(accS);
        ref byte aF = ref MemoryMarshal.GetReference(accF);
        Vector128<byte> low4 = Vector128.Create((byte)15);
        Vector128<byte> one = Vector128.Create((byte)1);
        int sinceS = 0, sinceF = 0;

        for (int g = 0; g < grams.Length; g++)
        {
            ref byte row = ref MemoryMarshal.GetReference(table.Slice((int)(grams[g] & mask) * stride, stride));
            for (int c = 0; c < chunks; c++)
            {
                Vector128<byte> v = Vector128.LoadUnsafe(ref row, (nuint)(c * 16));
                Vector128<byte> lo = v & low4;
                Vector128<byte> hi = Vector128.ShiftRightLogical(v.AsUInt16(), 4).AsByte() & low4;

                nuint s0 = (nuint)(c * 16);
                nuint s1 = (nuint)(stride + c * 16);
                (Vector128.LoadUnsafe(ref aS, s0) + Vector128.WidenLower(lo)).StoreUnsafe(ref aS, s0);
                (Vector128.LoadUnsafe(ref aS, s0 + 8) + Vector128.WidenUpper(lo)).StoreUnsafe(ref aS, s0 + 8);
                (Vector128.LoadUnsafe(ref aS, s1) + Vector128.WidenLower(hi)).StoreUnsafe(ref aS, s1);
                (Vector128.LoadUnsafe(ref aS, s1 + 8) + Vector128.WidenUpper(hi)).StoreUnsafe(ref aS, s1 + 8);

                (Vector128.LoadUnsafe(ref aF, s0) + Vector128.Min(lo, one)).StoreUnsafe(ref aF, s0);
                (Vector128.LoadUnsafe(ref aF, s1) + Vector128.Min(hi, one)).StoreUnsafe(ref aF, s1);
            }
            if (++sinceF == 255)
            {
                FlushFound(accF, found, stride);
                sinceF = 0;
            }
            if (++sinceS == 4096)
            {
                FlushSum(accS, sum, stride);
                sinceS = 0;
            }
        }
        FlushFound(accF, found, stride);
        FlushSum(accS, sum, stride);
    }

    // The accumulators hold the low nibbles of byte p at [p] and the high nibbles at [stride + p].
    private static void FlushSum(Span<ushort> acc, Span<int> sum, int stride)
    {
        for (int p = 0; p < stride; p++)
        {
            sum[2 * p] += acc[p];
            sum[2 * p + 1] += acc[stride + p];
        }
        acc.Clear();
    }

    private static void FlushFound(Span<byte> acc, Span<int> found, int stride)
    {
        for (int p = 0; p < stride; p++)
        {
            found[2 * p] += acc[p];
            found[2 * p + 1] += acc[stride + p];
        }
        acc.Clear();
    }
}
