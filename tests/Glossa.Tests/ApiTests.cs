using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Glossa.Tests;

public class ApiTests
{
    private static readonly LanguageDetector D = LanguageDetector.Default;

    [Theory]
    [InlineData("")]
    [InlineData("   \t\n")]
    [InlineData("1234567890")]
    [InlineData("!!! ??? ...")]
    public void NoLettersGivesEmptyResult(string text)
    {
        Assert.Empty(D.Detect(text));
        Assert.Null(D.DetectBest(text));
        Assert.Empty(D.DetectSpans(text));
        Assert.Empty(D.DetectShares(text));
    }

    [Fact]
    public void UnknownCodeThrows()
    {
        var ex = Assert.Throws<ArgumentException>(() => LanguageDetector.Create(new[] { "eng", "xxx" }));
        Assert.Contains("xxx", ex.Message);
        Assert.Throws<ArgumentException>(() => LanguageDetector.Create(Array.Empty<string>()));
        Assert.Throws<ArgumentNullException>(() => LanguageDetector.Create(null!));
        Assert.Throws<ArgumentNullException>(() => LanguageDetector.Create((IEnumerable<string>)null!));
    }

    [Fact]
    public void ParamsOverloadMatchesEnumerable()
    {
        var a = LanguageDetector.Create("rus", "eng");
        var b = LanguageDetector.Create(new List<string> { "rus", "eng" });
        Assert.Equal(a.Languages.Select(l => l.Code), b.Languages.Select(l => l.Code));
        Assert.Equal(new[] { "eng", "rus" }, a.Languages.Select(l => l.Code).OrderBy(c => c, StringComparer.Ordinal));
    }

    [Fact]
    public void TryGetLanguageFindsBuiltInCodes()
    {
        Assert.True(LanguageDetector.TryGetLanguage("uzb_cyrl", out var uzb));
        Assert.Equal("uzb", uzb.Iso6393);
        Assert.Contains("Cyrl", uzb.Scripts);
        Assert.True(LanguageDetector.TryGetLanguage("rus", out var rus));
        Assert.Same(LanguageDetector.Default.Languages.Single(l => l.Code == "rus"), rus);
        Assert.False(LanguageDetector.TryGetLanguage("xxx", out var none));
        Assert.Null(none);
        Assert.False(LanguageDetector.TryGetLanguage("RUS", out _));
        Assert.Throws<ArgumentNullException>(() => LanguageDetector.TryGetLanguage(null!, out _));
    }

    [Fact]
    public void MaxResultsIsChecked()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => D.Detect("hello", 0));
        Assert.Single(D.Detect("hello world", 1));
        Assert.True(D.Detect("hello world", 3).Count <= 3);
    }

    [Fact]
    public void ResultsAreSortedAndSumToAtMostOne()
    {
        var r = D.Detect("Das ist ein kleiner Test für die Spracherkennung", 10);
        Assert.Equal(10, r.Count);
        for (int i = 1; i < r.Count; i++) Assert.True(r[i - 1].Confidence >= r[i].Confidence);
        Assert.True(r.Sum(x => x.Confidence) <= 1.0 + 1e-6);
        Assert.Equal("deu", r[0].Language.Code);
    }

    [Fact]
    public void DetectBestHonoursThreshold()
    {
        Assert.NotNull(D.DetectBest("Это обычное русское предложение.", 0.9));
        Assert.Null(D.DetectBest("ok", 0.999999));
    }

    [Fact]
    public void RestrictedSetNeverReturnsOtherLanguages()
    {
        var det = LanguageDetector.Create(new[] { "rus", "eng", "ukr" });
        Assert.Equal(3, det.Languages.Count);
        var allowed = new HashSet<string> { "rus", "eng", "ukr" };
        foreach (var (_, text) in Sentences.All)
        {
            foreach (var s in det.Detect(text, 10)) Assert.Contains(s.Language.Code, allowed);
            var best = det.DetectBest(text);
            if (best != null) Assert.Contains(best.Value.Language.Code, allowed);
            foreach (var span in det.DetectSpans(text)) Assert.Contains(span.Language.Code, allowed);
            foreach (var sh in det.DetectShares(text)) Assert.Contains(sh.Language.Code, allowed);
        }
    }

    [Fact]
    public void RestrictedSetDecidesBetweenCloseLanguages()
    {
        var det = LanguageDetector.Create(new[] { "rus", "ukr", "bel" });
        Assert.Equal("ukr", det.DetectBest("Українська мова є державною мовою в Україні.")!.Value.Language.Code);
        Assert.Equal("rus", det.DetectBest("Русский язык является государственным языком России.")!.Value.Language.Code);
        // A text in a script that no candidate uses gives no answer.
        Assert.Null(det.DetectBest("This is English text"));
    }

    [Fact]
    public void SingleCandidateIsFullyConfident()
    {
        var det = LanguageDetector.Create(new[] { "deu" });
        var r = det.Detect("Guten Tag");
        Assert.Single(r);
        Assert.Equal(1.0, r[0].Confidence, 6);
    }

    public static IEnumerable<object[]> MixedTexts() => new[]
    {
        new object[] { "Привет, how are you today? Я хорошо, thank you very much." },
        new object[] { "  leading spaces and trailing punctuation!!!  " },
        new object[] { "12345 Hello Привет 67890" },
        new object[] { "日本語と English が混ざっています。Это тоже." },
        new object[] { "a" },
        new object[] { "word" },
        new object[] { "... и ещё немного текста. And a bit more English text here, please." },
        new object[] { "Bonjour tout le monde. Hello everyone. Hallo zusammen. Hola a todos." },
    };

    [Theory]
    [MemberData(nameof(MixedTexts))]
    public void SpansCoverInputWithoutOverlap(string text)
    {
        var spans = D.DetectSpans(text);
        Assert.NotEmpty(spans);
        int pos = 0;
        foreach (var s in spans)
        {
            Assert.Equal(pos, s.Start);
            Assert.True(s.Length > 0);
            Assert.InRange(s.Confidence, 0.0, 1.0);
            pos += s.Length;
        }
        Assert.Equal(text.Length, pos);
        var shares = D.DetectShares(text);
        Assert.Equal(1.0, shares.Sum(x => x.Share), 6);
    }

    [Fact]
    public void MixedRussianEnglishGivesSharesAndSpans()
    {
        string text = "Мы решили сегодня вечером пойти в кино, потому что погода была плохая и гулять не хотелось. " +
                      "The film was really good and everybody enjoyed it a lot, especially the ending.";
        var spans = D.DetectSpans(text);
        Assert.Equal(2, spans.Count);
        Assert.Equal("rus", spans[0].Language.Code);
        Assert.Equal("eng", spans[1].Language.Code);
        var shares = D.DetectShares(text);
        Assert.Equal("rus", shares[0].Language.Code);
        Assert.Equal("eng", shares[1].Language.Code);
        Assert.InRange(shares[0].Share, 0.3, 0.7);
    }

    [Fact]
    public void MixedScriptTextGoesToTheLanguageWithMostLetters()
    {
        const string ru = "Мы решили сегодня вечером пойти в кино, потому что погода была плохая";
        const string en = "The film was really good and everybody enjoyed it a lot, especially the ending";
        foreach (var det in new[] { LanguageDetector.Default, LanguageDetector.Create(new[] { "rus", "eng" }) })
        {
            // Two thirds Russian, one third English, in both orders, and the reverse.
            Assert.Equal("rus", det.DetectBest(ru + ". " + en.Substring(0, 30) + " " + ru)!.Value.Language.Code);
            Assert.Equal("eng", det.DetectBest(en + ". " + ru.Substring(0, 25) + " " + en)!.Value.Language.Code);
            Assert.Equal("rus", det.DetectBest(en.Substring(0, 25) + ". " + ru + " " + ru)!.Value.Language.Code);
            // Same rule as the shares.
            string text = ru + ". " + en.Substring(0, 30) + " " + ru;
            Assert.Equal(det.DetectShares(text)[0].Language.Code, det.DetectBest(text)!.Value.Language.Code);
        }
    }

    [Fact]
    public void ParallelDetectEqualsSequential()
    {
        var texts = Sentences.All.Select(x => x.Text).ToArray();
        var seq = texts.Select(t => string.Join(",", D.Detect(t, 3).Select(s => s.Language.Code + ":" + s.Confidence.ToString("R")))).ToArray();
        var par = new string[texts.Length];
        Parallel.For(0, 2000, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            int k = i % texts.Length;
            string r = string.Join(",", D.Detect(texts[k], 3).Select(s => s.Language.Code + ":" + s.Confidence.ToString("R")));
            if (r != seq[k]) throw new InvalidOperationException("Mismatch for text " + k);
            _ = D.DetectSpans(texts[k]);
        });
    }

    [Fact]
    public void LongTextIsAccepted()
    {
        string text = string.Concat(Enumerable.Repeat("Der schnelle braune Fuchs springt über den faulen Hund. ", 2000));
        Assert.Equal("deu", D.DetectBest(text)!.Value.Language.Code);
        Assert.Equal("deu", D.DetectSpans(text)[0].Language.Code);
    }

    [Fact]
    public void SpeedIsReasonable()
    {
        // Loose bound (the real target is well under 50 microseconds); this only catches gross regressions.
        string text = "Der schnelle braune Fuchs springt über den faulen Hund am Fluss und dann weiter.";
        for (int i = 0; i < 200; i++) D.Detect(text);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 2000; i++) D.Detect(text);
        double us = sw.Elapsed.TotalMilliseconds * 1000 / 2000;
        Assert.True(us < 2000, "Detect took " + us + " us");
    }
}

public class ScoringPathTests
{
    [Fact]
    public void VectorAndScalarPathsGiveTheSameScores()
    {
        // The full detector scores the big Latin group with vectors, a three-language detector uses the scalar loop.
        var full = LanguageDetector.Default;
        var codes = new[] { "eng", "deu", "fra" };
        var small = LanguageDetector.Create(codes);
        int total = 0;
        foreach (var (_, text) in Sentences.All.Where(s => s.Code is "eng" or "deu" or "fra" or "spa" or "ita"))
        {
            Assert.True(full.TryScore(text, out var cf, out var sf, out _));
            Assert.True(small.TryScore(text, out var cs, out var ss, out _));
            var map = new Dictionary<ushort, float>();
            for (int i = 0; i < cf.Length; i++) map[cf[i]] = sf[i];
            // Word scores are only computed for languages close to the best one, so compare the close ones.
            float best = sf.Max();
            for (int i = 0; i < cs.Length; i++)
            {
                if (map[cs[i]] < best - 30) continue;
                Assert.Equal(map[cs[i]], ss[i]);
                total++;
            }
        }
        Assert.True(total >= 10);
    }
}
