using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Touchmark.Api.Reading;

/// <summary>
/// Opens files written by strangers. Each tool runs as its own short-lived process with a time limit, a memory limit,
/// an empty environment and a private folder that is removed afterwards.
/// </summary>
public static partial class PageTools
{
    public const int MaxBytes = 15 * 1024 * 1024, MaxPages = 30;

    /// <summary>The type is decided by the contents. The file name is never trusted.</summary>
    public static string? TypeOf(ReadOnlySpan<byte> b)
    {
        if (b.Length > 5 && b[..5].SequenceEqual("%PDF-"u8)) return "application/pdf";
        if (b.Length > 8 && b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return "image/png";
        if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        return null;
    }

    private static async Task<(int Code, byte[] Out, string Error)> Tool(string folder, int seconds, string name, params string[] args)
    {
        var p = new ProcessStartInfo("prlimit") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "--as=900000000", $"--cpu={seconds}", "--fsize=60000000", "--nofile=64", "--", "timeout", "-k", "2", (seconds * 3).ToString(), name }.Concat(args)) p.ArgumentList.Add(a);
        var path = Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin"; var data = Environment.GetEnvironmentVariable("TESSDATA_PREFIX");
        p.Environment.Clear(); p.Environment["PATH"] = path; p.Environment["OMP_THREAD_LIMIT"] = "1"; p.Environment["HOME"] = folder;
        if (data is not null) p.Environment["TESSDATA_PREFIX"] = data;
        using var run = Process.Start(p)!;
        using var output = new MemoryStream();
        var copy = run.StandardOutput.BaseStream.CopyToAsync(output); var error = run.StandardError.ReadToEndAsync();
        await Task.WhenAll(copy, error, run.WaitForExitAsync());
        return (run.ExitCode, output.ToArray(), await error);
    }

    private static async Task<T> InFolder<T>(byte[] file, string type, Func<string, string, Task<T>> work)
    {
        var folder = Directory.CreateTempSubdirectory("page-").FullName;
        try
        {
            var name = type switch { "application/pdf" => "in.pdf", "image/png" => "in.png", _ => "in.jpg" };
            await File.WriteAllBytesAsync(Path.Combine(folder, name), file);
            return await work(folder, name);
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    public sealed record Refusal(string Why);
    public static Task<(int Pages, Refusal? No)> Inspect(byte[] file, string type) => InFolder<(int, Refusal?)>(file, type, async (folder, name) =>
    {
        if (type != "application/pdf") return (1, null);
        var (code, output, error) = await Tool(folder, 10, "pdfinfo", name);
        if (code != 0) return (0, new(error.Contains("password", StringComparison.OrdinalIgnoreCase) ? "This PDF is locked with a password. Upload an unlocked copy." : "This PDF is damaged and could not be opened."));
        var pages = int.Parse(Regex.Match(Encoding.UTF8.GetString(output), @"Pages:\s+(\d+)") is { Success: true } m ? m.Groups[1].Value : "0", CultureInfo.InvariantCulture);
        return pages is > 0 and <= MaxPages ? (pages, null) : (pages, new($"This file has {pages} pages. The most we accept is {MaxPages}."));
    });

    /// <summary>People see this redrawn picture, never the original file.</summary>
    public static Task<byte[]?> Draw(byte[] file, string type, int page) => InFolder(file, type, async (folder, name) =>
    {
        var (code, output, _) = type == "application/pdf"
            ? await Tool(folder, 15, "pdftoppm", "-r", "110", "-f", $"{page}", "-l", $"{page}", "-png", name)
            : await Tool(folder, 20, "convert", "-limit", "area", "64MP", $"{name}[0]", "-auto-orient", "-strip", "-resize", "1500x2200>", "png:-");
        return code == 0 && output.Length > 0 ? output : null;
    });

    /// <summary>Turns a clean page into something a tired office scanner might produce.</summary>
    public static Task<byte[]> Scan(byte[] pdf) => InFolder(pdf, "application/pdf", async (folder, name) =>
    {
        await Tool(folder, 15, "pdftoppm", "-r", "170", "-gray", "-singlefile", "-png", name, "s");
        var (code, output, error) = await Tool(folder, 30, "convert", "s.png", "-background", "#d8d8d4", "-rotate", "0.5", "-brightness-contrast", "-8x-25", "-blur", "0x0.7", "-quality", "72", "jpg:-");
        return code == 0 ? output : throw new InvalidOperationException(error);
    });

    public static (int W, int H) PngSize(byte[] png) => (png[16] << 24 | png[17] << 16 | png[18] << 8 | png[19], png[20] << 24 | png[21] << 16 | png[22] << 8 | png[23]);

    [GeneratedRegex("<page width=\"([\\d.]+)\" height=\"([\\d.]+)\"")] private static partial Regex PageTag();
    [GeneratedRegex("<word xMin=\"([\\d.]+)\" yMin=\"([\\d.]+)\" xMax=\"([\\d.]+)\" yMax=\"([\\d.]+)\">(.*?)</word>")] private static partial Regex WordTag();

    /// <summary>The PDF's own text when it has some. Otherwise the picture is read, one page at a time.</summary>
    public static Task<PageText> Text(byte[] file, string type, int pages) => InFolder(file, type, async (folder, name) =>
    {
        var sizes = new List<PageSize>(); var words = new List<Word>();
        if (type == "application/pdf")
        {
            var (code, output, _) = await Tool(folder, 15, "pdftotext", "-bbox", "-l", "5", name, "-");
            if (code == 0)
            {
                var page = 0;
                foreach (var line in Encoding.UTF8.GetString(output).Split('\n'))
                {
                    if (PageTag().Match(line) is { Success: true } p) sizes.Add(new(++page, F(p, 1), F(p, 2)));
                    else if (WordTag().Match(line) is { Success: true } w) words.Add(new(WebUtility.HtmlDecode(w.Groups[5].Value), page, F(w, 1), F(w, 2), F(w, 3), F(w, 4), 100));
                }
                if (words.Count >= 12) return new(sizes, words, true);
            }
        }
        sizes.Clear(); words.Clear();
        for (var n = 1; n <= Math.Min(pages, 3); n++)
        {
            var source = $"{name}[0]"; var picture = $"p{n}.pgm";
            if (type == "application/pdf")
            {
                var (_, o, _) = await Tool(folder, 20, "pdftoppm", "-r", "200", "-gray", "-f", $"{n}", "-l", $"{n}", "-png", name);
                await File.WriteAllBytesAsync(Path.Combine(folder, "p.png"), o); source = "p.png";
            }
            // Straightened, then the lines of tables are taken out, because they hide the numbers between them.
            var (code, gray, _) = await Tool(folder, 25, "convert", "-limit", "area", "64MP", source, "-auto-orient", "-strip", "-resize", "1700x2400", "-colorspace", "Gray", "-background", "white", "-deskew", "40%", "+repage", "-normalize", "-depth", "8", "pgm:-");
            if (code != 0 || gray.Length < 100) continue;
            var (at, width, height) = Header(gray); RemoveRules(gray.AsSpan(at), width, height);
            await File.WriteAllBytesAsync(Path.Combine(folder, picture), gray);
            sizes.Add(new(n, width, height));
            var (_, tsv, _) = await Tool(folder, 60, "tesseract", picture, "-", "-l", "eng", "--psm", "6", "tsv");
            foreach (var line in Encoding.UTF8.GetString(tsv).Split('\n').Skip(1))
            {
                var c = line.Split('\t');
                if (c.Length < 12 || c[0] != "5" || string.IsNullOrWhiteSpace(c[11])) continue;
                float x = float.Parse(c[6], CultureInfo.InvariantCulture), y = float.Parse(c[7], CultureInfo.InvariantCulture), w = float.Parse(c[8], CultureInfo.InvariantCulture), h = float.Parse(c[9], CultureInfo.InvariantCulture);
                var text = c[11].Trim().Trim('|', '[', ']', '_', '—');
                if (text.Length > 0 && h < height / 12f) words.Add(new(text, n, x, y, x + w, y + h, float.Parse(c[10], CultureInfo.InvariantCulture)));
            }
        }
        return new PageText(sizes, words, false);
    });
    private static float F(Match m, int g) => float.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture);

    /// <summary>Draws the page with chosen boxes painted over, so those values never leave the server.</summary>
    public static Task<byte[]?> DrawHidden(byte[] file, string type, int page, IEnumerable<float[]> boxes, PageSize size) => InFolder(file, type, async (folder, name) =>
    {
        var (code, ppm, _) = type == "application/pdf"
            ? await Tool(folder, 15, "pdftoppm", "-r", "120", "-f", $"{page}", "-l", $"{page}", name)
            : await Tool(folder, 25, "convert", "-limit", "area", "64MP", $"{name}[0]", "-auto-orient", "-strip", "-resize", "1200x1700", "-depth", "8", "ppm:-");
        if (code != 0 || ppm.Length < 20) return null;
        var (at, w, h) = Header(ppm); var pad = type == "application/pdf" ? 6 : 22; float sx = w / size.Width, sy = h / size.Height;
        foreach (var b in boxes)
            for (var y = Math.Max(0, (int)(b[1] * sy) - pad); y < Math.Min(h, (int)(b[3] * sy) + pad); y++)
                Array.Fill(ppm, (byte)20, at + (y * w + Math.Max(0, (int)(b[0] * sx) - 6)) * 3, (Math.Min(w, (int)(b[2] * sx) + 6) - Math.Max(0, (int)(b[0] * sx) - 6)) * 3);
        return Png(ppm.AsSpan(at), w, h);
    });

    private static (int At, int W, int H) Header(byte[] pnm)
    {
        int at = 2, seen = 0; Span<int> v = stackalloc int[3];
        while (seen < 3)
        {
            while (char.IsWhiteSpace((char)pnm[at])) at++;
            if (pnm[at] == '#') { while (pnm[at] != '\n') at++; continue; }
            var n = 0; while (char.IsAsciiDigit((char)pnm[at])) n = n * 10 + pnm[at++] - '0';
            v[seen++] = n;
        }
        return (at + 1, v[0], v[1]);
    }

    /// <summary>Whitens dark runs far longer than any letter, across and down.</summary>
    private static void RemoveRules(Span<byte> p, int w, int h)
    {
        Span<int> tones = stackalloc int[256]; foreach (var v in p) tones[v]++;
        var most = 60; for (var v = 61; v < 256; v++) if (tones[v] > tones[most]) most = v; var paper = (byte)most; var dark = paper * 0.62; var kill = new bool[w * h]; int across = w / 16, down = h / 22;
        for (var y = 0; y < h; y++) for (int x = 0, run = 0; x <= w; x++) { if (x < w && p[y * w + x] < dark) { run++; continue; } if (run >= across) for (var k = x - run; k < x; k++) kill[y * w + k] = true; run = 0; }
        for (var x = 0; x < w; x++) for (int y = 0, run = 0; y <= h; y++) { if (y < h && p[y * w + x] < dark) { run++; continue; } if (run >= down) for (var k = y - run; k < y; k++) kill[k * w + x] = true; run = 0; }
        for (var i = 0; i < kill.Length; i++) if (kill[i]) for (var dy = -2; dy <= 2; dy++) for (var dx = -2; dx <= 2; dx++) { var j = i + dy * w + dx; if (j >= 0 && j < p.Length) p[j] = paper; }
        // Paper becomes white, ink keeps its soft edges, and grey scanner borders disappear.
        for (var i = 0; i < p.Length; i++) p[i] = p[i] >= paper * 0.66 ? (byte)255 : (byte)(p[i] * 255 / (paper + 1));
    }

    private static byte[] Png(ReadOnlySpan<byte> rgb, int w, int h)
    {
        using var file = new MemoryStream();
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        void Chunk(string type, byte[] data)
        {
            var body = new byte[4 + data.Length]; Encoding.ASCII.GetBytes(type).CopyTo(body, 0); data.CopyTo(body, 4);
            Span<byte> n = stackalloc byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(n, data.Length); file.Write(n); file.Write(body);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(n, Crc(body)); file.Write(n);
        }
        var ihdr = new byte[13]; System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr, w); System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), h); ihdr[8] = 8; ihdr[9] = 2;
        Chunk("IHDR", ihdr);
        using var z = new MemoryStream();
        using (var d = new ZLibStream(z, CompressionLevel.Fastest, true)) for (var y = 0; y < h; y++) { d.WriteByte(0); d.Write(rgb.Slice(y * w * 3, w * 3)); }
        Chunk("IDAT", z.ToArray()); Chunk("IEND", []);
        return file.ToArray();
    }
    private static uint Crc(byte[] b) { var c = 0xFFFFFFFFu; foreach (var x in b) { c ^= x; for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; } return ~c; }
}
