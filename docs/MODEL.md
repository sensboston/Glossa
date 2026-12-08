# Model, training data and method

## Data

Two training sources are mixed (probability = 0.7 x natural + 0.3 x word lists for the languages that have both):

- **Leipzig Corpora Collection** (CC BY 4.0): one corpus per language (95 languages), `Glossa.Train fetch-leipzig`, list in `tools/Glossa.Train/leipzig.txt`. 300K sentences for the confusable groups (hrv/bos/srp, msa/ind, dan/nor/swe, spa/por/glg/cat, ces/slk, rus/ukr/bel/bul, ell), 100K otherwise (fewer where the collection has only 10K or 30K), newest Wikipedia / mixed / web corpus, news only for Pashto. The corpus names are in THIRD-PARTY-NOTICES.txt. Only `*-sentences.txt` is kept (2.4 GB downloaded, 1.8 GB kept). The Leipzig corpora were found by probing the download host (it has no listing; the REST API lists only 104 corpora and has no Croatian, for example). Lacking Leipzig corpora: chi_sim, chi_tra (the collection's Chinese is mixed script), aze_cyrl, uzb_cyrl, kmr, lao, khm, mya, gla, grc, syr, tir, ton, iku, bod, dzo, chr (langdata only). Serbian in Latin script is made from the Serbian Cyrillic corpus by letter-for-letter transliteration.
- **langdata** as before (coverage, and the languages Leipzig lacks).
- Leipzig split per language, fixed seed: 80% fit, 10% validation (all tuning), 10% test (`data/test_leipzig`, only used for the report).
- **Tatoeba** (`Glossa.Train fetch-tatoeba`, CC BY 2.0 FR) is test data only and never read by the training or tuning code paths.

## Data (langdata)

- Source: the `*.training_text` files of `tesseract-ocr/langdata_lstm`, commit `07930fd9f246622c26eb5de794d9212ceac432d3` (Apache-2.0).
  Only the first 3 MB of each file is used (HTTP Range request, cut at the last newline). Command: `dotnet run -c Release --project tools/Glossa.Train -- fetch`. Files go to `data/raw/<code>.txt` (git-ignored).
- The texts are not sentences. They are lists of words in random order, with random capitalization and web noise (numbers, markup, foreign words, brand names). That has consequences:
  - Word-to-word statistics are meaningless, so n-grams never cross a word (a gram may include the space before and after a word as a boundary marker, nothing more).
  - The held-out accuracy in `ACCURACY.md` is measured on the same kind of text. It says how well the model recognizes this distribution; the hand-written sentences in the unit tests and in `ACCURACY.md` ("Natural sentences") are the independent check.
- Split per language: lines shuffled with a fixed seed (`Corpus.Seed`), then 80% fit, 10% validation (all tuning), 10% test (`data/test/<code>.txt`, only used for the report). The shipped model is trained on the first 90% (fit + validation); the test lines are never used.
- Cleaning: for Modern Greek (`ell`) words that contain polytonic letters (U+1F00..U+1FFF) are dropped. In the first 3 MB of `ell` more than 90% of the words are polytonic, and without this step `ell` and `grc` cannot be told apart. With the Leipzig Greek corpus mixed in (300K sentences), modern Greek prose is recognized (the hand-written Greek sentence is `ell`).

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
7. Confidence = softmax of the scores with temperature T = 0.35 + 3.25 * ln(1 + letters), fitted by minimizing log loss on the validation windows of both sources (lengths 10 to 100). On those windows the model is slightly under-confident in the middle (mean confidence 54.8% against 58.7% accuracy in the 50 to 60% bin, 15.7% against 17.1% in the 10 to 20% bin) and well calibrated at the top (99.4% against 99.4%).
8. Mixed text (`DetectSpans`): words are grouped into runs by script group. In a run, the four best languages of the whole run are the states of a Viterbi pass over the words; the emission of a word is its score for each state, a language switch costs a fixed penalty (20 nats, chosen on validation text; smaller values split text into many one-word spans). Spans are made from the state path and neighbours with the same language are merged. The confidence of a span is the softmax confidence of its language over all candidates of the script for the span text.
9. Model file: see the comment of `Model` for the layout. Magic `GLSA`, version 1. Loaded lazily, once, thread-safe; the embedded resource is read into one array of about 1.7 MB.

## Natural-text training and cross-word grams

The Leipzig sentences are counted line by line, the langdata lists as before. Mixing weight 0.7 was chosen on the validation lines (0.5 to 1.0 compared; 1.0 hurts the word-list validation text and the hand-written sentences, 0.5 gives up natural-text accuracy). The validation accuracy of Leipzig windows at 10 / 20 / 30 / 50 / 100 characters went from 63.4 / 78.2 / 84.8 / 89.3 / 92.0 (langdata only) to 71.4 / 85.9 / 91.8 / 95.6 / 97.5; the word-list validation text got slightly worse (99.2 to 98.7 at 100 characters), as expected.

Cross-word grams (3 to 5 characters with a space between two letters, three extra slots in the model, counted from the natural text only) were implemented and measured: on the validation windows they are a tie (97.6 against 97.5 at 100 characters, 71.3 against 71.4 at 10), 25% more grams to hash, and worse on the word lists. They are not used (`ModelParams.Cross` is false, the model flag is off), but the format and the code support them. On the 101 hand-written sentences cut to 30 characters they would give +3 points (98.9 against 95.8); that is a small, non-validation signal and was not used to decide.

Larger tables were measured too: one more bucket bit for the Latin group (and a smaller Cyrillic table) gives the model 2.5 MB and +0.2 to +0.7 points on validation; not taken, the model stays at 1.8 MB.

## Round 3 experiments (validation only)

All numbers are validation accuracy, macro average over languages, at 10 / 20 / 30 / 50 / 100 characters; "groups" are the restricted candidate sets on the Leipzig validation windows at 10 / 30 / 100 characters. Test splits and Tatoeba were not used for any decision here.

**E1, whole words.** Per language the N most frequent whole words (natural text mixed with the word lists, like the grams) go into a hashed table of 16-bit entries (4-bit quantized log probability, 12-bit key check), only in script groups with at least two languages. The score gets `ww x sum over words` (found: stored value, unseen: one common value, lowest stored word value minus `wd`). Words are only looked up for languages within 60 nats of the best n-gram score in their group; the others get the all-unseen value (23 instead of 40 microseconds per 100 characters, same accuracy).

| Setting | Size KB | langdata val | Leipzig val |
|---|---:|---|---|
| none (round 2) | 1771 | 64.9 / 81.7 / 89.7 / 95.9 / 98.7 | 71.4 / 85.8 / 91.8 / 95.5 / 97.5 |
| N=1000, ww=0.5 | 2057 | 65.4 / 82.2 / 90.2 / 96.0 / 98.8 | 72.0 / 86.3 / 92.2 / 95.7 / 97.6 |
| N=1000, ww=1 | 2057 | 65.6 / 82.4 / 90.4 / 96.1 / 98.8 | 72.5 / 86.6 / 92.6 / 95.9 / 97.6 |
| N=1000, ww=2 | 2057 | 66.1 / 82.9 / 90.7 / 96.4 / 99.0 | 73.3 / 87.3 / 93.0 / 96.0 / 97.7 |
| N=1000, ww=3 | 2057 | 66.3 / 83.2 / 91.0 / 96.6 / 99.0 | 73.4 / 87.6 / 93.1 / 96.0 / 97.9 |
| N=1000, ww=4 | 2057 | 66.6 / 83.4 / 91.2 / 96.6 / 99.1 | 73.5 / 87.8 / 93.2 / 96.1 / 98.0 |
| N=1000, ww=1, 8-bit values | 2057 | 65.6 / 82.4 / 90.4 / 96.1 / 98.8 | 72.4 / 86.6 / 92.6 / 95.9 / 97.6 |
| N=1500, ww=3 | 2193 | 66.6 / 83.4 / 91.2 / 96.7 / 99.1 | 74.0 / 88.0 / 93.3 / 96.1 / 97.9 |
| **N=1500, ww=3, wd=3** | 2193 | 67.1 / 83.8 / 91.4 / 96.7 / 99.2 | 74.0 / 88.2 / 93.4 / 96.2 / 98.0 |
| N=2000, ww=3, wd=3 | 2330 | 67.5 / 84.0 / 91.6 / 96.8 / 99.1 | 74.3 / 88.5 / 93.5 / 96.3 / 97.9 |
| N=3000, ww=1 | 2611 | 66.0 / 82.8 / 90.8 / 96.5 / 99.0 | 72.8 / 87.0 / 92.9 / 96.0 / 97.7 |

Kept: N=1500 (natural-text languages; 300 for languages with word lists only), ww=3, wd=3, 4-bit values. N=2000 is a little better but does not fit the size limit together with E2; more weight is better up to 3 to 4.

Restricted groups on Leipzig validation windows (10 / 30 / 100 characters):

| Group | none (round 2) | words (N=1500, ww=3, wd=3) |
|---|---|---|
| rus ukr bel bul srp | 75.3 / 95.7 / 99.7 | 76.3 / 95.3 / 99.7 |
| spa por glg cat | 55.0 / 86.7 / 99.2 | 57.1 / 90.8 / 100.0 |
| dan nor swe | 67.2 / 89.4 / 99.4 | 70.0 / 92.8 / 99.4 |
| ces slk | 79.2 / 96.7 / 100.0 | 78.3 / 95.8 / 100.0 |
| hrv srp_latn bos | 42.8 / 47.2 / 56.1 | 43.3 / 48.9 / 60.0 |
| msa ind | 52.5 / 61.7 / 75.8 | 54.2 / 65.8 / 83.3 |
| eng fra deu | 85.0 / 98.3 / 99.4 | 88.3 / 98.9 / 99.4 |

Words help most where whole function words differ (msa/ind +7.5 at 100 characters, spa/por/glg/cat +4 at 30, dan/nor/swe +3.4 at 30); the Cyrillic Slavic set and ces/slk were already near their ceiling on this data and did not move. hrv / srp_latn / bos stays at about 50%: the three corpora are one language to this model (see below).

**E2, Cyrillic table capacity.** 2^16 rows instead of 2^15 (4-bit, +193 KB) and 8-bit values at 2^15 rows (+229 KB) gave the same: rus group 78.0 / 95.7 / 100.0 and 78.3 / 95.3 / 99.7 against 76.3 / 95.3 / 99.7, all languages 74.1 / 88.3 / 93.4 / 96.2 / 98.0 against 74.0 / 88.2 / 93.4 / 96.2 / 98.0. Kept: 8-bit values for the Cyrillic group (collisions are not the limit, the quantization of close languages seems to be). It pays for its bytes only on that group at 10 characters (+2 points). Arabic was not changed (7 languages, no sign of a problem).

**E3, cross-word grams together with words.** 74.0 / 88.5 / 93.4 / 96.1 / 97.9 on Leipzig validation against 74.0 / 88.2 / 93.4 / 96.2 / 98.0 without; langdata validation 66.7 / 83.3 / 90.9 / 96.2 / 99.0 against 67.1 / 83.8 / 91.4 / 96.7 / 99.2; collisions 25.5% against 20.5%. A tie on natural text and worse on word lists: rejected again.

**E4, mixed-script lines.** The cause was not the new training or calibration: the n-gram score of a language is a sum of log probabilities of all grams; for a line in two scripts each language scores its own script's grams normally and the other script's grams at the unseen value, so the winner is the language whose scale (per-letter score on its own text: rus -31.3, eng -28.3, deu -29.1, ukr -31.6 nats in the final round-2 model, -32.0, -28.9, -30.2, -32.4 before) and letter count win, not the one with the larger share of letters. English has a 3 nats per letter advantage over Russian, so near-ties go to English. The per-letter scales moved by about 0.7 to 1 nat between the two models and the eval counted the line's majority language by characters including spaces, which is a weak proxy for letters; I did not separate how much of the 89.5% to 70% drop each of these caused, since the semantics were wrong either way. Now `Detect` scores only the languages of the script group with the most letters, which is the rule of `DetectShares`, and `DetectBest` of a mixed line agrees with the shares (unit test `MixedScriptTextGoesToTheLanguageWithMostLetters`).

**msa / ind data check.** 100K Leipzig sentences each (msa: Malay Wikipedia 2021, ind: Indonesian Wikipedia 2021). Per 1000 sentences, msa / ind: boleh 32.8 / 1.4, kerana 29.6 / 0.1, wang 3.4 / 0.3, pejabat 4.9 / 1.7, kerajaan 13.5 / 5.9; bisa 0.9 / 17.1, karena 1.2 / 38.8, uang 0.2 / 3.2, kantor 0.1 / 3.1. So the corpora are mostly clean and clearly different; the Indonesian markers appear in about 3% of the msa sentences (Malay Wikipedia has articles written in Indonesian; one of 12 random msa sentences shown was Indonesian). The corpus is a small part of the problem; the two languages share most of their vocabulary and most Tatoeba sentences have no marker word. Word features lifted the pair from 75.8% to 83.3% at 100 characters on validation.

**hrv / bos / srp_latn.** The validation accuracy of this group is about 50% at every length (56 to 60% at 100). The Leipzig Croatian and Bosnian Wikipedias are the same standard language to an n-gram model, and srp_latn is a transliteration of Serbian Cyrillic text. No feature of this kind can separate them; use a restricted candidate set that has only one of them.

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
