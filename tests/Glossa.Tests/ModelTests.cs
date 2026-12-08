using System;

namespace Glossa.Tests;

public class ModelTests
{
    private static byte[] EmbeddedBytes()
    {
        using var s = typeof(LanguageDetector).Assembly.GetManifestResourceStream(Model.ResourceName)!;
        var b = new byte[s.Length];
        s.ReadExactly(b);
        return b;
    }

    [Fact]
    public void EmbeddedModelLoads()
    {
        var m = Model.Embedded;
        Assert.True(m.Languages.Length >= 100);
        Assert.Equal(m.Languages.Length, m.GroupOf.Length);
    }

    [Fact]
    public void EmbeddedModelIsSmall()
    {
        Assert.True(EmbeddedBytes().Length <= 2 * 1024 * 1024);
    }

    [Fact]
    public void BadMagicIsRejected()
    {
        var b = EmbeddedBytes();
        b[0] = (byte)'X';
        var ex = Assert.Throws<ModelFormatException>(() => Model.Load(b));
        Assert.Contains("magic", ex.Message);
    }

    [Fact]
    public void VersionMismatchIsRejected()
    {
        var b = EmbeddedBytes();
        b[4] = 99;
        var ex = Assert.Throws<ModelFormatException>(() => Model.Load(b));
        Assert.Contains("version", ex.Message);
        Assert.Contains("99", ex.Message);
    }

    [Fact]
    public void TruncatedModelIsRejected()
    {
        var b = EmbeddedBytes();
        Assert.Throws<ModelFormatException>(() => Model.Load(b.AsSpan(0, b.Length / 2)));
        Assert.Throws<ModelFormatException>(() => Model.Load(b.AsSpan(0, 3)));
        Assert.Throws<ModelFormatException>(() => Model.Load(ReadOnlySpan<byte>.Empty));
    }
}
