# Glossa

A small, fast, fully managed language identification library for .NET (net8.0 and net10.0).

- 113 languages, identified by Tesseract codes (`eng`, `rus`, `chi_sim`, `uzb_cyrl` ...), so the answer plugs straight into an OCR pipeline.
- One embedded model of 1.7 MB. No dependencies, no native code, no unsafe code, no reflection. NativeAOT and trimming friendly (no warnings).
- Built for short text, text with OCR errors, and a restricted set of candidate languages ("the user ticked rus and eng").
- Mixed text: `DetectSpans` splits a text into runs of one language, `DetectShares` gives the share of each language ("rus 0.82, eng 0.18").
- Fast: about 40 microseconds for a 100-character text over all languages on one core, less for a restricted set. Thread-safe.

## Quick start

```csharp
using Glossa;

var best = LanguageDetector.Default.DetectBest("Это обычное русское предложение.");
Console.WriteLine($"{best?.Language.Code} {best?.Confidence:P0}");   // rus 100 %

// Only the languages the user selected:
var detector = LanguageDetector.Create(new[] { "rus", "eng", "ukr" });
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

Macro average over languages, percent. Held-out lines of the training corpus (word lists with web noise, not prose), cut to the given number of characters; "5% noise" adds synthetic OCR errors. Full tables, per-language results and the exact method are in [docs/ACCURACY.md](docs/ACCURACY.md).

ACCURACY_TABLE

Where Glossa loses, honestly:

- Very short text (about 10 characters, a single word) is unreliable: two thirds of the held-out 10-character samples are right. Restrict the candidates when you can.
- Close languages: hrv / bos / srp_latn, msa / ind, dan / nor, spa / glg / por, and ell / grc (the Modern Greek training sample is poor) are confused at short lengths.
- Languages with a tiny training sample (afr, ara, kur, amh) are weak.
- On hand-written sentences from outside the training distribution Lingua is better than Glossa, mostly at 30 characters or less (see the "Natural sentences" table in docs/ACCURACY.md). Glossa is about 40 times smaller and 15 to 25 times faster.

## Languages

Afrikaans, Albanian, Amharic, Arabic, Armenian, Assamese, Azerbaijani (Latin, Cyrillic), Basque, Belarusian, Bengali, Bosnian, Breton, Bulgarian, Burmese, Catalan, Cebuano, Cherokee, Chinese (Simplified, Traditional), Corsican, Croatian, Czech, Danish, Dhivehi, Dutch, Dzongkha, English, Esperanto, Estonian, Faroese, Filipino, Finnish, French, Galician, Georgian, German, Greek, Ancient Greek, Gujarati, Haitian Creole, Hebrew, Hindi, Hungarian, Icelandic, Indonesian, Inuktitut, Irish, Italian, Japanese, Javanese, Kannada, Kazakh, Khmer, Korean, Kurdish (Kurmanji, Sorani), Kyrgyz, Lao, Latin, Latvian, Lithuanian, Luxembourgish, Macedonian, Malay, Malayalam, Maltese, Maori, Marathi, Mongolian, Nepali, Norwegian, Occitan, Odia, Pashto, Persian, Polish, Portuguese, Punjabi, Quechua, Romanian, Russian, Sanskrit, Scottish Gaelic, Serbian (Cyrillic, Latin), Sindhi, Sinhala, Slovak, Slovenian, Spanish, Sundanese, Swahili, Swedish, Syriac, Tajik, Tamil, Telugu, Thai, Tibetan, Tigrinya, Tongan, Turkish, Uyghur, Ukrainian, Urdu, Uzbek (Latin, Cyrillic), Vietnamese, Welsh, Western Frisian, Yiddish, Yoruba.

`LanguageDetector.Default.Languages` lists them with ISO 639-1 / 639-3 codes, names and scripts. Entries of the source data that were left out, and why: [docs/MODEL.md](docs/MODEL.md).

## How it works

Script filter (which scripts the letters belong to), then a character n-gram naive Bayes model (n = 1 to 5, inside words), one 4-bit hashed table per script group, a softmax with a calibrated temperature for the confidence. Details: [docs/MODEL.md](docs/MODEL.md).

## Repository

```
src/Glossa            the library (package Glossa), model embedded as one binary resource
tools/Glossa.Train    data fetch, training, tuning, calibration  -> src/Glossa/Models/glossa.bin
tools/Glossa.Eval     accuracy and speed report, comparison with Lingua and NTextCat -> docs/ACCURACY.md
tests/Glossa.Tests    xunit tests
samples/ConsoleDemo   command line demo (published with NativeAOT in the smoke test)
```

## License and data credit

Code: Apache-2.0 (see LICENSE and NOTICE). The model is derived from the training texts of [tesseract-ocr/langdata_lstm](https://github.com/tesseract-ocr/langdata_lstm) (Apache-2.0), commit `07930fd9f246622c26eb5de794d9212ceac432d3`; only aggregate n-gram statistics are stored. See THIRD-PARTY-NOTICES.txt. The evaluation tool uses the NuGet packages SearchPioneer.Lingua (Apache-2.0) and NTextCat (MIT) for comparison; they are not dependencies of the library.
