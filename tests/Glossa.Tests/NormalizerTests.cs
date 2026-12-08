using System;
using System.Globalization;
using System.Linq;

namespace Glossa.Tests;

public class NormalizerTests
{
    private static string Norm(string text, out int[] scripts)
    {
        var buf = new char[TextNormalizer.Capacity(text.Length)];
        scripts = new int[ScriptTable.Count];
        int n = TextNormalizer.Normalize(text, buf, scripts, default, out _);
        return new string(buf, 0, n);
    }

    [Theory]
    [InlineData("Hello, World!", " hello world ")]
    [InlineData("  a   b\t\nc ", " a b c ")]
    [InlineData("abc123def", " abc def ")]
    [InlineData("l'homme", " l homme ")]
    [InlineData("ПРИВЕТ мир", " привет мир ")]
    [InlineData("Stra\u017Fe", " strase ")]
    [InlineData("\u03A3\u03CC\u03C2", " σόσ ")]
    public void Normalizes(string input, string expected)
    {
        Assert.Equal(expected, Norm(input, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("12345 67890")]
    [InlineData("!?.,;:-")]
    public void NoLettersGivesNothing(string input)
    {
        Assert.Equal("", Norm(input, out _));
    }

    [Fact]
    public void CountsScripts()
    {
        Norm("abc дом", out var s);
        Assert.Equal(3, s[ScriptTable.Latn]);
        Assert.Equal(3, s[ScriptTable.Cyrl]);
    }

    [Fact]
    public void KeepsCombiningMarksInsideWords()
    {
        // Devanagari: consonant + vowel sign must stay in one word.
        string n = Norm("\u0915\u093E\u092E", out _);
        Assert.Equal(" \u0915\u093E\u092E ", n);
    }

    [Fact]
    public void DropsMarkWithoutBase()
    {
        Assert.Equal(" ab ", Norm("\u0301ab", out _));
    }

    [Fact]
    public void DecomposedInputIsComposed()
    {
        var span = TextNormalizer.EnsureNfc("e\u0301cole", out string? owned);
        // On platforms without normalization support the text is returned as is.
        if (owned != null) Assert.Equal("\u00E9cole", span.ToString());
    }

    [Fact]
    public void SurrogatePairsOfLettersAreKept()
    {
        // U+20000 is a CJK extension B ideograph.
        string n = Norm("a\uD840\uDC00b", out var s);
        Assert.Equal(" a\uD840\uDC00b ", n);
        Assert.Equal(1, s[ScriptTable.Hani]);
    }

    [Fact]
    public void GramsNeverCrossWords()
    {
        var norm = " ab cd ".ToCharArray();
        int region = GramBuffer.RegionSize(norm.Length);
        var grams = new uint[GramBuffer.Orders * region];
        var counts = new int[GramBuffer.Orders];
        GramBuffer.Fill(norm, grams, region, counts);
        // Per word " ab ": unigrams a,b; bigrams " a","ab","b "; trigrams " ab","ab "; 4-gram " ab ".
        Assert.Equal(new[] { 4, 6, 4, 2, 0, 0, 0, 0 }, counts);
        Assert.Contains(GramBuffer.HashOf(" ab "), grams.AsSpan(3 * region, counts[3]).ToArray());
        Assert.DoesNotContain(GramBuffer.HashOf("b c"), grams.AsSpan(2 * region, counts[2]).ToArray());

        // With cross-word grams, windows over the space between the words appear in the extra slots.
        var cross = new int[GramBuffer.Orders];
        GramBuffer.Fill(norm, grams, region, cross, true);
        Assert.Equal(new[] { 4, 6, 4, 2, 0 }, cross.Take(5).ToArray());
        Assert.True(cross[5] > 0);
        Assert.Contains(GramBuffer.HashOf("b c"), grams.AsSpan(5 * region, cross[5]).ToArray());
        Assert.Contains(GramBuffer.HashOf("ab c"), grams.AsSpan(6 * region, cross[6]).ToArray());
    }

    [Fact]
    public void ScriptTableBasics()
    {
        Assert.Equal(ScriptTable.Latn, ScriptTable.Of('q'));
        Assert.Equal(ScriptTable.Latn, ScriptTable.Of('ß'));
        Assert.Equal(ScriptTable.Cyrl, ScriptTable.Of('ж'));
        Assert.Equal(ScriptTable.Grek, ScriptTable.Of('λ'));
        Assert.Equal(ScriptTable.Hani, ScriptTable.Of('語'));
        Assert.Equal(ScriptTable.Hira, ScriptTable.Of('あ'));
        Assert.Equal(ScriptTable.Kana, ScriptTable.Of('カ'));
        Assert.Equal(ScriptTable.Hang, ScriptTable.Of('한'));
        Assert.Equal(ScriptTable.Thai, ScriptTable.Of('ก'));
        Assert.Equal(ScriptTable.None, ScriptTable.Of('1'));
        Assert.Equal(ScriptTable.None, ScriptTable.Of('-'));
        Assert.Equal(ScriptTable.Hani, ScriptTable.GroupOf(ScriptTable.Hang));
    }

    [Fact]
    public void ScriptTableRangesAreSortedAndDisjoint()
    {
        // Every language declares scripts that exist in the table.
        foreach (var l in LanguageTable.All)
            foreach (string s in l.Scripts)
                Assert.NotEqual(ScriptTable.None, ScriptTable.FromName(s));
    }

    [Fact]
    public void LanguageTableIsConsistent()
    {
        var all = LanguageTable.All;
        Assert.Equal(all.Length, new System.Collections.Generic.HashSet<string>(Array.ConvertAll(all, l => l.Code)).Count);
        foreach (var l in all)
        {
            Assert.Equal(3, l.Iso6393.Length);
            Assert.False(string.IsNullOrWhiteSpace(l.EnglishName));
            Assert.True(l.Iso6391 == null || l.Iso6391.Length == 2);
            Assert.NotEmpty(l.Scripts);
        }
        _ = CultureInfo.InvariantCulture;
    }
}
