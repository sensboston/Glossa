using System.Collections.Generic;
using System.Linq;

namespace Glossa.Tests;

public class SentenceTests
{
    public static IEnumerable<object[]> Data() => Sentences.All.Select(x => new object[] { x.Code, x.Text });

    [Theory]
    [MemberData(nameof(Data))]
    public void ObviousSentenceIsClassifiedCorrectly(string code, string text)
    {
        var best = LanguageDetector.Default.DetectBest(text);
        Assert.NotNull(best);
        Assert.Equal(code, best!.Value.Language.Code);
    }

    [Fact]
    public void SentenceSetHasAboutHundredItems()
    {
        Assert.InRange(Sentences.All.Length, 95, 130);
    }
}
