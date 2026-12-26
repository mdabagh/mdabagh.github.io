using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using MuPDFCore;
using MuPDFCore.StructuredText;
using UglyToad.PdfPig;

namespace PdfExtract
{
    /// <summary>
    /// ابزار استخراج تصاویر و متن صفحه‌به‌صفحه از PDF برای ترجمه کتاب‌های بلاگ.
    /// وابستگی‌ها: MuPDFCore 2.0.1 (رندر صفحه + بلوک‌های متن/تصویر) و PdfPig 0.1.16 (آمار تصاویر).
    /// </summary>
    class Program
    {
        static void Main(string[] args)
        {
            if (args.Length < 2) { PrintUsage(); return; }
            switch (args[0].ToLowerInvariant())
            {
                case "inventory": Inventory(args[1]); break;
                case "extract":
                    int start = args.Length > 3 ? int.Parse(args[3]) : 1;
                    int end = args.Length > 4 ? int.Parse(args[4]) : int.MaxValue;
                    string staging = null;
                    for (int i = 5; i < args.Length - 1; i++)
                        if (args[i] == "--staging") staging = args[i + 1];
                    Extract(args[1], args[2], start, end, staging);
                    break;
                default: PrintUsage(); break;
            }
        }

        static void PrintUsage()
        {
            Console.WriteLine("Usage:");
            Console.WriteLine("  pdf-extract inventory <pdf-dir|pdf-file>");
            Console.WriteLine("  pdf-extract extract <pdf-file> <book-dir> [startPage] [endPage] [--staging <dir>]");
            Console.WriteLine();
            Console.WriteLine("Output:");
            Console.WriteLine("  <book-dir>/images/page0001.png          رندر کامل هر صفحه (نمودار، معادله، شکل)");
            Console.WriteLine("  <book-dir>/images/page0001-img1.png     تصاویر جاسازی‌شدهٔ جداگانه (یکتا، بدون تکرار)");
            Console.WriteLine("  <staging>/page0001.txt                  متن انگلیسی صفحه + لینک تصاویر همان صفحه");
            Console.WriteLine("  <staging>/images-manifest.tsv           فهرست تصاویر و صفحهٔ نخست ظهور");
        }

        static void Inventory(string target)
        {
            var files = Directory.Exists(target)
                ? Directory.GetFiles(target, "*.pdf", SearchOption.TopDirectoryOnly).OrderBy(x => x).ToArray()
                : new[] { target };
            Console.WriteLine("File\tPages\tTextChars\tImages");
            using var ctx = new MuPDFContext();
            foreach (var file in files)
            {
                try
                {
                    using var doc = new MuPDFDocument(ctx, file);
                    long chars = 0; int images = 0;
                    const StructuredTextFlags flags = StructuredTextFlags.PreserveImages | StructuredTextFlags.CollectVectors;
                    for (int i = 0; i < doc.Pages.Count; i++)
                    {
                        using var st = doc.GetStructuredTextPage(i, true, flags);
                        foreach (var b in st.StructuredTextBlocks)
                        {
                            if (b is MuPDFTextStructuredTextBlock t) chars += t.Lines.Sum(l => l.Text.Length);
                            else if (b is MuPDFImageStructuredTextBlock) images++;
                        }
                    }
                    Console.WriteLine($"{Path.GetFileName(file)}\t{doc.Pages.Count}\t{chars}\t{images}");
                }
                catch (Exception ex) { Console.Error.WriteLine($"ERROR {Path.GetFileName(file)}: {ex.Message}"); }
            }
        }

        static string Hash(byte[] bytes)
        {
            using var md5 = MD5.Create();
            return BitConverter.ToString(md5.ComputeHash(bytes)).Replace("-", "").Substring(0, 10);
        }

        static string CleanText(string s)
        {
            var sb = new StringBuilder();
            foreach (var c in s)
                if (c != '\uFFFD' && c != '\u0000') sb.Append(c);
            return sb.ToString()
                .Replace("\r\n", "\n")
                .Replace("\u00ad", "")
                .Replace("ﬁ", "fi").Replace("ﬂ", "fl");
        }

        static void Extract(string pdfPath, string bookDir, int startPage, int endPage, string stagingDir)
        {
            var imagesDir = Path.Combine(bookDir, "images");
            Directory.CreateDirectory(imagesDir);
            if (string.IsNullOrWhiteSpace(stagingDir))
                stagingDir = Path.Combine(Path.GetTempPath(), "opencode", Path.GetFileName(bookDir.TrimEnd('\\', '/')) + "-staging");
            Directory.CreateDirectory(stagingDir);

            using var ctx = new MuPDFContext();
            using var doc = new MuPDFDocument(ctx, pdfPath);
            endPage = Math.Min(endPage, doc.Pages.Count);
            const StructuredTextFlags flags = StructuredTextFlags.PreserveImages | StructuredTextFlags.Dehyphenate;

            var manifestPath = Path.Combine(stagingDir, "images-manifest.tsv");
            var seenHashes = new Dictionary<string, string>();
            if (File.Exists(manifestPath))
                foreach (var row in File.ReadAllLines(manifestPath).Skip(1))
                {
                    var cols = row.Split('\t');
                    if (cols.Length >= 6 && cols[0] != "page" && cols[6] != "dup") seenHashes[cols[5]] = cols[1];
                }
            var manifest = new List<string> { "page\tfile\tkind\tsha10\tfirst_page\treused" };
            int totalPages = 0, totalEmbedded = 0, totalUniqueEmbedded = 0;

            for (int page = startPage; page <= endPage; page++)
            {
                int p0 = page - 1; // MuPDF: 0-based
                var pageFile = $"page{page:D4}.png";
                var pageFull = Path.Combine(imagesDir, pageFile);
                if (!File.Exists(pageFull))
                    doc.SaveImage(p0, 1.6, PixelFormats.RGB, pageFull, RasterOutputFileTypes.PNG, false);
                manifest.Add($"{page}\t{pageFile}\tpage\t-\t{page}\t0");

                using var st = doc.GetStructuredTextPage(p0, true, flags);
                var textBlocks = new List<string>();
                int imgIdx = 0;
                foreach (var block in st.StructuredTextBlocks)
                {
                    if (block is MuPDFTextStructuredTextBlock tb)
                    {
                        var lines = tb.Lines.Select(l => CleanText(l.Text).TrimEnd())
                                            .Where(l => !string.IsNullOrWhiteSpace(l));
                        if (lines.Any()) textBlocks.Add(string.Join("\n", lines));
                    }
                    else if (block is MuPDFImageStructuredTextBlock ib)
                    {
                        imgIdx++;
                        var file = $"page{page:D4}-img{imgIdx}.png";
                        var full = Path.Combine(imagesDir, file);
                        try
                        {
                            ib.Image.Save(full, RasterOutputFileTypes.PNG, null);
                            var bytes = File.ReadAllBytes(full);
                            var h = Hash(bytes);
                            bool isDup = seenHashes.TryGetValue(h, out var first);
                            totalEmbedded++;
                            if (isDup) { file = first; File.Delete(full); }
                            else { seenHashes[h] = file; totalUniqueEmbedded++; }
                            manifest.Add($"{page}\t{file}\timage\t{h}\t{(isDup ? "dup" : page.ToString())}\t{(isDup ? "1" : "0")}");
                        }
                        catch (Exception ex)
                        {
                            Console.Error.WriteLine($"  img fail p{page}: {ex.Message}");
                            if (File.Exists(full)) File.Delete(full);
                        }
                    }
                }

                var sb = new StringBuilder();
                sb.AppendLine($"###### 📄 صفحه {page}");
                sb.AppendLine();
                sb.AppendLine(string.Join("\n\n", textBlocks));
                sb.AppendLine();
                sb.AppendLine($"![Section](images/{pageFile})");
                sb.AppendLine();
                File.WriteAllText(Path.Combine(stagingDir, $"page{page:D4}.txt"), sb.ToString(), new UTF8Encoding(false));
                totalPages++;
                if (page % 50 == 0) Console.WriteLine($"  page {page}/{endPage} | renders {totalPages} embedded {totalEmbedded} unique {totalUniqueEmbedded}");
            }

            var prevOutside = File.Exists(manifestPath)
                ? File.ReadAllLines(manifestPath).Skip(1).Where(l =>
                    {
                        if (string.IsNullOrWhiteSpace(l)) return false;
                        var parts = l.Split('\t');
                        return parts.Length >= 2 && int.TryParse(parts[0], out var p) && (p < startPage || p > endPage);
                    })
                : Array.Empty<string>();
            File.WriteAllLines(manifestPath, manifest.Take(1).Concat(manifest.Skip(1).Concat(prevOutside)), new UTF8Encoding(false));
            Console.WriteLine($"Done pages {startPage}-{endPage}. Pages={totalPages}, EmbeddedImages={totalEmbedded}, Unique={totalUniqueEmbedded}");
            Console.WriteLine($"Staging: {stagingDir}");
        }
    }
}
