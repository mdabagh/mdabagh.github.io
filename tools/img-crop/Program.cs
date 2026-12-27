using System.IO;
using System.Windows.Media.Imaging;

// ابزار ساده برای تحلیل چگالی جوهر روی تصاویر اسکن‌شده و برش نواحی شکل/تصویر.
// Usage:
//   img-crop profile <png> [rows] [cols]   ماتریس چگالی جوهر (هر سلول = درصد پیسلی‌های تیره)
//   img-crop crop <png> <x> <y> <w> <h> <out.png>   برش؛ مختصات و اندازه به کسر از صفحه (0..1)
class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length < 2) { Usage(); return 1; }
        switch (args[0])
        {
            case "profile": return Profile(args[1], args.Length > 2 ? int.Parse(args[2]) : 32, args.Length > 3 ? int.Parse(args[3]) : 24);
            case "mean": return Mean(args[1], args.Length > 2 ? int.Parse(args[2]) : 32, args.Length > 3 ? int.Parse(args[3]) : 24);
            case "crop": return Crop(args[1], args);
            default: Usage(); return 1;
        }
    }

    static void Usage()
    {
        Console.WriteLine("img-crop profile <png> [rows] [cols]");
        Console.WriteLine("img-crop crop <png> <x> <y> <w> <h> <out.png>   (coords/size as fractions 0..1)");
    }

    static byte[] LoadPixels(string path, out int w, out int h)
    {
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.UriSource = new Uri(Path.GetFullPath(path));
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.EndInit();
        bi.Freeze();
        BitmapSource src = bi.Format == System.Windows.Media.PixelFormats.Bgra32
            ? bi
            : new FormatConvertedBitmap(bi, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        w = src.PixelWidth; h = src.PixelHeight;
        var px = new byte[w * h * 4];
        src.CopyPixels(px, w * 4, 0);
        return px;
    }

    static int Luma(byte[] px, int i)
    {
        // BGRA
        int b = px[i * 4], g = px[i * 4 + 1], r = px[i * 4 + 2];
        return (r * 299 + g * 587 + b * 114) / 1000;
    }

    static int Profile(string path, int rows, int cols)
    {
        var px = LoadPixels(path, out int w, out int h);
        Console.WriteLine($"size {w}x{h}");
        // هدر ستون‌ها (درصد x از چپ)
        Console.Write("      ");
        for (int c = 0; c < cols; c++) Console.Write($"{(int)(100.0 * c / cols),3}");
        Console.WriteLine("  <- x%");
        for (int r = 0; r < rows; r++)
        {
            int y0 = r * h / rows, y1 = (r + 1) * h / rows;
            Console.Write($"{(int)(100.0 * r / rows),3}%  ");
            for (int c = 0; c < cols; c++)
            {
                int x0 = c * w / cols, x1 = (c + 1) * w / cols;
                int dark = 0, total = 0;
                for (int y = y0; y < y1; y += 2)
                    for (int x = x0; x < x1; x += 2)
                    {
                        total++;
                        if (Luma(px, y * w + x) < 190) dark++;
                    }
                int pct = total == 0 ? 0 : dark * 100 / total;
                char ch = pct == 0 ? '.' : pct < 5 ? '1' : pct < 12 ? '2' : pct < 22 ? '3' : pct < 35 ? '4' : pct < 50 ? '5' : pct < 65 ? '6' : pct < 80 ? '7' : pct < 92 ? '8' : '9';
                Console.Write($"  {ch} ");
            }
            Console.WriteLine($" <- y {(int)(100.0 * y0 / h)}-{(int)(100.0 * y1 / h)}%");
        }
        return 0;
    }

    static int Mean(string path, int rows, int cols)
    {
        var px = LoadPixels(path, out int w, out int h);
        Console.WriteLine($"size {w}x{h}  (average luma per cell: .=>240, digits = tens of luma)");
        Console.Write("      ");
        for (int c = 0; c < cols; c++) Console.Write($"{(int)(100.0 * c / cols),3}");
        Console.WriteLine("  <- x%");
        for (int r = 0; r < rows; r++)
        {
            int y0 = r * h / rows, y1 = (r + 1) * h / rows;
            Console.Write($"{(int)(100.0 * r / rows),3}%  ");
            for (int c = 0; c < cols; c++)
            {
                int x0 = c * w / cols, x1 = (c + 1) * w / cols;
                long sum = 0; int total = 0;
                for (int y = y0; y < y1; y += 2)
                    for (int x = x0; x < x1; x += 2)
                    {
                        sum += Luma(px, y * w + x); total++;
                    }
                int avg = total == 0 ? 255 : (int)(sum / total);
                char ch = avg > 235 ? '.' : avg > 200 ? '9' : avg > 170 ? '8' : avg > 140 ? '7' : avg > 110 ? '6' : avg > 80 ? '5' : avg > 55 ? '4' : avg > 35 ? '3' : avg > 20 ? '2' : '1';
                Console.Write($"  {ch} ");
            }
            Console.WriteLine($" <- y {(int)(100.0 * y0 / h)}-{(int)(100.0 * y1 / h)}%");
        }
        return 0;
    }

    static int Crop(string path, string[] a)
    {
        // crop <png> <x> <y> <w> <h> <out.png>
        var px = LoadPixels(path, out int w, out int h);
        double fx = double.Parse(a[2]), fy = double.Parse(a[3]), fw = double.Parse(a[4]), fh = double.Parse(a[5]);
        int x0 = (int)(fx * w), y0 = (int)(fy * h), cw = (int)(fw * w), ch = (int)(fh * h);
        x0 = Math.Clamp(x0, 0, w - 1); y0 = Math.Clamp(y0, 0, h - 1);
        cw = Math.Clamp(cw, 1, w - x0); ch = Math.Clamp(ch, 1, h - y0);
        var wb = new WriteableBitmap(cw, ch, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
        var stride = w * 4;
        for (int y = 0; y < ch; y++)
        {
            var row = new byte[cw * 4];
            Array.Copy(px, ((y0 + y) * w + x0) * 4, row, 0, cw * 4);
            wb.WritePixels(new System.Windows.Int32Rect(0, y, cw, 1), row, cw * 4, 0);
        }
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(wb));
        using var fs = File.Create(a[6]);
        enc.Save(fs);
        Console.WriteLine($"cropped {a[6]}: {cw}x{ch} at ({x0},{y0})");
        return 0;
    }
}
