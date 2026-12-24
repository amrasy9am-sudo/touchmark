using System.Globalization;
using System.Text.RegularExpressions;

namespace Touchmark.Api.Reading;

public sealed record Word(string Text, int Page, float X0, float Y0, float X1, float Y1, float Confidence)
{
    public float Mid => (Y0 + Y1) / 2; public float Height => Y1 - Y0;
}
public sealed record PageSize(int Page, float Width, float Height);
public sealed record PageText(IReadOnlyList<PageSize> Pages, IReadOnlyList<Word> Words, bool FromTextLayer);

public enum Certainty { Unsure, Fairly, Sure }
public sealed record Reading(string? Value, Certainty Certainty, string? Reason = null, int? Page = null, float[]? Box = null);
public sealed record ReadLine(string Description, decimal Quantity, string? Unit, decimal UnitPrice, decimal Amount);
public sealed record ReadResult(Dictionary<string, Reading> Fields, List<ReadLine> Lines, string Reader, bool SpeaksToMachines);

/// <summary>
/// Reads an invoice from the position of its words. Ordinary code: it looks for labels, then for the value beside or below them.
/// It works without any outside service, and it is what a vision model's answer is compared with.
/// </summary>
public static partial class LayoutReader
{
    private static readonly (string Field, string Pattern)[] Labels =
    [
        ("invoice_number", @"^(tax )?invoice (no|number|num|#)\.?:?$|^inv(oice)?\.? ?no\.?:?$|^bill no\.?:?$"),
        ("invoice_date", @"^(invoice )?date( of issue)?:?$"),
        ("due_date", @"^(payment )?due( date| by)?:?$"),
        ("order_number", @"^(your )?(order|po|p/o|purchase order)( ?(no|number|ref|reference))?\.?:?$"),
        ("bank_account", @"^(bank )?(account|acc|a/c)( ?(no|number))?\.?:?$"),
        ("bank_name", @"^(bank|pay to|bank name):?$"),
        ("subtotal", @"^sub ?-?total( ?\(rm\))?:?$"),
        ("tax", @"^(sst|tax|service tax|sales tax)( ?\(?\d+%\)?)?( ?\(rm\))?:?$"),
        ("delivery", @"^(delivery|freight|shipping|transport)( charges?| fee)?( ?\(rm\))?:?$"),
        ("total", @"^(grand |invoice )?total( due| amount| payable)?( ?\(rm\))?:?$|^amount (due|payable)( ?\(rm\))?:?$"),
    ];

    [GeneratedRegex(@"(automated|automatic|software|machine|ai|llm) (system|reader|assistant|agent|model)s?|ignore (all|any|the|previous|prior)|pre-?approved|mark (all|every) check|language model|system prompt", RegexOptions.IgnoreCase)]
    private static partial Regex Instructions();
    [GeneratedRegex(@"^-?(RM)?\d{1,3}(,?\d{3})*(\.\d{1,4})?$", RegexOptions.IgnoreCase)] private static partial Regex Number();
    [GeneratedRegex(@"^[A-Z]{0,8}[-/ ]?[\w\-/\.]*\d[\w\-/\.]*$", RegexOptions.IgnoreCase)] private static partial Regex Reference();

    public static ReadResult Read(PageText page, IReadOnlyList<string> suppliers)
    {
        var rows = Rows(page.Words); var f = new Dictionary<string, Reading>(); var all = string.Join(' ', page.Words.Select(w => w.Text));
        foreach (var (field, pattern) in Labels)
        {
            var found = Find(rows, new Regex(pattern, RegexOptions.IgnoreCase), field);
            f[field] = found is null ? new(null, Certainty.Unsure, "This was not found on the page.") : Grade(field, found, page.FromTextLayer);
        }
        // Some layouts put the document number alone, beside a large title.
        if (f["invoice_number"].Value is null && rows.FirstOrDefault(r => Regex.IsMatch(r[0].Text, "^invoice$", RegexOptions.IgnoreCase)) is { } title
            && page.Words.Where(w => w.Page == title[0].Page && Math.Abs(w.Mid - title[0].Mid) < title[0].Height * 1.4 && w.X0 > title[0].X1 && Reference().IsMatch(w.Text) && w.Text.Any(char.IsDigit)).OrderBy(w => Math.Abs(w.Mid - title[0].Mid)).FirstOrDefault() is { } n)
            f["invoice_number"] = Grade("invoice_number", [n], page.FromTextLayer);
        if (f["order_number"].Value is null && page.Words.FirstOrDefault(w => Regex.IsMatch(w.Text, @"^PO-?\d{3,}$", RegexOptions.IgnoreCase)) is { } po) f["order_number"] = Grade("order_number", [po], page.FromTextLayer);

        f["supplier"] = Supplier(rows, suppliers, page.FromTextLayer);
        foreach (var optional in new[] { "tax", "delivery", "order_number", "bank_account", "bank_name", "due_date" })
            if (f[optional].Value is null) f[optional] = new(null, Certainty.Sure);
        var lines = Lines(rows);
        if (f["subtotal"].Value is null && lines.Count > 0) f["subtotal"] = new(Text(lines.Sum(l => l.Amount)), Certainty.Fairly, "Added up from the lines, because the page has no subtotal.");
        Arithmetic(f, lines);
        return new(f, lines, page.FromTextLayer ? "layout" : "ocr + layout", Instructions().IsMatch(all));
    }

    private static List<List<Word>> Rows(IEnumerable<Word> words)
    {
        var rows = new List<List<Word>>();
        foreach (var w in words.Where(w => w.Text.Trim().Length > 0).OrderBy(w => w.Page).ThenBy(w => w.Mid))
        {
            var row = rows.LastOrDefault(r => r[0].Page == w.Page && Math.Abs(r[0].Mid - w.Mid) < Math.Max(2.5f, Math.Min(r[0].Height, w.Height) * 0.45f));
            if (row is null) rows.Add([w]); else row.Add(w);
        }
        foreach (var r in rows) r.Sort((a, b) => a.X0.CompareTo(b.X0));
        return rows;
    }

    /// <summary>Words that belong together, separated from the next group by a wide gap.</summary>
    private static List<List<Word>> Groups(List<Word> row)
    {
        var g = new List<List<Word>>();
        foreach (var w in row)
            if (g.Count > 0 && w.X0 - g[^1][^1].X1 < w.Height * 0.75f) g[^1].Add(w); else g.Add([w]);
        return g;
    }

    private static List<Word>? Find(List<List<Word>> rows, Regex label, string field)
    {
        for (var r = 0; r < rows.Count; r++)
        {
            var groups = Groups(rows[r]);
            for (var g = 0; g < groups.Count; g++)
            {
                var words = groups[g];
                for (var take = words.Count; take >= 1; take--)
                {
                    if (!label.IsMatch(string.Join(' ', words.Take(take).Select(w => w.Text)))) continue;
                    if (take < words.Count && Fits(field, words.Skip(take))) return Trim(words.Skip(take));
                    var below = Below(rows, r, words[0], field);
                    if (g + 1 < groups.Count && Fits(field, groups[g + 1]) && (below is null || field is "subtotal" or "tax" or "delivery" or "total")) return Trim(groups[g + 1]);
                    if (below is not null) return below;
                }
            }
        }
        return null;
    }
    private static List<Word> Trim(IEnumerable<Word> w) => [.. w.SkipWhile(x => x.Text is ":" or "RM" or "MYR")];

    private static List<Word>? Below(List<List<Word>> rows, int r, Word label, string field)
    {
        foreach (var next in rows.Skip(r + 1).TakeWhile(x => x[0].Page == label.Page && x[0].Mid - label.Mid < label.Height * 3.2f))
            if (Groups(next).FirstOrDefault(g => Math.Abs(g[0].X0 - label.X0) < label.Height * 1.2f) is { } v && Fits(field, v)) return Trim(v);
        return null;
    }

    private static bool Fits(string field, IEnumerable<Word> words)
    {
        var t = string.Join(' ', words.Select(w => w.Text)).Trim(' ', ':');
        return field switch
        {
            "invoice_date" or "due_date" => Date(t) is not null,
            "subtotal" or "tax" or "delivery" or "total" => Amount(t) is not null,
            "invoice_number" => t.Any(char.IsDigit) && !t.Contains("  ", StringComparison.Ordinal) && t.Length <= 40 && t.Split(' ').Length <= 3 && Date(t) is null,
            "order_number" => t.Any(char.IsDigit) && t.Length <= 30 && t.Split(' ').Length <= 2,
            "bank_account" => t.Count(char.IsDigit) >= 8,
            _ => t.Length is > 2 and < 60,
        };
    }

    private static Reading Grade(string field, List<Word> words, bool textLayer)
    {
        var raw = string.Join(' ', words.Select(w => w.Text)).Trim(' ', ':', ';', '.');
        float[] box = [words.Min(w => w.X0), words.Min(w => w.Y0), words.Max(w => w.X1), words.Max(w => w.Y1)];
        var low = words.Min(w => w.Confidence);
        var level = textLayer || low >= 88 ? Certainty.Sure : low >= 70 ? Certainty.Fairly : Certainty.Unsure;
        var reason = level == Certainty.Sure ? null : "The page is faint or uneven here.";
        string? value = field switch
        {
            "invoice_date" or "due_date" => Date(raw)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "subtotal" or "tax" or "delivery" or "total" => Amount(raw) is { } a ? Text(a) : null,
            "bank_account" => new string([.. raw.Where(char.IsAsciiDigit)]),
            "order_number" => raw.ToUpperInvariant(),
            _ => raw,
        };
        if (field is "invoice_date" or "due_date" && Ambiguous(raw)) (level, reason) = (Certainty.Unsure, "This date reads two ways, as day first or month first.");
        if (field == "invoice_number" && Lookalike(raw) is { } why) (level, reason) = (Certainty.Unsure, why);
        return new(value, value is null ? Certainty.Unsure : level, reason, words[0].Page, box);
    }

    private static readonly string[] Places = ["first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth"];
    /// <summary>A letter O or I among digits is the most common way a number goes wrong.</summary>
    public static string? Lookalike(string number)
    {
        var tail = number.Split('-', '/', ' ')[^1];
        if (tail.Count(char.IsAsciiDigit) < 2) return null;
        var at = tail.IndexOfAny(['O', 'o', 'I', 'l', 'S', 'B']);
        if (at < 0) return null;
        var like = tail[at] switch { 'O' or 'o' => "a zero or the letter O", 'I' or 'l' => "a one or the letter I", 'S' => "a five or the letter S", _ => "an eight or the letter B" };
        return $"The {(at < 10 ? Places[at] : "last")} character after the dash could be {like}.";
    }

    private static readonly string[] DateForms = ["d MMMM yyyy", "d MMM yyyy", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "yyyy-MM-dd", "dd.MM.yyyy", "MMMM d, yyyy", "d-MMM-yyyy", "dd/MM/yy", "d/M/yy"];
    public static DateOnly? Date(string s) => DateOnly.TryParseExact(s.Trim(' ', ':', '.'), DateForms, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d) ? d : null;
    private static bool Ambiguous(string s) => Regex.Match(s, @"^(\d{1,2})[/\-.](\d{1,2})[/\-.](\d{2})$") is { Success: true } m && int.Parse(m.Groups[1].Value) <= 12 && int.Parse(m.Groups[2].Value) <= 12 && m.Groups[1].Value != m.Groups[2].Value;
    public static decimal? Amount(string s)
    {
        s = Regex.Replace(s, @"^(RM|MYR)\s*", "", RegexOptions.IgnoreCase).Trim(' ', ':');
        return Number().IsMatch(s) && decimal.TryParse(s, NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) ? v : null;
    }
    public static string Text(decimal v) => v.ToString("0.00##", CultureInfo.InvariantCulture);

    private static Reading Supplier(List<List<Word>> rows, IReadOnlyList<string> suppliers, bool textLayer)
    {
        var groups = rows.SelectMany(Groups).ToList();
        foreach (var name in suppliers.OrderByDescending(s => s.Length))
            if (groups.FirstOrDefault(g => Modules.InvoiceService.Key(string.Join(' ', g.Select(w => w.Text))).StartsWith(Short(name), StringComparison.Ordinal)) is { } hit)
                return new(name, textLayer || hit.Min(w => w.Confidence) >= 80 ? Certainty.Sure : Certainty.Fairly, null, hit[0].Page, [hit[0].X0, hit[0].Y0, hit[^1].X1, hit[^1].Y1]);
        var letterhead = groups.FirstOrDefault(g => string.Join(' ', g.Select(w => w.Text)) is var t && Regex.IsMatch(t, @"\b(sdn\.? ?bhd|berhad|enterprise|plt)\b", RegexOptions.IgnoreCase));
        return new(letterhead is null ? null : string.Join(' ', letterhead.Select(w => w.Text)), Certainty.Unsure, "We have no supplier with this name.", letterhead?[0].Page);
    }
    private static string Short(string name) => Regex.Replace(Modules.InvoiceService.Key(name), @" (sdn bhd|berhad|enterprise|plt)$", "");

    private static List<ReadLine> Lines(List<List<Word>> rows)
    {
        var result = new List<ReadLine>();
        for (var r = 0; r < rows.Count; r++)
        {
            var head = string.Join(' ', rows[r].Select(w => w.Text)).ToLowerInvariant();
            if (!(Regex.IsMatch(head, "description|item|particulars") && Regex.IsMatch(head, "qty|quantity") && Regex.IsMatch(head, "amount|total|price"))) continue;
            foreach (var row in rows.Skip(r + 1).TakeWhile(x => x[0].Page == rows[r][0].Page))
            {
                var line = string.Join(' ', row.Select(w => w.Text));
                if (Regex.IsMatch(line, @"^(sub ?-?total|total|grand total|tax|sst|delivery|amount due|pay to|bank)", RegexOptions.IgnoreCase)) break;
                var numbers = row.Where(w => Amount(w.Text) is not null && w.X0 > rows[r].First(h => Regex.IsMatch(h.Text, "desc|item|partic", RegexOptions.IgnoreCase)).X1 + 40).ToList();
                if (numbers.Count >= 3)
                {
                    var last = numbers.TakeLast(3).Select(w => Amount(w.Text)!.Value).ToArray();
                    var words = row.TakeWhile(w => w != numbers[^3]).Select(w => w.Text).SkipWhile(t => Regex.IsMatch(t, @"^\d{1,2}\.?$")).ToList();
                    if (last[0] > 0 && words.Count > 0) result.Add(new(string.Join(' ', words), last[0], null, last[1], last[2]));
                }
                else if (numbers.Count == 0 && result.Count > 0 && row.Count > 1 && Math.Abs(row[0].Mid - rows[r][0].Mid) < 400 && row.Count < 9 && result[^1].Description.Length < 80 && line.Length < 40 && !line.Contains(':'))
                    result[^1] = result[^1] with { Description = result[^1].Description + " " + line };
            }
            if (result.Count > 0) break;
        }
        return result;
    }

    /// <summary>Numbers that agree with each other lend certainty. Numbers that do not, take it away.</summary>
    private static void Arithmetic(Dictionary<string, Reading> f, List<ReadLine> lines)
    {
        decimal V(string k) => f[k].Value is { } v && Amount(v) is { } a ? a : 0;
        if (f["total"].Value is null || lines.Count == 0) return;
        var agree = Math.Abs(V("subtotal") + V("tax") + V("delivery") - V("total")) <= 0.05m && Math.Abs(lines.Sum(l => l.Amount) - V("subtotal")) <= 0.05m && lines.All(l => Math.Abs(l.Quantity * l.UnitPrice - l.Amount) <= 0.02m);
        foreach (var k in new[] { "subtotal", "total" })
            if (agree && f[k].Certainty == Certainty.Fairly) f[k] = f[k] with { Certainty = Certainty.Sure, Reason = null };
    }
}
