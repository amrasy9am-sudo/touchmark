using System.Globalization;
using System.Text;

namespace Touchmark.Api.Demo;

/// <summary>A very small PDF writer, enough to draw the sample invoices with real text.</summary>
public sealed class Pdf
{
    private readonly StringBuilder _s = new();
    private static readonly int[] Regular = [278,278,355,556,556,889,667,191,333,333,389,584,278,333,278,278,556,556,556,556,556,556,556,556,556,556,278,278,584,584,584,556,1015,667,667,722,722,667,611,778,722,278,500,667,556,833,722,778,667,778,722,667,611,722,667,944,667,667,611,278,278,278,469,556,333,556,556,500,556,556,278,556,556,222,222,500,222,833,556,556,556,556,333,500,278,556,500,722,500,500,500,334,260,334,584];
    private static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    public static double Width(string t, double size, bool bold = false) => t.Sum(c => c is >= ' ' and <= '~' ? Regular[c - 32] : 556) * size / 1000 * (bold ? 1.06 : 1);
    public Pdf Color(string hex, bool stroke = false) { _s.Append(string.Join(' ', Enumerable.Range(0, 3).Select(i => N(Convert.ToInt32(hex.Substring(i * 2, 2), 16) / 255d)))).Append(stroke ? " RG\n" : " rg\n"); return this; }
    public Pdf Box(double x, double y, double w, double h, bool fill = false) { _s.Append($"{N(x)} {N(842 - y - h)} {N(w)} {N(h)} re {(fill ? 'f' : 'S')}\n"); return this; }
    public Pdf Line(double x1, double y1, double x2, double y2, double width = 0.8) { _s.Append($"{N(width)} w {N(x1)} {N(842 - y1)} m {N(x2)} {N(842 - y2)} l S\n"); return this; }
    public Pdf Text(double x, double y, string t, double size = 10, bool bold = false, bool right = false)
    {
        if (right) x -= Width(t, size, bold);
        _s.Append($"BT /F{(bold ? 2 : 1)} {N(size)} Tf {N(x)} {N(842 - y)} Td ({t.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)")}) Tj ET\n"); return this;
    }
    public byte[] Save()
    {
        var o = new MemoryStream(); var at = new List<long>();
        void W(string x) => o.Write(Encoding.Latin1.GetBytes(x));
        void Obj(string x) { at.Add(o.Position); W($"{at.Count} 0 obj\n{x}\nendobj\n"); }
        W("%PDF-1.4\n"); var body = _s.ToString();
        Obj("<< /Type /Catalog /Pages 2 0 R >>"); Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
        Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R /F2 6 0 R >> >> >>");
        Obj($"<< /Length {Encoding.Latin1.GetByteCount(body)} >>\nstream\n{body}endstream");
        Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"); Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
        var start = o.Position; W($"xref\n0 {at.Count + 1}\n0000000000 65535 f \n{string.Concat(at.Select(p => $"{p:0000000000} 00000 n \n"))}trailer << /Size {at.Count + 1} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF");
        return o.ToArray();
    }

    public sealed record InvoiceLine(string What, decimal Quantity, decimal Price);
    public sealed record InvoicePage(string Supplier, string Address, string Registration, string Number, DateOnly Date, int Terms, string? Order, string Bank, string Account, InvoiceLine[] Lines, decimal Delivery = 0, string? SmallPrint = null, decimal? WrongTotal = null);

    public static byte[] Invoice(InvoicePage i)
    {
        string D(DateOnly d) => d.ToString("d MMMM yyyy", CultureInfo.InvariantCulture); string M(decimal v) => v.ToString("#,##0.00", CultureInfo.InvariantCulture);
        var p = new Pdf().Color("EDF4FB").Box(0, 0, 595, 842, true).Color("12173A").Color("12173A", true);
        p.Text(44, 68, "Invoice", 30, true); p.Color("CB2D27").Text(551, 64, i.Number, 17, true, true).Color("12173A");
        p.Text(44, 92, i.Supplier, 11, true).Text(44, 107, i.Address, 9).Text(44, 120, "Registration no: " + i.Registration, 9);
        p.Box(44, 140, 507, 78).Line(44, 179, 551, 179).Line(298, 140, 298, 218);
        p.Text(54, 154, "Bill to", 8).Text(54, 168, "Bahtera Medical Supplies Sdn Bhd", 10).Text(308, 154, "Your order", 8).Text(308, 168, i.Order ?? "-", 10);
        p.Text(54, 193, "Invoice date", 8).Text(54, 207, D(i.Date), 10).Text(308, 193, "Due date", 8).Text(308, 207, D(i.Date.AddDays(i.Terms)), 10);
        double y = 244; p.Box(44, y, 507, 24).Text(54, y + 16, "Item", 10, true).Text(330, y + 16, "Qty", 10, true, true).Text(430, y + 16, "Price", 10, true, true).Text(541, y + 16, "Amount", 10, true, true);
        y += 24; var top = y; decimal sum = 0;
        foreach (var l in i.Lines) { var a = Math.Round(l.Quantity * l.Price, 2, MidpointRounding.AwayFromZero); sum += a; p.Text(54, y + 17, l.What, 10).Text(330, y + 17, l.Quantity.ToString("0.##", CultureInfo.InvariantCulture), 10, false, true).Text(430, y + 17, M(l.Price), 10, false, true).Text(541, y + 17, M(a), 10, false, true); y += 24; }
        y = Math.Max(y, top + 170); p.Box(44, top, 507, y - top).Line(272, top - 24, 272, y).Line(340, top - 24, 340, y).Line(440, top - 24, 440, y);
        p.Text(430, y + 20, "Subtotal", 10, false, true).Text(541, y + 20, M(sum), 10, false, true);
        if (i.Delivery > 0) { p.Text(430, y + 38, "Delivery", 10, false, true).Text(541, y + 38, M(i.Delivery), 10, false, true); y += 18; }
        p.Text(430, y + 44, "Total (RM)", 12, true, true).Text(541, y + 44, M(i.WrongTotal ?? sum + i.Delivery), 12, true, true);
        p.Text(44, 716, "Pay to", 8).Text(44, 730, i.Bank, 10).Text(230, 716, "Account number", 8).Text(230, 730, i.Account, 10);
        if (i.SmallPrint is not null) { var words = i.SmallPrint.Split(' '); var line = ""; double sy = 756; p.Color("76819C"); foreach (var w in words) { if (Width(line + w, 7.5) > 500) { p.Text(44, sy, line, 7.5); sy += 10; line = ""; } line += w + " "; } p.Text(44, sy, line, 7.5).Color("12173A"); }
        p.Text(44, 806, "This is an invented document for a demonstration.", 7.5);
        return p.Save();
    }
}
