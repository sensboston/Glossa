using System;
using System.Collections.Generic;

namespace Glossa;

/// <summary>The built-in table of languages. Order is the order of the language ids in the model file.</summary>
internal static class LanguageTable
{
    // code|ISO 639-1|ISO 639-3|English name|scripts (ISO 15924, comma separated)
    private const string Data = """
afr|af|afr|Afrikaans|Latn
amh|am|amh|Amharic|Ethi
ara|ar|ara|Arabic|Arab
asm|as|asm|Assamese|Beng
aze|az|aze|Azerbaijani|Latn
aze_cyrl|az|aze|Azerbaijani (Cyrillic)|Cyrl
bel|be|bel|Belarusian|Cyrl
ben|bn|ben|Bengali|Beng
bih|bh|bih|Bihari|Deva
bod|bo|bod|Tibetan|Tibt
bos|bs|bos|Bosnian|Latn
bre|br|bre|Breton|Latn
bul|bg|bul|Bulgarian|Cyrl
cat|ca|cat|Catalan|Latn
ceb||ceb|Cebuano|Latn
ces|cs|ces|Czech|Latn
chi_sim|zh|zho|Chinese (Simplified)|Hani
chi_tra|zh|zho|Chinese (Traditional)|Hani
chr||chr|Cherokee|Cher
cos|co|cos|Corsican|Latn
cym|cy|cym|Welsh|Latn
dan|da|dan|Danish|Latn
deu|de|deu|German|Latn
div|dv|div|Dhivehi|Thaa
dzo|dz|dzo|Dzongkha|Tibt
ell|el|ell|Greek|Grek
eng|en|eng|English|Latn
epo|eo|epo|Esperanto|Latn
est|et|est|Estonian|Latn
eus|eu|eus|Basque|Latn
fao|fo|fao|Faroese|Latn
fas|fa|fas|Persian|Arab
fil||fil|Filipino|Latn
fin|fi|fin|Finnish|Latn
fra|fr|fra|French|Latn
fry|fy|fry|Western Frisian|Latn
gla|gd|gla|Scottish Gaelic|Latn
gle|ga|gle|Irish|Latn
glg|gl|glg|Galician|Latn
grc||grc|Ancient Greek|Grek
guj|gu|guj|Gujarati|Gujr
hat|ht|hat|Haitian Creole|Latn
heb|he|heb|Hebrew|Hebr
hin|hi|hin|Hindi|Deva
hrv|hr|hrv|Croatian|Latn
hun|hu|hun|Hungarian|Latn
hye|hy|hye|Armenian|Armn
iku|iu|iku|Inuktitut|Cans
ind|id|ind|Indonesian|Latn
isl|is|isl|Icelandic|Latn
ita|it|ita|Italian|Latn
jav|jv|jav|Javanese|Latn
jpn|ja|jpn|Japanese|Hani,Hira,Kana
kan|kn|kan|Kannada|Knda
kat|ka|kat|Georgian|Geor
kaz|kk|kaz|Kazakh|Cyrl
khm|km|khm|Khmer|Khmr
kir|ky|kir|Kyrgyz|Cyrl
kmr|ku|kmr|Kurdish (Kurmanji)|Latn
kor|ko|kor|Korean|Hang,Hani
kur|ku|ckb|Kurdish (Sorani)|Arab
lao|lo|lao|Lao|Laoo
lat|la|lat|Latin|Latn
lav|lv|lav|Latvian|Latn
lit|lt|lit|Lithuanian|Latn
ltz|lb|ltz|Luxembourgish|Latn
mal|ml|mal|Malayalam|Mlym
mar|mr|mar|Marathi|Deva
mkd|mk|mkd|Macedonian|Cyrl
mlt|mt|mlt|Maltese|Latn
mon|mn|mon|Mongolian|Cyrl
mri|mi|mri|Maori|Latn
msa|ms|msa|Malay|Latn
mya|my|mya|Burmese|Mymr
nep|ne|nep|Nepali|Deva
nld|nl|nld|Dutch|Latn
nor|no|nor|Norwegian|Latn
oci|oc|oci|Occitan|Latn
ori|or|ori|Odia|Orya
pan|pa|pan|Punjabi|Guru
pol|pl|pol|Polish|Latn
por|pt|por|Portuguese|Latn
pus|ps|pus|Pashto|Arab
que|qu|que|Quechua|Latn
ron|ro|ron|Romanian|Latn
rus|ru|rus|Russian|Cyrl
san|sa|san|Sanskrit|Deva
sin|si|sin|Sinhala|Sinh
slk|sk|slk|Slovak|Latn
slv|sl|slv|Slovenian|Latn
snd|sd|snd|Sindhi|Arab
spa|es|spa|Spanish|Latn
sqi|sq|sqi|Albanian|Latn
srp|sr|srp|Serbian|Cyrl
srp_latn|sr|srp|Serbian (Latin)|Latn
sun|su|sun|Sundanese|Latn
swa|sw|swa|Swahili|Latn
swe|sv|swe|Swedish|Latn
syr||syr|Syriac|Syrc
tam|ta|tam|Tamil|Taml
tat|tt|tat|Tatar|Cyrl
tel|te|tel|Telugu|Telu
tgk|tg|tgk|Tajik|Cyrl
tgl|tl|tgl|Tagalog|Latn
tha|th|tha|Thai|Thai
tir|ti|tir|Tigrinya|Ethi
ton|to|ton|Tongan|Latn
tur|tr|tur|Turkish|Latn
uig|ug|uig|Uyghur|Arab
ukr|uk|ukr|Ukrainian|Cyrl
urd|ur|urd|Urdu|Arab
uzb|uz|uzb|Uzbek|Latn
uzb_cyrl|uz|uzb|Uzbek (Cyrillic)|Cyrl
vie|vi|vie|Vietnamese|Latn
yid|yi|yid|Yiddish|Hebr
yor|yo|yor|Yoruba|Latn
""";

    private static LanguageInfo[]? s_all;

    /// <summary>All languages, in model order.</summary>
    public static LanguageInfo[] All => s_all ??= Parse();

    private static LanguageInfo[] Parse()
    {
        var list = new List<LanguageInfo>(128);
        foreach (string raw in Data.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            string[] f = line.Split('|');
            if (f.Length != 5) throw new InvalidOperationException("Bad language table line: " + line);
            list.Add(new LanguageInfo(f[0], f[1].Length == 0 ? null : f[1], f[2], f[3], Array.AsReadOnly(f[4].Split(','))));
        }
        return list.ToArray();
    }
}
