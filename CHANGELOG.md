# Changelog

## 1.0.0

First release.

- `LanguageDetector`: `Detect`, `DetectBest`, `DetectSpans` (runs of one language in mixed text), `DetectShares` (share of letters per language).
- 113 languages with Tesseract codes; `LanguageDetector.Create(...)` restricts the candidates, `TryGetLanguage` looks a code up.
- One embedded model of 2.4 MB: character n-grams plus frequent-word tables, calibrated confidences.
- net8.0 and net10.0, no dependencies, no native or unsafe code, NativeAOT and trimming friendly.
