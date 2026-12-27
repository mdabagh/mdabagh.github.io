using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

// Usage: pdf-ocr <input-dir-with-pngs-or-pdf-images> <output-dir> [pattern]
// For each *.png file (sorted), run Windows OCR and write <name>.txt next to output.

var inputDir = args[0];
var outputDir = args[1];
var pattern = args.Length > 2 ? args[2] : "*.png";

Directory.CreateDirectory(outputDir);

var engine = OcrEngine.TryCreateFromUserProfileLanguages()
    ?? OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en"));
if (engine is null)
{
    Console.Error.WriteLine("No OCR engine available.");
    return 1;
}

var files = Directory.GetFiles(inputDir, pattern)
    .Where(f => !Path.GetFileName(f).Contains("-img"))
    .OrderBy(f => f).ToArray();
Console.WriteLine($"OCR engine: {engine.RecognizerLanguage?.LanguageTag}; files: {files.Length}");

int i = 0;
foreach (var path in files)
{
    i++;
    var name = Path.GetFileNameWithoutExtension(path);
    try
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        using var stream = await file.OpenAsync(FileAccessMode.Read);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var bmp = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(bmp);
        var outPath = Path.Combine(outputDir, name + ".txt");
        await File.WriteAllTextAsync(outPath, result.Text);
        Console.WriteLine($"{i}/{files.Length} {name} -> {result.Text.Length} chars");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"{i}/{files.Length} {name} FAILED: {ex.Message}");
    }
}
return 0;
