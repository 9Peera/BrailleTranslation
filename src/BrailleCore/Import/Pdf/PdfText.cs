using System.Text;

namespace ThaiBraille.Core.Import.Pdf;

public sealed class TextRun
{
    public double X, Y, EndX, Size;
    public string Text = "";
}

public sealed class PageImage
{
    public double Area;
    public PdfStream Stream = null!;
}

/// <summary>Runs a page's content stream: text runs with positions and the images drawn.</summary>
public sealed class PdfPageReader
{
    private readonly PdfDocument _doc;
    private readonly Dictionary<PdfDict, PdfFont> _fonts = new(ReferenceEqualityComparer.Instance);
    public readonly List<TextRun> Runs = new();
    public readonly List<PageImage> Images = new();

    public PdfPageReader(PdfDocument doc) { _doc = doc; }

    private struct M
    {
        public double A, B, C, D, E, F;
        public static M Identity => new() { A = 1, D = 1 };
        public static M Mul(M x, M y) => new()
        {
            A = x.A * y.A + x.B * y.C, B = x.A * y.B + x.B * y.D,
            C = x.C * y.A + x.D * y.C, D = x.C * y.B + x.D * y.D,
            E = x.E * y.A + x.F * y.C + y.E, F = x.E * y.B + x.F * y.D + y.F,
        };
    }

    private sealed class State
    {
        public M Ctm = M.Identity;
        public PdfFont? Font; public double Size = 12, Tc, Tw, Th = 1, TL;
        public State Clone() => (State)MemberwiseClone();
    }

    public void Read(PdfPage page)
    {
        Run(_doc.Contents(page), page.Resources, M.Identity, 0);
    }

    private PdfFont FontFor(PdfDict resources, string name)
    {
        var fonts = _doc.Resolve(resources.Get("Font")) as PdfDict;
        var fd = _doc.Resolve(fonts?.Get(name)) as PdfDict;
        if (fd == null) return new PdfFont();
        if (!_fonts.TryGetValue(fd, out var f)) _fonts[fd] = f = PdfFont.Load(fd, _doc);
        return f;
    }

    private void Run(byte[] content, PdfDict resources, M baseCtm, int depth)
    {
        if (depth > 12) return;
        var lx = new PdfLexer(content);
        var ops = new List<object?>();
        var st = new State { Ctm = baseCtm };
        var stack = new Stack<State>();
        M tm = M.Identity, tlm = M.Identity;

        double Num(int i) => i < ops.Count && ops[i] is double d ? d : 0;
        // Marked content: /Span <</ActualText (...)>> BDC … EMC replaces the glyphs' text (Thai clusters, ligatures).
        var marked = new Stack<(string? Actual, int FirstRun)>();

        void Show(byte[] bytes)
        {
            var font = st.Font ?? new PdfFont();
            var trm = M.Mul(new M { A = st.Size * st.Th, D = st.Size, F = 0 }, M.Mul(tm, st.Ctm));
            double size = Math.Sqrt(Math.Abs(trm.C * trm.C + trm.D * trm.D));
            var start = M.Mul(tm, st.Ctm);
            var sb = new StringBuilder();
            double adv = 0;
            foreach (var (code, len) in font.Codes(bytes))
            {
                sb.Append(font.Text(code, len));
                double w = font.Width(code, len) / 1000.0 * st.Size + st.Tc;
                if (len == 1 && code == 32) w += st.Tw;
                adv += w * st.Th;
            }
            tm = M.Mul(new M { A = 1, D = 1, E = adv }, tm);
            var end = M.Mul(tm, st.Ctm);
            var text = sb.ToString();
            if (text.Length == 0) return;
            Runs.Add(new TextRun { X = start.E, Y = start.F, EndX = end.E, Size = size <= 0 ? st.Size : size, Text = text });
        }

        while (true)
        {
            var t = lx.Next(content: true);
            if (t == null && lx.End) break;
            if (t is not PdfOperator op) { ops.Add(t); continue; }
            switch (op.Op)
            {
                case "q": stack.Push(st.Clone()); break;
                case "Q": if (stack.Count > 0) st = stack.Pop(); break;
                case "cm": st.Ctm = M.Mul(new M { A = Num(0), B = Num(1), C = Num(2), D = Num(3), E = Num(4), F = Num(5) }, st.Ctm); break;
                case "BT": tm = tlm = M.Identity; break;
                case "Tf":
                    if (ops.Count >= 2 && ops[0] is PdfName fn) { st.Font = FontFor(resources, fn.Value); st.Size = Num(1); }
                    break;
                case "Tc": st.Tc = Num(0); break;
                case "Tw": st.Tw = Num(0); break;
                case "Tz": st.Th = Num(0) / 100.0; break;
                case "TL": st.TL = Num(0); break;
                case "Td": tlm = M.Mul(new M { A = 1, D = 1, E = Num(0), F = Num(1) }, tlm); tm = tlm; break;
                case "TD": st.TL = -Num(1); tlm = M.Mul(new M { A = 1, D = 1, E = Num(0), F = Num(1) }, tlm); tm = tlm; break;
                case "Tm": tlm = tm = new M { A = Num(0), B = Num(1), C = Num(2), D = Num(3), E = Num(4), F = Num(5) }; break;
                case "T*": tlm = M.Mul(new M { A = 1, D = 1, F = -st.TL }, tlm); tm = tlm; break;
                case "Tj": if (ops.Count > 0 && ops[^1] is PdfString s) Show(s.Bytes); break;
                case "'":
                    tlm = M.Mul(new M { A = 1, D = 1, F = -st.TL }, tlm); tm = tlm;
                    if (ops.Count > 0 && ops[^1] is PdfString s1) Show(s1.Bytes);
                    break;
                case "\"":
                    st.Tw = Num(0); st.Tc = Num(1);
                    tlm = M.Mul(new M { A = 1, D = 1, F = -st.TL }, tlm); tm = tlm;
                    if (ops.Count > 0 && ops[^1] is PdfString s2) Show(s2.Bytes);
                    break;
                case "TJ":
                    if (ops.Count > 0 && ops[^1] is PdfArray arr)
                        foreach (var x in arr)
                        {
                            if (x is PdfString xs) Show(xs.Bytes);
                            else if (x is double adj)
                            {
                                double dx = -adj / 1000.0 * st.Size * st.Th;
                                if (adj < -250 && Runs.Count > 0)   // a kerning gap wide enough to be a space (narrow ones: maybe)
                                    Runs[^1].Text += adj < -450 ? " " : ThaiBraille.Core.Text.ThaiRepair.Uncertain.ToString();
                                tm = M.Mul(new M { A = 1, D = 1, E = dx }, tm);
                            }
                        }
                    break;
                case "Do":
                    if (ops.Count > 0 && ops[0] is PdfName xn)
                    {
                        var xobjs = _doc.Resolve(resources.Get("XObject")) as PdfDict;
                        if (_doc.Resolve(xobjs?.Get(xn.Value)) is PdfStream xs2)
                        {
                            var sub = (_doc.Resolve(xs2.Dict.Get("Subtype")) as PdfName)?.Value;
                            if (sub == "Image")
                                Images.Add(new PageImage { Stream = xs2, Area = Math.Abs(st.Ctm.A * st.Ctm.D - st.Ctm.B * st.Ctm.C) });
                            else if (sub == "Form")
                            {
                                var fm = M.Identity;
                                if (_doc.Resolve(xs2.Dict.Get("Matrix")) is PdfArray ma && ma.Count == 6)
                                    fm = new M { A = D(ma[0]), B = D(ma[1]), C = D(ma[2]), D = D(ma[3]), E = D(ma[4]), F = D(ma[5]) };
                                var res = _doc.Resolve(xs2.Dict.Get("Resources")) as PdfDict ?? resources;
                                try { Run(PdfFilters.Decode(xs2, _doc.Resolve, out _, out _), res, M.Mul(fm, st.Ctm), depth + 1); } catch { }
                            }
                        }
                    }
                    break;
                case "BMC": marked.Push((null, Runs.Count)); break;
                case "BDC":
                {
                    string? actual = null;
                    var props = ops.Count >= 2 ? ops[1] : null;
                    if (props is PdfName pn) props = _doc.Resolve((_doc.Resolve(resources.Get("Properties")) as PdfDict)?.Get(pn.Value));
                    if (_doc.Resolve(props) is PdfDict pd && _doc.Resolve(pd.Get("ActualText")) is PdfString at) actual = PdfDocument.PdfTextString(at.Bytes);
                    marked.Push((actual, Runs.Count));
                    break;
                }
                case "EMC":
                    if (marked.Count > 0)
                    {
                        var (actual, first) = marked.Pop();
                        if (actual != null && first <= Runs.Count)
                        {
                            if (first < Runs.Count)
                            {
                                var r0 = Runs[first]; var rl = Runs[^1];
                                var merged = new TextRun { X = r0.X, Y = r0.Y, Size = r0.Size, EndX = rl.EndX, Text = actual };
                                Runs.RemoveRange(first, Runs.Count - first);
                                Runs.Add(merged);
                            }
                            else if (Runs.Count > 0 && actual.Length > 0) Runs[^1].Text += actual;
                        }
                    }
                    break;
                case "BI":
                    // inline image: skip parameters up to ID and the binary data up to EI
                    while (true) { var p = lx.Next(content: true); if (p == null || p is PdfOperator po && po.Op == "ID") break; }
                    lx.SkipInlineImage();
                    break;
            }
            ops.Clear();
        }
    }

    private double D(object? o) => _doc.Resolve(o) as double? ?? 0;
}

/// <summary>Turns positioned runs into paragraphs (content-stream order, which follows reading order in most PDFs).</summary>
public static class PdfLayout
{
    private static bool IsThai(char c) => c >= '฀' && c <= '๿' || c >= '' && c <= '';
    private static bool IsMark(char c) => c == 'ั' || (c >= 'ิ' && c <= 'ฺ') || (c >= '็' && c <= '๎') || (c >= '' && c <= '');

    private sealed class Line { public StringBuilder Text = new(); public double Y, Size, MaxSize, X0, X1; }

    public static string Paragraphs(List<TextRun> runs)
    {
        var lines = new List<Line>();
        Line? cur = null; double lastEnd = 0;
        foreach (var r in runs)
        {
            var text = r.Text.Replace(' ', ' ');
            if (text.Trim().Length == 0 && text.IndexOf(ThaiBraille.Core.Text.ThaiRepair.Uncertain) < 0 && cur != null) { if (cur.Text.Length > 0 && cur.Text[^1] != ' ') cur.Text.Append(' '); lastEnd = r.EndX; continue; }
            bool newLine = cur == null || Math.Abs(r.Y - cur.Y) > Math.Max(cur.Size, r.Size) * 0.5;
            if (newLine && cur != null && text.Length > 0 && IsMark(text[0]) && Math.Abs(r.Y - cur.Y) < Math.Max(cur.Size, r.Size) * 1.2)
                newLine = false;   // a tone mark or vowel placed above/below its consonant
            if (newLine)
            {
                cur = new Line { Y = r.Y, Size = r.Size, MaxSize = r.Size, X0 = r.X };
                lines.Add(cur);
            }
            else if (cur!.Text.Length > 0 && cur.Text[^1] != ' ' && text.Length > 0 && !IsMark(text[0]) && text[0] != ' ')
            {
                double gap = r.X - lastEnd;
                // a gap between glyph runs: wide = a space, narrow = maybe (ThaiRepair decides with the dictionary)
                if (gap > r.Size * 0.45 || gap < -r.Size * 2) cur.Text.Append(' ');
                else if (gap > r.Size * 0.22) cur.Text.Append(ThaiBraille.Core.Text.ThaiRepair.Uncertain);
            }
            cur.Text.Append(text);
            cur.MaxSize = Math.Max(cur.MaxSize, r.Size);
            if (text.Trim().Length > 0) cur.X1 = Math.Max(cur.X1, r.EndX);
            lastEnd = r.EndX;
        }
        if (lines.Count == 0) return "";

        // body size = most common line size; line pitch = median distance between consecutive lines
        double body = lines.GroupBy(l => Math.Round(l.Size)).OrderByDescending(g => g.Sum(l => l.Text.Length)).First().Key;
        var gaps = new List<double>();
        for (int i = 1; i < lines.Count; i++) { var g = lines[i - 1].Y - lines[i].Y; if (g > 0 && g < body * 4) gaps.Add(g); }
        gaps.Sort();
        double pitch = gaps.Count > 0 ? gaps[gaps.Count / 2] : body * 1.2;
        double left = lines.Where(l => Math.Round(l.Size) == body).Select(l => l.X0).DefaultIfEmpty(0).Min();
        var rights = lines.Where(l => Math.Round(l.Size) == body).Select(l => l.X1).OrderBy(x => x).ToList();
        double right = rights.Count > 0 ? rights[(int)(rights.Count * 0.9)] : 0;

        var tb = new StringBuilder();
        var para = new StringBuilder();
        int paraHeading = 0;
        void Flush()
        {
            var p = Collapse(para.ToString());
            if (p.Length > 0)
            {
                if (paraHeading > 0) tb.Append('#', paraHeading).Append(' ');
                tb.Append(p).Append('\n');
            }
            para.Clear(); paraHeading = 0;
        }
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            var text = l.Text.ToString().Trim();
            if (text.Length == 0) continue;
            int heading = l.MaxSize >= body * 1.7 ? 1 : l.MaxSize >= body * 1.3 ? 2 : l.MaxSize >= body * 1.1 ? 3 : 0;
            bool breakBefore = i == 0 || heading != paraHeading;
            if (i > 0 && !breakBefore)
            {
                var prev = lines[i - 1];
                double gap = prev.Y - l.Y;
                if (gap > pitch * 1.45 || gap < 0) breakBefore = true;                       // blank line or column jump
                else if (l.X0 > left + body * 1.5 && heading == 0) breakBefore = true;       // indented first line
                else if (rights.Count >= 3 && prev.X1 < right - body * 5) breakBefore = true;   // previous line ended well short of the margin
                else if (EndsSentence(prev.Text.ToString()) && prev.Text.Length < 0.6 * AvgLen(lines)) breakBefore = true;
            }
            if (breakBefore) { Flush(); paraHeading = heading; }
            else if (para.Length > 0)
            {
                char a = para[para.Length - 1], b = text[0];
                bool prevSpace = i > 0 && lines[i - 1].Text.Length > 0 && lines[i - 1].Text[^1] == ' ';
                if (a == '-' && char.IsLetter(b) && para.Length > 1 && char.IsLetter(para[para.Length - 2])) para.Length--;   // hyphenated word
                else if (prevSpace || !(IsThai(a) && IsThai(b))) para.Append(' ');            // Thai lines join without a space unless one was there
            }
            para.Append(text);
        }
        Flush();
        return tb.ToString().TrimEnd('\n');
    }

    private static double AvgLen(List<Line> lines) => lines.Count == 0 ? 0 : lines.Average(x => (double)x.Text.Length);

    private static bool EndsSentence(string s)
    {
        s = s.TrimEnd();
        return s.Length > 0 && (".:!?ฯๆ๚๛)\"".IndexOf(s[^1]) >= 0);
    }

    private static string Collapse(string s)
    {
        var sb = new StringBuilder(s.Length); bool space = false;
        foreach (var c in s)
        {
            if (c == ThaiBraille.Core.Text.ThaiRepair.Uncertain) { if (!space && sb.Length > 0 && sb[^1] != c) sb.Append(c); continue; }
            if (char.IsWhiteSpace(c)) { if (sb.Length > 0 && sb[^1] == ThaiBraille.Core.Text.ThaiRepair.Uncertain) sb.Length--; space = sb.Length > 0; continue; }
            if (space) { sb.Append(' '); space = false; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>True when extracted text is unusable (no letters, or mostly unknown glyphs): the page needs OCR.</summary>
    public static bool LooksGarbled(string text)
    {
        if (text.Length == 0) return true;
        int letters = 0, bad = 0;
        foreach (var c in text)
        {
            if (char.IsLetter(c) || IsThai(c)) letters++;
            else if (c == '�' || (c < 0x20 && c != '\n') || (c >= '' && c <= '' && !(c >= '' && c <= ''))) bad++;
        }
        return letters < 3 || bad > letters / 4;
    }
}
