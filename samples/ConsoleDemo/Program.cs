using System;
using Glossa;

// Usage: ConsoleDemo "some text"   or   echo some text | ConsoleDemo
string? text = args.Length > 0 ? string.Join(' ', args) : Console.In.ReadLine();
if (string.IsNullOrWhiteSpace(text))
{
    Console.WriteLine("No text.");
    return 1;
}

var detector = LanguageDetector.Default;
foreach (var score in detector.Detect(text, 3))
    Console.WriteLine($"{score.Language.Code,-10} {score.Language.EnglishName,-24} {score.Confidence:P1}");

Console.WriteLine("Spans:");
foreach (var span in detector.DetectSpans(text))
    Console.WriteLine($"  [{span.Start}..{span.Start + span.Length}) {span.Language.Code} {span.Confidence:P0}: {text.Substring(span.Start, span.Length)}");
return 0;
