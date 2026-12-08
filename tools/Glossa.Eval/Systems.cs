using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NTextCat;

namespace Glossa.Eval;

/// <summary>A language detector under test: returns a canonical ISO 639-3 key or null.</summary>
internal sealed class DetectorUnderTest
{
    public required string Name { get; init; }
    public required Func<string, string?> Detect { get; init; }
}

internal static class Systems
{
    /// <summary>Maps codes to a key that is the same for what the systems treat as one language.</summary>
    public static string Canon(string iso3) => iso3 switch
    {
        "fil" => "tgl",
        "nob" or "nno" or "nor" => "nor",
        "ckb" => "kur",
        "kmr" => "kur",
        _ => iso3,
    };

    public static DetectorUnderTest Glossa(string name, LanguageDetector det) => new()
    {
        Name = name,
        Detect = t => det.DetectBest(t) is { } b ? Canon(b.Language.Iso6393) : null,
    };

    public static DetectorUnderTest GlossaExact(string name, LanguageDetector det) => new()
    {
        Name = name,
        Detect = t => det.DetectBest(t)?.Language.Code,
    };

    public static Dictionary<string, Lingua.Language> LinguaLanguages()
    {
        var d = new Dictionary<string, Lingua.Language>();
        foreach (Lingua.Language l in Enum.GetValues<Lingua.Language>())
        {
            string iso3 = Lingua.LanguageInfo.IsoCode6393(l).ToString().ToLowerInvariant();
            d[Canon(iso3)] = l;
        }
        return d;
    }

    public static DetectorUnderTest LinguaDetector(string name, IEnumerable<Lingua.Language> langs, Dictionary<Lingua.Language, string> keys)
    {
        var det = Lingua.LanguageDetectorBuilder.FromLanguages(langs.ToArray()).WithPreloadedLanguageModels().Build();
        return new DetectorUnderTest
        {
            Name = name,
            Detect = t => det.DetectLanguageOf(t) is { } l ? keys[l] : null,
        };
    }

    public static (DetectorUnderTest Det, HashSet<string> Languages) NTextCatDetector(string profilePath)
    {
        var factory = new RankedLanguageIdentifierFactory();
        var identifier = factory.Load(profilePath);
        var langs = new HashSet<string>();
        var det = new DetectorUnderTest
        {
            Name = "NTextCat (Core14)",
            Detect = t =>
            {
                var r = identifier.Identify(t).FirstOrDefault();
                return r == null ? null : Canon(r.Item1.Iso639_3);
            },
        };
        foreach (var l in LoadNTextCatLanguages(profilePath)) langs.Add(Canon(l));
        return (det, langs);
    }

    private static IEnumerable<string> LoadNTextCatLanguages(string profilePath)
    {
        var doc = System.Xml.Linq.XDocument.Load(profilePath);
        foreach (var e in doc.Descendants("Language"))
        {
            string? v = (string?)e.Attribute("ISO639-3");
            if (v != null) yield return v;
        }
    }
}
