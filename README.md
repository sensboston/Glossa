<img src="https://raw.githubusercontent.com/sensboston/Glossa/main/docs/icon-512.png" width="96" align="right" alt="Glossa">

# Glossa

[![NuGet](https://img.shields.io/nuget/v/Glossa)](https://www.nuget.org/packages/Glossa)
[![CI](https://github.com/sensboston/Glossa/actions/workflows/ci.yml/badge.svg)](https://github.com/sensboston/Glossa/actions/workflows/ci.yml)
[![.NET](https://img.shields.io/badge/.NET-8%20%7C%2010-512BD4)](https://dotnet.microsoft.com)
[![Platforms](https://img.shields.io/badge/platform-Windows%20%7C%20Linux%20%7C%20macOS%20%7C%20NativeAOT-lightgrey)](#quick-start)
[![License](https://img.shields.io/badge/license-Apache--2.0-blue)](https://github.com/sensboston/Glossa/blob/main/LICENSE)

A small, fast, fully managed language identification library for .NET (net8.0 and net10.0).

- 113 languages, identified by Tesseract codes (`eng`, `rus`, `chi_sim`, `uzb_cyrl` ...), so the answer plugs straight into an OCR pipeline.
- One embedded model of 2.3 MB. No dependencies, no native code, no unsafe code, no reflection. NativeAOT and trimming friendly (no warnings).
- Built for short text, text with OCR errors, and a restricted set of candidate languages ("the user ticked rus and eng").
- Mixed text: `DetectSpans` splits a text into runs of one language, `DetectShares` gives the share of each language ("rus 0.82, eng 0.18").
- Fast: about 15 to 40 microseconds for a 100-character text over all languages on one core, less with a few candidates; 25 to 45 times faster than Lingua in our runs ([speed table](https://github.com/sensboston/Glossa/blob/main/docs/ACCURACY.md#speed-and-size)). Thread-safe.

## Quick start

```csharp
using Glossa;

var best = LanguageDetector.Default.DetectBest("Это обычное русское предложение.");
Console.WriteLine($"{best?.Language.Code} {best?.Confidence:P0}");   // rus 100 %

// Only the languages the user selected:
var detector = LanguageDetector.Create("rus", "eng", "ukr");
foreach (var score in detector.Detect("Привет, how are you?", maxResults: 3))
    Console.WriteLine($"{score.Language.Code} {score.Confidence:P0}");

// Mixed text:
foreach (var span in detector.DetectSpans("Мы пошли в кино. The film was really good."))
    Console.WriteLine($"{span.Start}+{span.Length} {span.Language.Code}");
foreach (var share in detector.DetectShares("Мы пошли в кино. The film was really good."))
    Console.WriteLine($"{share.Language.Code} {share.Share:P0}");
```

`Detect` returns confidences that behave like probabilities (they were calibrated on held-out text). With a restricted set, the result never contains other languages; if the text uses a script that none of the candidates use, the result is empty.

## Accuracy

Macro average over languages, percent. The main benchmark is Tatoeba (natural sentences that were never used for training or tuning), up to 500 sentences per language; "30 / 20 / 10" cut each sentence at a word boundary within that many characters; "5%" adds synthetic OCR errors. Full tables, per-language results, restricted sets, the Leipzig test split and the exact method are in [docs/ACCURACY.md](https://github.com/sensboston/Glossa/blob/main/docs/ACCURACY.md).

**Tatoeba, 69 languages shared with Lingua (every system sees only these), full / 30 / 20 / 10 characters**

| System | clean | 5% noise |
|---|---|---|
| Glossa | 93.5 / 92.9 / 90.7 / 77.5 | 92.3 / 91.5 / 88.4 / 74.3 |
| Lingua 2.0.0 | 92.6 / 91.7 / 88.5 / 72.2 | 89.5 / 88.0 / 83.7 / 68.2 |

**Tatoeba, NTextCat Core14 languages (14), full / 30 / 20 / 10 characters**

| System | clean | 5% noise |
|---|---|---|
| Glossa | 95.6 / 94.9 / 92.4 / 81.7 | 94.6 / 93.4 / 90.7 / 78.3 |
| Lingua | 94.8 / 93.8 / 90.9 / 76.7 | 92.4 / 90.5 / 86.9 / 72.9 |
| NTextCat 0.3.65 | 92.1 / 90.8 / 87.0 / 70.8 | 90.9 / 89.1 / 85.0 / 68.9 |

**Restricted candidate sets, Tatoeba, clean, full / 30 / 10 characters** (Lingua for the languages it supports; it has no `glg`)

| Candidates | Glossa | Lingua |
|---|---|---|
| rus, ukr, bel, bul, srp | 87.1 / 86.6 / 68.8 | 88.8 / 88.3 / 69.2 |
| spa, por, glg, cat | 93.8 / 92.5 / 73.2 | 95.6 / 94.3 / 75.0 (3 languages) |
| dan, nor, swe | 88.7 / 86.6 / 63.7 | 82.3 / 79.4 / 60.1 |
| ces, slk | 93.9 / 93.2 / 79.1 | 94.7 / 94.1 / 78.8 |
| msa, ind | 67.7 / 64.1 / 52.2 | 69.7 / 67.0 / 60.4 |
| eng, fra, deu | 99.9 / 99.8 / 92.6 | 99.3 / 99.1 / 86.5 |

(hrv / bos / srp_latn: Tatoeba has only hrv and bos, and to an n-gram model they are the same language: about 52% for Glossa and 55% for Lingua.)

**Leipzig test split** (10% of the Leipzig sentences, never used for training; 67 shared languages), 10 / 30 / 100 characters: Glossa 75.0 / 93.2 / 97.4, Lingua 71.4 / 89.5 / 95.9.

**101 hand-written sentences:** Glossa 99.0% full, 96.0% cut to 30 characters; on the 94 sentences in Lingua's languages Glossa 98.9% / 96.8%, Lingua 100% / 98.9%.

Where Glossa loses, honestly:

- Very short text (about 10 characters, a single word) is unreliable: about 75% on Tatoeba. Restrict the candidates when you can.
- Close languages: hrv / bos / srp_latn, msa / ind, dan / nor, spa / glg / por, rus / ukr / bel and ell / grc are confused at short lengths. Lingua is still ahead on msa / ind (at short length), Cyrillic Slavic and spa / por / cat at full length.
- Tatoeba tests also show two data effects, not model errors: Tatoeba's Inuktitut is in Latin script (ours is Canadian syllabics) and its Javanese is partly in Javanese script (not in the script table).
- Languages with a tiny training sample (afr, ara, kur, amh) are weak.
- Glossa is about 30 times smaller and 25 to 45 times faster than Lingua.

## Languages

Afrikaans, Albanian, Amharic, Arabic, Armenian, Assamese, Azerbaijani (Latin, Cyrillic), Basque, Belarusian, Bengali, Bosnian, Breton, Bulgarian, Burmese, Catalan, Cebuano, Cherokee, Chinese (Simplified, Traditional), Corsican, Croatian, Czech, Danish, Dhivehi, Dutch, Dzongkha, English, Esperanto, Estonian, Faroese, Filipino, Finnish, French, Galician, Georgian, German, Greek, Ancient Greek, Gujarati, Haitian Creole, Hebrew, Hindi, Hungarian, Icelandic, Indonesian, Inuktitut, Irish, Italian, Japanese, Javanese, Kannada, Kazakh, Khmer, Korean, Kurdish (Kurmanji, Sorani), Kyrgyz, Lao, Latin, Latvian, Lithuanian, Luxembourgish, Macedonian, Malay, Malayalam, Maltese, Maori, Marathi, Mongolian, Nepali, Norwegian, Occitan, Odia, Pashto, Persian, Polish, Portuguese, Punjabi, Quechua, Romanian, Russian, Sanskrit, Scottish Gaelic, Serbian (Cyrillic, Latin), Sindhi, Sinhala, Slovak, Slovenian, Spanish, Sundanese, Swahili, Swedish, Syriac, Tajik, Tamil, Telugu, Thai, Tibetan, Tigrinya, Tongan, Turkish, Uyghur, Ukrainian, Urdu, Uzbek (Latin, Cyrillic), Vietnamese, Welsh, Western Frisian, Yiddish, Yoruba.

`LanguageDetector.Default.Languages` lists them with ISO 639-1 / 639-3 codes, names and scripts. `LanguageDetector.TryGetLanguage("uzb_cyrl", out var info)` looks one up by its Tesseract code. Entries of the source data that were left out, and why: [docs/MODEL.md](https://github.com/sensboston/Glossa/blob/main/docs/MODEL.md).

## How it works

Script filter (the script with most of the letters decides which languages compete), then a character n-gram naive Bayes model (n = 1 to 5, inside words) plus a table of the most frequent whole words per language, one 4-bit hashed table per script group (8-bit for Cyrillic), a softmax with a calibrated temperature for the confidence. Details: [docs/MODEL.md](https://github.com/sensboston/Glossa/blob/main/docs/MODEL.md).

## Repository

```
src/Glossa            the library (package Glossa), model embedded as one binary resource
tools/Glossa.Train    data fetch, training, tuning, calibration  -> src/Glossa/Models/glossa.bin
tools/Glossa.Eval     accuracy and speed report, comparison with Lingua and NTextCat -> docs/ACCURACY.md
tests/Glossa.Tests    xunit tests
samples/ConsoleDemo   command line demo (published with NativeAOT in the smoke test)
```

## License and data credit

Code: Apache-2.0 (see LICENSE and NOTICE). The model is derived from the training texts of [tesseract-ocr/langdata_lstm](https://github.com/tesseract-ocr/langdata_lstm) (Apache-2.0), commit `07930fd9f246622c26eb5de794d9212ceac432d3`, and from sentences of the [Leipzig Corpora Collection](https://wortschatz-leipzig.de) (CC BY 4.0); only aggregate n-gram statistics are stored. Tests use [Tatoeba](https://tatoeba.org) sentences (CC BY 2.0 FR). See THIRD-PARTY-NOTICES.txt. The evaluation tool uses the NuGet packages SearchPioneer.Lingua (Apache-2.0) and NTextCat (MIT) for comparison; they are not dependencies of the library.
