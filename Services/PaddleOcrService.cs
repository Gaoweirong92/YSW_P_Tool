using System.Security.Cryptography;
using System.Text;
using PaddleOCRSharp;

namespace KittingChecker.Services;

/// <summary>
/// PaddleOCR 离线文字识别（自带模型，无需联网）。
/// 免费版单图文本块数量有限，这里按列切分识别后再按坐标合并成「行」。
/// </summary>
public static class PaddleOcrService
{
    private static readonly object SyncRoot = new();
    private static readonly Dictionary<string, string> TextCache = new();
    private static readonly Lazy<PaddleOCREngine> FastEngine = new(() => CreateEngine(fast: true), LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly Lazy<PaddleOCREngine> AccurateEngine = new(() => CreateEngine(fast: false), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>应用启动时在后台预加载快速模型，避免首次上传等待。</summary>
    public static void WarmUp()
    {
        try
        {
            _ = FastEngine.Value;
        }
        catch
        {
            // 预加载失败时留给正式识别时再报错
        }
    }

    /// <summary>识别图片；fast=false 时使用更精确的模型（用于快速模型没识别出目标的兜底）。</summary>
    public static OcrOutcome Recognize(byte[] imageBytes, bool fast = true)
    {
        try
        {
            var cacheKey = (fast ? "F:" : "A:") + Convert.ToHexString(SHA256.HashData(imageBytes));

            lock (SyncRoot)
            {
                if (TextCache.TryGetValue(cacheKey, out var cachedText))
                {
                    return new OcrOutcome { Success = true, Text = cachedText, LanguageTag = "paddle-cache" };
                }

                var engine = fast ? FastEngine.Value : AccurateEngine.Value;
                using var bitmap = new Bitmap(new MemoryStream(imageBytes));
                var blocks = new List<Block>();
                CollectBlocks(engine, bitmap, 0, blocks, 0);

                var text = blocks.Count == 0 ? string.Empty : BuildLines(blocks);
                if (TextCache.Count < 200)
                {
                    TextCache[cacheKey] = text;
                }

                return new OcrOutcome
                {
                    Success = true,
                    Text = text,
                    LanguageTag = fast ? "paddle-fast" : "paddle-accurate"
                };
            }
        }
        catch (Exception ex)
        {
            return new OcrOutcome { Success = false, Error = ex.Message };
        }
    }

    private static PaddleOCREngine CreateEngine(bool fast)
    {
        var parameter = new OCRParameter
        {
            use_gpu = false,
            enable_mkldnn = true,
            cpu_math_library_num_threads = Math.Max(2, Environment.ProcessorCount / 2),
            max_side_len = 1920,
            // 表格中的截图均为正向，关闭方向分类可明显减少单张识别耗时。
            use_angle_cls = !fast,
            rec_batch_num = 16
        };
        return new PaddleOCREngine(fast ? OCRModelConfig.V6_Small : null, parameter);
    }

    /// <summary>识别一张图；若免费版提示文本块过多，则拆成左右两半分别识别。</summary>
    private static void CollectBlocks(PaddleOCREngine engine, Bitmap bitmap, int offsetX, List<Block> blocks, int depth)
    {
        try
        {
            var result = engine.DetectText(bitmap);
            if (result?.TextBlocks == null)
            {
                return;
            }

            foreach (var block in result.TextBlocks)
            {
                if (string.IsNullOrWhiteSpace(block.Text) || block.BoxPoints.Count < 4)
                {
                    continue;
                }

                blocks.Add(new Block(
                    block.Text.Trim(),
                    block.BoxPoints.Min(point => point.Y),
                    block.BoxPoints.Max(point => point.Y),
                    offsetX + block.BoxPoints.Min(point => point.X)));
            }
        }
        catch (Exception ex) when (depth < 3 && ex.Message.Contains("box", StringComparison.OrdinalIgnoreCase))
        {
            var half = bitmap.Width / 2;
            if (half < 200)
            {
                throw;
            }

            using (var left = bitmap.Clone(new Rectangle(0, 0, half, bitmap.Height), bitmap.PixelFormat))
            {
                CollectBlocks(engine, left, offsetX, blocks, depth + 1);
            }

            using (var right = bitmap.Clone(new Rectangle(half, 0, bitmap.Width - half, bitmap.Height), bitmap.PixelFormat))
            {
                CollectBlocks(engine, right, offsetX + half, blocks, depth + 1);
            }
        }
    }

    private static string BuildLines(IEnumerable<Block> blocks)
    {
        var items = blocks.OrderBy(block => block.Top).ToList();
        if (items.Count == 0)
        {
            return string.Empty;
        }

        var averageHeight = items.Average(block => Math.Max(1, block.Bottom - block.Top));
        var lineThreshold = Math.Max(8, averageHeight * 0.6);

        var builder = new StringBuilder();
        var line = new List<Block>();
        double lineCenter = double.NaN;

        foreach (var block in items)
        {
            var center = (block.Top + block.Bottom) / 2.0;
            if (line.Count > 0 && Math.Abs(center - lineCenter) > lineThreshold)
            {
                builder.AppendLine(string.Join("   ", line.OrderBy(b => b.Left).Select(b => b.Text)));
                line.Clear();
            }

            line.Add(block);
            lineCenter = line.Count == 1
                ? center
                : line.Average(b => (b.Top + b.Bottom) / 2.0);
        }

        if (line.Count > 0)
        {
            builder.AppendLine(string.Join("   ", line.OrderBy(b => b.Left).Select(b => b.Text)));
        }

        return builder.ToString();
    }

    private readonly record struct Block(string Text, int Top, int Bottom, int Left);
}