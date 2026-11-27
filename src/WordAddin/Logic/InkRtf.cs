#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ThaiBraille.WordAddin.Logic
{
    /// <summary>One braille line for ink print: the cells and the source text it came from.</summary>
    public sealed class InkLine
    {
        public string Cells = "";
        public string Text = "";
        public bool IsPageNumber;
    }

    /// <summary>
    /// Builds an RTF file that shows braille as Unicode braille for a regular printer, one braille page per
    /// printed page, optionally with the print text under each line (interline) for sighted teachers.
    /// Word opens it in one call, which is much faster than formatting paragraphs through COM.
    /// </summary>
    public static class InkRtf
    {
        public const string BrailleFont = "Segoe UI Symbol";
        public const string TextFont = "Tahoma";

        public static string Build(IList<IList<InkLine>> pages, double paperWmm, double paperHmm, bool interline,
            double braillePt = 0, double textPt = 10, string title = null)
        {
            if (braillePt <= 0) braillePt = interline ? 16 : 20;
            var ci = CultureInfo.InvariantCulture;
            int Twips(double mm) => (int)Math.Round(mm / 25.4 * 1440);
            var sb = new StringBuilder();
            sb.Append(@"{\rtf1\ansi\ansicpg1252\deff0\uc1");
            sb.Append(@"{\fonttbl{\f0\fnil\fcharset0 ").Append(BrailleFont).Append(@";}{\f1\fswiss\fcharset222 ").Append(TextFont).Append(";}}");
            sb.Append(@"{\colortbl;\red90\green90\blue90;}");
            if (!string.IsNullOrEmpty(title)) { sb.Append(@"{\info{\title "); Escape(sb, title); sb.Append("}}"); }
            sb.AppendFormat(ci, @"\paperw{0}\paperh{1}\margl{2}\margr{2}\margt{2}\margb{2}", Twips(paperWmm), Twips(paperHmm), Twips(12.7));
            if (paperWmm > paperHmm) sb.Append(@"\landscape");
            sb.Append('\n');
            int bfs = (int)Math.Round(braillePt * 2), tfs = (int)Math.Round(textPt * 2);
            for (int pi = 0; pi < pages.Count; pi++)
            {
                if (pi > 0) sb.Append(@"\page").Append('\n');
                foreach (var line in pages[pi])
                {
                    sb.Append(@"\pard\plain\sb0\sa0\f0\lang1033\fs").Append(bfs.ToString(ci)).Append(' ');
                    Escape(sb, line.Cells ?? "");
                    sb.Append(@"\par").Append('\n');
                    if (interline && !line.IsPageNumber && !string.IsNullOrEmpty(line.Text))
                    {
                        sb.Append(@"\pard\plain\sb0\sa60\f1\lang1054\cf1\fs").Append(tfs.ToString(ci)).Append(' ');
                        Escape(sb, line.Text);
                        sb.Append(@"\par").Append('\n');
                    }
                }
            }
            sb.Append('}');
            return sb.ToString();
        }

        /// <summary>RTF escaping; non-ASCII as \uN? (signed 16-bit), one fallback char (\uc1).</summary>
        public static void Escape(StringBuilder sb, string s)
        {
            foreach (var ch in s)
            {
                if (ch == '\\' || ch == '{' || ch == '}') sb.Append('\\').Append(ch);
                else if (ch == '\n' || ch == '\r') sb.Append(@"\line ");
                else if (ch == '\t') sb.Append(@"\tab ");
                else if (ch < 0x20) continue;
                else if (ch < 0x80) sb.Append(ch);
                else sb.Append(@"\u").Append(((short)ch).ToString(CultureInfo.InvariantCulture)).Append('?');
            }
        }
    }
}
