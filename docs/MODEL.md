# Model, training data and method

## Data

- Source: the `*.training_text` files of `tesseract-ocr/langdata_lstm`, commit `07930fd9f246622c26eb5de794d9212ceac432d3` (Apache-2.0).
  Only the first 3 MB of each file is used (HTTP Range request, cut at the last newline). Command: `dotnet run -c Release --project tools/Glossa.Train -- fetch`. Files go to `data/raw/<code>.txt` (git-ignored).
- The texts are not sentences. They are lists of words in random order, with random capitalization and web noise (numbers, markup, foreign words, brand names). That has consequences:
  - Word-to-word statistics are meaningless, so n-grams never cross a word (a gram may include the space before and after a word as a boundary marker, nothing more).
  - The held-out accuracy in `ACCURACY.md` is measured on the same kind of text. It says how well the model recognizes this distribution; the hand-written sentences in the unit tests and in `ACCURACY.md` ("Natural sentences") are the independent check.
- Split per language: lines shuffled with a fixed seed (`Corpus.Seed`), then 80% fit, 10% validation (all tuning), 10% test (`data/test/<code>.txt`, only used for the report). The shipped model is trained on the first 90% (fit + validation); the test lines are never used.
- Cleaning: for Modern Greek (`ell`) words that contain polytonic letters (U+1F00..U+1FFF) are dropped. In the first 3 MB of `ell` more than 90% of the words are polytonic, and without this step `ell` and `grc` cannot be told apart. Even after the cleaning, the Modern Greek sample is small and odd (many words that begin with an accented vowel), and modern Greek prose is often detected as `grc` (see weak spots in `ACCURACY.md`). Restrict the candidates when this matters.

## Languages

113 languages, Tesseract codes. Skipped entries of the 127 in the pinned `langdata_lstm` listing:

| Skipped | Reason |
|---|---|
| chi_sim_vert, chi_tra_vert, jpn_vert, kor_vert | Vertical-layout variants of languages that are already included; the language is the same. |
| deu_latf | German in Fraktur type: same language. |
| enm, frm | Middle English and Middle French: the text is modern text with a long s, not a separate statistical language. |
| ita_old, spa_old | Old-orthography variants of Italian and Spanish (modern text with a long s). The normalizer folds the long s to s, so old prints are read as the modern language. |
| kat_old | Old Georgian capitals (Asomtavruli), not running text. |
| akk | Akkadian: lists of cuneiform signs, no running text. |
| bih | "Bihari" is a collective code (Bhojpuri, Maithili, Magahi ...); the sample is mostly dates and numbers and collides with Hindi. |
| tgl | Tagalog: only 5.8 KB, mostly English web words. Use `fil`. |
| tat | Tatar: the first 3 MB are program and markup text and Latin-script words, no Cyrillic Tatar. |

`equ` and `osd` are not in the listing at this commit.

Low-resource languages that are kept but weak because the sample is tiny: `afr` (6 KB), `ara` (7 KB), `kur` (7 KB), `amh` (38 KB), `asm` (140 KB).

## Method

1. Script pre-filter (`ScriptTable`). Every letter is mapped to a script with a compact table of Unicode block ranges for the scripts the languages use. Scripts with at least 10% of the letters make a language eligible if the language declares that script. Han, Hiragana, Katakana and Hangul share one run group. The table was not generated from `Scripts.txt` because the only allowed download host is the pinned data repository; it was checked against the corpora instead (`Glossa.Train scripts`): for every language at least 97% of the letters (79.8% to 87% for Chinese and Japanese, which contain Latin web words) fall into the scripts the language declares.
2. Normalization (`TextNormalizer`): NFC when the text is not normalized, invariant lower case, a few folds (long s, final sigma), letters and combining marks are kept, everything else is a space, runs of spaces collapse. Text is looked at in words: ` word1 word2 `.
3. N-grams of orders 1 to 5 inside words. Hash: FNV-1a over UTF-16 code units, the order folded in as one more step, murmur3 finalizer (`GramBuffer.HashOf`). The low bits are the bucket.
4. Model tables: one table per script group. A table has 2^15 rows (2^16 for Han, one or few languages: fewer), each row has one 4-bit value per language of the group (0 = not stored, 1..15 = quantized log probability). A hash collision inside one language keeps the more frequent gram. There is no key check: the false-positive collisions are accepted (20% of the stored grams share a bucket with another gram of the same language). All languages of a script group are read with one memory access per gram, which makes scoring fast.
5. Per language and order the top grams by frequency are kept (orders 1 to 5: 300, 2000, 3000, 3000, 3000; Han and Hangul groups: 4000, 12000, 6000, 3000, 1500), with count at least 2. Log probabilities are quantized linearly between the lowest and highest stored value of each language and order. The log probability of an unseen gram is the same for every language: the lowest stored value of any language minus 1. (A per-language value makes languages with a tiny sample attract everything; the first version did that: 80% accuracy instead of 97%.)
6. Score = sum over orders of weight x sum of log probabilities. Weights 1.2, 1.1, 1.0, 0.9, 0.8 (tuned on validation; the differences are small).
7. Confidence = softmax of the scores with temperature T = 2.33 + 2.50 * ln(1 + letters), fitted by minimizing log loss on the validation windows (lengths 10 to 100). Reliability on validation windows, bins of predicted confidence (mean confidence / accuracy): 7.5/5.9, 15.4/16.4, 25.0/25.8, 35.1/37.8, 45.0/49.2, 55.0/56.6, 64.9/67.7, 75.0/76.4, 85.5/88.5, 99.3/99.3 percent. The model is slightly under-confident in the middle and well calibrated at the top.
8. Mixed text (`DetectSpans`): words are grouped into runs by script group. In a run, the four best languages of the whole run are the states of a Viterbi pass over the words; the emission of a word is its score for each state, a language switch costs a fixed penalty (20 nats, chosen on validation text; smaller values split text into many one-word spans). Spans are made from the state path and neighbours with the same language are merged. The confidence of a span is the softmax confidence of its language over all candidates of the script for the span text.
9. Model file: see the comment of `Model` for the layout. Magic `GLSA`, version 1. Loaded lazily, once, thread-safe; the embedded resource is read into one array of about 1.7 MB.

## Tuning notes

Tuned on validation lines only: bucket bits (14: 0.8 MB, 96.4% at 100 chars; 15: 1.7 MB, 98 to 99%; 16: 3.3 MB, +0.5%), 4 or 8 bit values (no gain from 8), grams kept per order, unseen margin (0.5 to 2.5, flat), order weights (flat), minimum count (2 vs 3: 2 better), the switch penalty (3 to 30) and the confidence temperature.

## Rebuilding

```
dotnet run -c Release --project tools/Glossa.Train -- fetch
dotnet run -c Release --project tools/Glossa.Train -- train        # writes src/Glossa/Models/glossa.bin
dotnet run -c Release --project tools/Glossa.Train -- tune "bits=15" "bits=14"   # validation accuracy for settings
dotnet run -c Release --project tools/Glossa.Train -- calibrate bits=15
dotnet run -c Release --project tools/Glossa.Eval -- report        # writes docs/ACCURACY.md
```
