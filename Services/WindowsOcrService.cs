using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace KittingChecker.Services;

public sealed class OcrOutcome
{
    public bool Success { get; init; }

    public string Text { get; init; } = string.Empty;

    public string Error { get; init; } = string.Empty;

    public string LanguageTag { get; init; } = string.Empty;
}

/// <summary>基于 Windows 自带 OCR 引擎（Windows.Media.Ocr）识别照片文字，无需额外安装组件。</summary>
public static class WindowsOcrService
{
    public static async Task<OcrOutcome> RecognizeAsync(byte[] imageBytes)
    {
        try
        {
            var engine = CreateEngine(out var languageTag);
            if (engine == null)
            {
                return new OcrOutcome { Success = false, Error = "系统未安装可用的 OCR 语言包（可在 Windows 设置中安装语言功能后重试）" };
            }

            using var stream = new MemoryStream(imageBytes);
            using var randomAccessStream = stream.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(randomAccessStream);

            SoftwareBitmap bitmap;
            var maxDimension = (uint)OcrEngine.MaxImageDimension;
            if (decoder.PixelWidth > maxDimension || decoder.PixelHeight > maxDimension)
            {
                var scale = Math.Min((double)maxDimension / decoder.PixelWidth, (double)maxDimension / decoder.PixelHeight);
                var transform = new BitmapTransform
                {
                    ScaledWidth = (uint)Math.Max(1, Math.Floor(decoder.PixelWidth * scale)),
                    ScaledHeight = (uint)Math.Max(1, Math.Floor(decoder.PixelHeight * scale))
                };
                bitmap = await decoder.GetSoftwareBitmapAsync(
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Premultiplied,
                    transform,
                    ExifOrientationMode.IgnoreExifOrientation,
                    ColorManagementMode.DoNotColorManage);
            }
            else
            {
                bitmap = await decoder.GetSoftwareBitmapAsync();
            }

            using (bitmap)
            {
                var result = await engine.RecognizeAsync(bitmap);
                var text = string.Join('\n', result.Lines.Select(line => line.Text));
                return new OcrOutcome { Success = true, Text = text, LanguageTag = languageTag };
            }
        }
        catch (Exception ex)
        {
            return new OcrOutcome { Success = false, Error = ex.Message };
        }
    }

    private static OcrEngine? CreateEngine(out string languageTag)
    {
        languageTag = string.Empty;

        var languages = OcrEngine.AvailableRecognizerLanguages;
        var english = languages.FirstOrDefault(l =>
            l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        if (english != null && OcrEngine.TryCreateFromLanguage(english) is { } englishEngine)
        {
            languageTag = english.LanguageTag;
            return englishEngine;
        }

        if (OcrEngine.TryCreateFromUserProfileLanguages() is { } profileEngine)
        {
            languageTag = profileEngine.RecognizerLanguage.LanguageTag;
            return profileEngine;
        }

        foreach (var language in languages)
        {
            if (OcrEngine.TryCreateFromLanguage(language) is { } engine)
            {
                languageTag = language.LanguageTag;
                return engine;
            }
        }

        return null;
    }
}