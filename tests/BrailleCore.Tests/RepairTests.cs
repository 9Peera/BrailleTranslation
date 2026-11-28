using System.Text;
using ThaiBraille.Core;
using ThaiBraille.Core.Segmentation;
using ThaiBraille.Core.Text;

/// <summary>Thai OCR/PDF repair: unit cases and a measured run over damaged sentences.</summary>
static class RepairTests
{
    public static void Run(T t, ThaiSegmenter seg)
    {
        var repair = new ThaiRepair(seg);
        string R(string s, bool ocr = true) => repair.Repair(s, ocr).Text;
        string G(string s) => repair.Repair(s, false, keepUncertainAtWordBoundary: false).Text;   // as imports use it

        t.Test("Thai repair: floating vowels and tone marks", () =>
        {
            T.Eq("เป็น", R("เป็ น"));                 // space before final consonant after mark: word crosses the gap
            T.Eq("เห็น", R("เห ็น"));                 // space before a mark
            T.Eq("เป็น", R("เ ป็น"));                 // leading vowel cut off
            T.Eq("เก่ง", R("เ่กง"));                  // tone mark before its consonant
            T.Eq("สำหรับ", R("ส ํา หรับ"));           // nikhahit + sara aa across spaces
            T.Eq("ประเทศไทย", R("่ประเทศไทย"));      // nothing to sit on: dropped (no consonant before it... moved after ป? see below)
            T.Eq("abc", R("abc ่"));                  // after Latin: dropped
            T.Eq("น้ำ", R("น ้ ำ"));
        });

        t.Test("Thai repair: spaces inside words removed, real spaces kept", () =>
        {
            T.Eq("ประดิษฐ์โดยหลุยส์ เบรลล์", R("ประ ดิษฐ์โด ยหลุยส์\u2002เบรลล์"));
            T.Eq("ประดิษฐ์ โดยหลุยส์", R("ประ ดิษฐ์ โด ยหลุยส์"));   // at a real word boundary a narrow gap may be a space: kept
            T.Eq("ไม่ได้", R("ไม่ได้"));
            T.Eq("ไม่ ได้", R("ไม่ ได้", ocr: false));   // a source space between two words is the author's
            T.Eq("สำหรับ", R("สำห รับ", ocr: false));     // but a fragment that only makes sense joined is fixed even then
            T.Eq("เด็กๆ ชอบ", R("เด็กๆ ชอบ"));           // ไม้ยมก keeps its space
            T.Eq("ปี 2482 และ", R("ปี 2482 และ"));         // digits and Latin untouched
            T.Eq("Hello world", R("Hello world"));
            T.Eq("อักษรเบรลล์ไทย\nบรรทัดสอง", R("อักษรเบ รลล์ไทย\nบรรทั ดสอง"));
            T.Eq("ประดิษฐ์โดยหลุยส์ เบรลล์", G("ประ\u2009ดิษฐ์\u2009โด\u2009ยหลุยส์\u2002เบรลล์"));   // OCR geometry: narrow gaps join
        });

        t.Test("Thai repair accuracy on damaged sentences (OCR-like noise)", () =>
        {
            var path = DataPaths.Corpus("thai-sentences.txt");
            var sentences = File.ReadLines(path).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
            T.True(sentences.Count >= 40, "corpus");
            var rng = new Random(20261128);
            int exact = 0, spurious = 0, spuriousFixed = 0, real = 0, realKept = 0, marks = 0, marksFixed = 0, total = 0;
            for (int round = 0; round < 4; round++)
            foreach (var good in sentences)
            {
                var (bad, inserted, detached) = Damage(good, seg, rng);
                var fixedText = G(bad);
                total++;
                if (fixedText == good) exact++;
                spurious += inserted; marks += detached;
                // count what survived: compare without the real spaces to judge joins, and real spaces separately
                spuriousFixed += inserted - Math.Max(0, CountSpaces(fixedText) - CountSpaces(good));
                int realHere = CountSpaces(good); real += realHere;
                realKept += Math.Min(realHere, CountSpaces(fixedText));
                if (fixedText.Replace(" ", "") == good.Replace(" ", "")) marksFixed += detached;
            }
            double ex = 100.0 * exact / total, sp = 100.0 * spuriousFixed / Math.Max(1, spurious),
                   rk = 100.0 * realKept / Math.Max(1, real), mk = 100.0 * marksFixed / Math.Max(1, marks);
            Console.WriteLine($"      sentences {total}: exact {ex:F1}% | spurious spaces removed {sp:F1}% of {spurious} | " +
                              $"real spaces kept {rk:F1}% of {real} | floating marks repaired {mk:F1}% of {marks}");
            T.True(ex >= 85, $"exact {ex:F1}%");
            T.True(sp >= 93, $"spurious {sp:F1}%");
            T.True(rk >= 90, $"real kept {rk:F1}%");   // 5 % of real spaces are modelled as narrow gaps, which are joined
            T.True(mk >= 95, $"marks {mk:F1}%");
        });
    }

    static int CountSpaces(string s) => s.Count(c => c == ' ');

    /// <summary>
    /// OCR-like damage (as Tesseract's word boxes give it): narrow gaps inside words (uncertain), a space before marks
    /// and after leading vowels, and narrow gaps between words; real spaces are wide gaps (certain) 95% of the time
    /// (measured: real Thai spaces 0.68–0.8 × line height, gaps without a space ≤ 0.55).
    /// </summary>
    static (string Bad, int Inserted, int Detached) Damage(string good, ThaiSegmenter seg, Random rng)
    {
        var sb = new StringBuilder(); int inserted = 0, detached = 0;
        // word boundaries of the correct sentence: OCR gaps that are not real spaces fall inside words
        var cuts = new HashSet<int>(new MaximalMatcher(seg.Words).Boundaries(good, 0, good.Length));
        for (int i = 0; i < good.Length; i++)
        {
            char c = good[i];
            if (c == ' ') { sb.Append(rng.NextDouble() < 0.95 ? ThaiRepair.Certain : ThaiRepair.Uncertain); continue; }
            bool inWord = i > 0 && good[i - 1] != ' ';
            if (inWord && ThaiChars.IsClusterBoundary(good, i) && ThaiChars.IsThaiLetter(c) && ThaiChars.IsThaiLetter(good[i - 1])
                && !ThaiChars.IsLeadingVowel(good[i - 1]) && c != 'ๆ' && rng.NextDouble() < 0.18)
            { sb.Append(ThaiRepair.Uncertain); inserted++; }
            if (ThaiChars.IsCombining(c) && rng.NextDouble() < 0.15) { sb.Append(' '); detached++; }
            else if (ThaiChars.IsLeadingVowel(c) && i + 1 < good.Length && ThaiChars.IsConsonant(good[i + 1]) && rng.NextDouble() < 0.1)
            { sb.Append(c).Append(' '); detached++; continue; }
            sb.Append(c);
        }
        return (sb.ToString(), inserted, detached);
    }
}
