using System.Collections.Generic;

namespace Glossa;

/// <summary>Describes one language known to the detector.</summary>
/// <param name="Code">The Tesseract language code (for example "eng", "rus", "chi_sim", "uzb_cyrl").</param>
/// <param name="Iso6391">The ISO 639-1 two-letter code, or null if the language has none.</param>
/// <param name="Iso6393">The ISO 639-3 three-letter code. Script variants of one language share it.</param>
/// <param name="EnglishName">The English name of the language.</param>
/// <param name="Scripts">ISO 15924 codes of the scripts the language is written in (for example "Latn", "Cyrl", "Hani").</param>
public sealed record LanguageInfo(string Code, string? Iso6391, string Iso6393, string EnglishName, IReadOnlyList<string> Scripts)
{
    /// <summary>Returns the Tesseract code.</summary>
    public override string ToString() => Code;
}
