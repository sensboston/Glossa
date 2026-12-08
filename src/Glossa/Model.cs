using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace Glossa;

/// <summary>Thrown when a model file is damaged or has an unsupported format.</summary>
internal sealed class ModelFormatException : Exception
{
    /// <summary>Creates the exception.</summary>
    public ModelFormatException(string message) : base(message) { }
}

/// <summary>
/// The statistical model. File format (little endian):
/// <code>
/// "GLSA" u16 version (2) u16 flags (bit 0: cross-word grams)
/// u8 orders (8: five word-internal orders, then cross-word grams of 3, 4, 5 characters) u8 groups u16 languages
/// f32[orders] order weights, f32 t0, f32 t1 (confidence temperature = t0 + t1 * ln(1 + letters))
/// (after t1: f32 word weight, u8 word value bits)
/// languages x (u8 length, ASCII code)
/// groups x
///   u8 bucketBits, u8 valueBits (4 or 8), u16 count, u16[count] language ids,
///   count x orders x (f32 floor, f32 step, f32 unseen), u32 tableLength, table bytes,
///   u8 hasWords, then if 1: count x (u16 slots, f32 floor, f32 step, f32 unseen) and all slots (u16 each)
/// </code>
/// A table has 2^bucketBits rows. A row holds one value per language of the group (4 or 8 bits). Zero means "not
/// stored"; value v means log probability floor + step * (v - 1). The bucket of an n-gram is the low bits of
/// <see cref="GramBuffer.HashOf"/>; collisions are accepted.
/// </summary>
internal sealed class Model
{
    public const string ResourceName = "Glossa.Models.glossa.bin";
    public const ushort Version = 2;

    internal sealed class Group
    {
        public int BucketBits;
        public int ValueBits;
        public int RowStride;
        /// <summary>True when rows are padded to a multiple of 16 bytes and <see cref="SimdScorer"/> can be used.</summary>
        public bool Simd;
        public ushort[] LanguageIds = Array.Empty<ushort>();
        /// <summary>Per local language and order, three floats: A = floor - step, B = step, P = unseen. Already multiplied by the order weight.</summary>
        public float[] Params = Array.Empty<float>();
        public byte[] Table = Array.Empty<byte>();
        /// <summary>Word tables of the languages of the group (null if the model has no words for the group).</summary>
        public ushort[]? WordSlots;
        public int[] WordOffset = Array.Empty<int>();
        public int[] WordSize = Array.Empty<int>();
        /// <summary>Per local language three floats: A = floor - step, B = step, P = unseen, multiplied by the word weight.</summary>
        public float[] WordParams = Array.Empty<float>();
    }

    private static readonly Lazy<Model> s_embedded = new(LoadEmbedded);

    public static Model Embedded => s_embedded.Value;

    public LanguageInfo[] Languages = Array.Empty<LanguageInfo>();
    public Group[] Groups = Array.Empty<Group>();
    /// <summary>Group index per language id.</summary>
    public byte[] GroupOf = Array.Empty<byte>();
    /// <summary>Index inside the group per language id.</summary>
    public ushort[] LocalOf = Array.Empty<ushort>();
    /// <summary>Script bit mask per language id.</summary>
    public uint[] ScriptMask = Array.Empty<uint>();
    public float[] OrderWeights = new float[GramBuffer.Orders];
    public float T0, T1;
    /// <summary>Bits of the log probability in a word table entry (4 or 8); the rest of the 16 bits is a key check.</summary>
    public int WordValueBits = 4;
    /// <summary>True when the model has cross-word grams (flag bit 0 of the header).</summary>
    public bool Cross;

    private Dictionary<string, int>? _byCode;

    public int FindCode(string code)
    {
        _byCode ??= BuildIndex();
        return _byCode.TryGetValue(code, out int id) ? id : -1;
    }

    private Dictionary<string, int> BuildIndex()
    {
        var d = new Dictionary<string, int>(Languages.Length, StringComparer.Ordinal);
        for (int i = 0; i < Languages.Length; i++) d[Languages[i].Code] = i;
        return d;
    }

    private static Model LoadEmbedded()
    {
        Assembly asm = typeof(Model).Assembly;
        using Stream? s = asm.GetManifestResourceStream(ResourceName)
            ?? throw new ModelFormatException("The embedded model resource '" + ResourceName + "' was not found.");
        var buf = new byte[s.Length];
        int read = 0;
        while (read < buf.Length)
        {
            int r = s.Read(buf, read, buf.Length - read);
            if (r <= 0) throw new ModelFormatException("The embedded model is truncated.");
            read += r;
        }
        return Load(buf);
    }

    /// <summary>Parses a model file.</summary>
    public static Model Load(ReadOnlySpan<byte> data)
    {
        var r = new Reader(data);
        if (data.Length < 8 || data[0] != (byte)'G' || data[1] != (byte)'L' || data[2] != (byte)'S' || data[3] != (byte)'A')
            throw new ModelFormatException("Not a Glossa model file (bad magic).");
        r.Skip(4);
        ushort version = r.U16();
        if (version != Version)
            throw new ModelFormatException($"Unsupported Glossa model version {version} (this library reads version {Version}).");
        ushort flags = r.U16();
        int orders = r.U8();
        int groupCount = r.U8();
        int langCount = r.U16();
        if (orders != GramBuffer.Orders) throw new ModelFormatException("Unexpected number of n-gram orders: " + orders);

        var m = new Model { Cross = (flags & 1) != 0 };
        for (int i = 0; i < orders; i++) m.OrderWeights[i] = r.F32();
        m.T0 = r.F32();
        m.T1 = r.F32();
        float wordWeight = r.F32();
        m.WordValueBits = r.U8();
        if (m.WordValueBits != 4 && m.WordValueBits != 8) throw new ModelFormatException("Bad word value width.");

        var table = LanguageTable.All;
        var byCode = new Dictionary<string, LanguageInfo>(table.Length, StringComparer.Ordinal);
        foreach (var l in table) byCode[l.Code] = l;
        m.Languages = new LanguageInfo[langCount];
        m.ScriptMask = new uint[langCount];
        for (int i = 0; i < langCount; i++)
        {
            int len = r.U8();
            string code = Encoding.ASCII.GetString(r.Bytes(len));
            if (!byCode.TryGetValue(code, out var info))
                throw new ModelFormatException("The model contains an unknown language code: " + code);
            m.Languages[i] = info;
            m.ScriptMask[i] = ScriptTable.MaskOf(info.Scripts);
        }

        m.Groups = new Group[groupCount];
        m.GroupOf = new byte[langCount];
        m.LocalOf = new ushort[langCount];
        for (int g = 0; g < groupCount; g++)
        {
            var grp = new Group { BucketBits = r.U8(), ValueBits = r.U8() };
            if (grp.ValueBits != 4 && grp.ValueBits != 8) throw new ModelFormatException("Bad value width: " + grp.ValueBits);
            if (grp.BucketBits < 4 || grp.BucketBits > 24) throw new ModelFormatException("Bad bucket bits: " + grp.BucketBits);
            int count = r.U16();
            grp.LanguageIds = new ushort[count];
            for (int k = 0; k < count; k++)
            {
                ushort id = r.U16();
                if (id >= langCount) throw new ModelFormatException("Bad language id in group.");
                grp.LanguageIds[k] = id;
                m.GroupOf[id] = (byte)g;
                m.LocalOf[id] = (ushort)k;
            }
            grp.Params = new float[count * orders * 3];
            for (int k = 0; k < count; k++)
            {
                for (int o = 0; o < orders; o++)
                {
                    float floor = r.F32(), step = r.F32(), unseen = r.F32();
                    float w = m.OrderWeights[o];
                    int p = (k * orders + o) * 3;
                    grp.Params[p] = (floor - step) * w;
                    grp.Params[p + 1] = step * w;
                    grp.Params[p + 2] = unseen * w;
                }
            }
            int tableLen = (int)r.U32();
            grp.RowStride = grp.ValueBits == 4 ? (count + 1) / 2 : count;
            long expected = (1L << grp.BucketBits) * grp.RowStride;
            if (tableLen != expected) throw new ModelFormatException("Bad table length.");
            grp.Table = r.Bytes(tableLen).ToArray();
            if (grp.ValueBits == 4 && grp.RowStride >= 16 && SimdScorer.IsSupported)
            {
                // Pad the rows to a multiple of 16 bytes for the vector path.
                int padded = (grp.RowStride + 15) & ~15;
                var t = new byte[(1L << grp.BucketBits) * padded];
                for (long row = 0; row < (1L << grp.BucketBits); row++)
                    Buffer.BlockCopy(grp.Table, (int)(row * grp.RowStride), t, (int)(row * padded), grp.RowStride);
                grp.Table = t;
                grp.RowStride = padded;
                grp.Simd = true;
            }
            if (r.U8() == 1)
            {
                grp.WordOffset = new int[count];
                grp.WordSize = new int[count];
                grp.WordParams = new float[count * 3];
                long total = 0;
                for (int k = 0; k < count; k++)
                {
                    int size = r.U16();
                    float floor = r.F32(), step = r.F32(), unseen = r.F32();
                    grp.WordSize[k] = size;
                    grp.WordOffset[k] = (int)total;
                    total += size;
                    grp.WordParams[k * 3] = (floor - step) * wordWeight;
                    grp.WordParams[k * 3 + 1] = step * wordWeight;
                    grp.WordParams[k * 3 + 2] = unseen * wordWeight;
                }
                grp.WordSlots = new ushort[total];
                ReadOnlySpan<byte> raw = r.Bytes(checked((int)total * 2));
                for (long i = 0; i < total; i++) grp.WordSlots[i] = (ushort)(raw[(int)i * 2] | (raw[(int)i * 2 + 1] << 8));
            }
            m.Groups[g] = grp;
        }
        return m;
    }

    private ref struct Reader
    {
        private readonly ReadOnlySpan<byte> _d;
        private int _p;

        public Reader(ReadOnlySpan<byte> d) { _d = d; _p = 0; }

        private void Need(int n)
        {
            if (n < 0 || _p + n > _d.Length) throw new ModelFormatException("The model file is truncated.");
        }

        public void Skip(int n) { Need(n); _p += n; }
        public byte U8() { Need(1); return _d[_p++]; }
        public ushort U16() { Need(2); ushort v = (ushort)(_d[_p] | (_d[_p + 1] << 8)); _p += 2; return v; }
        public uint U32() { Need(4); uint v = (uint)(_d[_p] | (_d[_p + 1] << 8) | (_d[_p + 2] << 16) | (_d[_p + 3] << 24)); _p += 4; return v; }
        public float F32() => BitConverter.Int32BitsToSingle((int)U32());
        public ReadOnlySpan<byte> Bytes(int n) { Need(n); var s = _d.Slice(_p, n); _p += n; return s; }
    }
}
