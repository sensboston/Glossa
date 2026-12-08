namespace Glossa;

/// <summary>A candidate language with its confidence.</summary>
/// <param name="Language">The language.</param>
/// <param name="Confidence">Roughly the probability that the language is right, from 0 to 1.</param>
public readonly record struct LanguageScore(LanguageInfo Language, double Confidence);

/// <summary>A run of text in one language.</summary>
/// <param name="Start">Start index in the input.</param>
/// <param name="Length">Length in UTF-16 code units.</param>
/// <param name="Language">The language of the run.</param>
/// <param name="Confidence">Roughly the probability that the language is right, from 0 to 1.</param>
public readonly record struct LanguageSpan(int Start, int Length, LanguageInfo Language, double Confidence);

/// <summary>The share of the letters of a text that belongs to one language.</summary>
/// <param name="Language">The language.</param>
/// <param name="Share">The share of letters, from 0 to 1.</param>
public readonly record struct LanguageShare(LanguageInfo Language, double Share);
