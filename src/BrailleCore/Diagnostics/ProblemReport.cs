using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using ThaiBraille.Core.Import.Ocr;
using ThaiBraille.Core.Native;

namespace ThaiBraille.Core.Diagnostics;

/// <summary>
/// Builds a problem report: what the user wrote, how to reach them, program versions, settings, the text and braille
/// in question and the recent errors. The report is saved as a file and offered as an e-mail (mail program or Gmail in
/// the browser) or a GitHub issue, each already filled in.
/// </summary>
public static class ProblemReport
{
    public const string SupportEmail = "9peera@gmail.com";
    public const string Repository = "9Peera/BrailleTranslation";

    /// <summary>Settings whose names look secret are never put in a report.</summary>
    private static bool Secret(string key) =>
        new[] { "key", "token", "password", "secret", "protected" }.Any(w => key.Contains(w, StringComparison.OrdinalIgnoreCase));

    public sealed record Report(string Subject, string Body, string File, string MailTo, string Gmail, string GitHub);

    public static Report Build(string description, string? contact, string? app, JsonObject? settings,
        string? text, string? braille, string? table)
    {
        description = (description ?? "").Trim();
        if (description.Length == 0) throw new ArgumentException("กรุณาพิมพ์ว่าเกิดปัญหาอะไร");
        var first = description.Split('\n')[0].Trim();
        var subject = "แจ้งปัญหา Thai Braille Studio: " + (first.Length > 60 ? first[..60] + "…" : first);

        var sb = new StringBuilder();
        sb.Append("ปัญหา:\n").Append(description).Append("\n\n");
        if (!string.IsNullOrWhiteSpace(contact)) sb.Append("ติดต่อกลับ: ").Append(contact!.Trim()).Append("\n\n");

        sb.Append("--- โปรแกรม\n");
        if (!string.IsNullOrWhiteSpace(app)) sb.Append("ใช้จาก: ").Append(app!.Trim()).Append('\n');
        sb.Append("Thai Braille Studio: ").Append(typeof(ProblemReport).Assembly.GetName().Version?.ToString(3)).Append('\n');
        sb.Append("liblouis: ").Append(Try(() => Louis.Version)).Append('\n');
        sb.Append("ระบบ: ").Append(RuntimeInformation.OSDescription).Append(" (").Append(RuntimeInformation.OSArchitecture).Append(")\n");
        sb.Append("OCR: Typhoon API key ").Append(Try(() => TyphoonOcr.ResolveKey(null).Length > 0 ? "ตั้งแล้ว" : "ยังไม่ตั้ง"))
          .Append(", Tesseract ").Append(Try(() => TesseractOcr.Find() ?? "ไม่พบ")).Append('\n');

        if (settings is { Count: > 0 })
        {
            sb.Append("\n--- การตั้งค่า\n");
            foreach (var kv in settings.OrderBy(k => k.Key, StringComparer.Ordinal))
                if (!Secret(kv.Key)) sb.Append(kv.Key).Append(" = ").Append(kv.Value?.ToString()).Append('\n');
        }

        if (!string.IsNullOrWhiteSpace(text))
        {
            sb.Append("\n--- ข้อความที่เป็นปัญหา").Append(text!.Length > 1500 ? " (1,500 ตัวอักษรแรก)" : "").Append('\n');
            sb.Append(text.Length > 1500 ? text[..1500] : text).Append('\n');
        }
        if (!string.IsNullOrWhiteSpace(braille))
        {
            sb.Append("\n--- อักษรเบรลล์").Append(string.IsNullOrEmpty(table) ? "" : " (" + table + ")").Append('\n');
            sb.Append(braille!.Length > 1500 ? braille[..1500] + "\n…" : braille).Append('\n');
        }

        var errors = ErrorLog.Tail(15);
        sb.Append("\n--- ข้อผิดพลาดล่าสุด\n").Append(errors.Count == 0 ? "(ไม่มี)\n" : string.Join("\n", errors) + "\n");
        var body = sb.ToString();

        string file = "";
        try
        {
            var dir = Path.Combine(ErrorLog.Home, "reports");
            Directory.CreateDirectory(dir);
            file = Path.Combine(dir, "report-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
            System.IO.File.WriteAllText(file, subject + "\n\n" + body, new UTF8Encoding(true));
        }
        catch { file = ""; }

        // Mail programs and browsers limit the length of a link: the full report is also in the file and on the clipboard.
        const string Cut = "\n\n(รายงานถูกตัดให้สั้นลง ฉบับเต็มอยู่ในคลิปบอร์ด กด Ctrl+V เพื่อวางต่อท้าย)";
        string Short(int max) => body.Length <= max ? body : body[..max] + Cut;
        string E(string s) => Uri.EscapeDataString(s);
        var mailto = "mailto:" + SupportEmail + "?subject=" + E(subject) + "&body=" + E(Short(1500));
        var gmail = "https://mail.google.com/mail/?view=cm&fs=1&to=" + SupportEmail + "&su=" + E(subject) + "&body=" + E(Short(5000));
        var github = "https://github.com/" + Repository + "/issues/new?title=" + E(subject) + "&body=" + E(Short(5000));
        return new Report(subject, body, file, mailto, gmail, github);
    }

    private static string Try(Func<string?> f) { try { return f() ?? ""; } catch { return "?"; } }
}
