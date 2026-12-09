using System.Text.RegularExpressions;
using KittingChecker.Models;

namespace KittingChecker.Services;

/// <summary>
/// 校验照片中 VP / SE / CI 三个软件是否与表格一致：
/// 表格为空时照片中不应出现该软件，表格有版本时照片版本必须一致。
/// </summary>
public sealed class PhotoVersionVerifier
{
    /// <summary>
    /// 照片为 Windows「程序和功能」列表，按现场实际软件名匹配：
    /// VP = YOKOGAWA CENTUM VP，SE = YOKOGAWA ProSafe-RS，
    /// CI = CI Server 开头（如 CI Server R1.05.00 (r11609M)）。
    /// 若现场命名变化，只需调整此处的匹配表达式。
    /// </summary>
    private static readonly Dictionary<string, Regex> SoftwarePatterns = new()
    {
        ["VP"] = new Regex(@"CENTUM\s*VP", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        ["SE"] = new Regex(@"ProSafe[\s\-]*RS", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        ["CI"] = new Regex(@"\bC\s*[I1l]\s*Server\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)
    };

    private static readonly Regex VersionPattern =
        new(@"(?<![\d.])(\d{1,3}(?:\.\d{1,6}){1,5})(?![\d.])", RegexOptions.Compiled);

    public async Task<VersionCheckResult> VerifyAsync(byte[]? photoBytes, string? vpVersion, string? seVersion, string? ciVersion)
    {
        if (photoBytes is null || photoBytes.Length == 0)
        {
            return new VersionCheckResult
            {
                Status = CheckStatus.Mismatch,
                Summary = "未找到控制面板照片，无法校验版本。",
                Details = new[] { "请确认照片已插入第一个工作表第 60 行之后。" },
                FailureReason = "未找到控制面板照片"
            };
        }

        var ocr = await Task.Run(() => PaddleOcrService.Recognize(photoBytes));
        if (!ocr.Success)
        {
            // PaddleOCR 不可用时退回系统自带 OCR。
            ocr = await WindowsOcrService.RecognizeAsync(photoBytes);
        }

        if (!ocr.Success)
        {
            return new VersionCheckResult
            {
                Status = CheckStatus.Mismatch,
                Summary = "照片识别失败：" + ocr.Error,
                FailureReason = "照片识别失败：" + ocr.Error
            };
        }

        var lines = ocr.Text
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        // 快速模型没有识别到任何目标软件时，用精确模型重试一次，避免误判。
        if (!ContainsAnySoftware(lines))
        {
            var accurate = await Task.Run(() => PaddleOcrService.Recognize(photoBytes, fast: false));
            if (accurate.Success)
            {
                var accurateLines = accurate.Text
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (ContainsAnySoftware(accurateLines))
                {
                    ocr = accurate;
                    lines = accurateLines;
                }
            }
        }

        var ocrText = ocr.Text;

        if (lines.Length == 0)
        {
            return new VersionCheckResult
            {
                Status = CheckStatus.Mismatch,
                Summary = "照片中未识别到文字，无法校验版本。",
                FailureReason = "照片中未识别到文字",
                OcrText = ocrText
            };
        }

        var details = new List<string>();
        var failures = new List<string>();
        var vpMatch = FindSoftware(lines, "VP");
        var seMatch = FindSoftware(lines, "SE");
        var ciMatch = FindSoftware(lines, "CI");

        var allMatched = true;
        allMatched &= CheckOne("VP", vpVersion, vpMatch, details, failures);
        allMatched &= CheckOne("SE", seVersion, seMatch, details, failures);
        allMatched &= CheckOne("CI", ciVersion, ciMatch, details, failures);

        var vpPhoto = DescribePhotoVersion(vpMatch);
        var sePhoto = DescribePhotoVersion(seMatch);
        var ciPhoto = DescribePhotoVersion(ciMatch);

        return new VersionCheckResult
        {
            Status = allMatched ? CheckStatus.Pass : CheckStatus.Mismatch,
            Summary = allMatched
                ? "版本校验通过：VP / SE / CI 与照片一致。"
                : "版本校验不通过：照片中的软件版本与表格不一致。",
            Details = details,
            OcrText = ocrText,
            VpPhotoVersion = vpPhoto,
            SePhotoVersion = sePhoto,
            CiPhotoVersion = ciPhoto,
            FailureReason = allMatched ? string.Empty : string.Join("；", failures)
        };
    }

    private static bool ContainsAnySoftware(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            foreach (var pattern in SoftwarePatterns.Values)
            {
                if (pattern.IsMatch(line))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string? DescribePhotoVersion(SoftwareMatch match)
    {
        if (!match.Found)
        {
            return null;
        }

        return string.IsNullOrWhiteSpace(match.Version) ? "已安装（版本未知）" : match.Version;
    }

    private static bool CheckOne(string code, string? expected, SoftwareMatch match, List<string> details, List<string> failures)
    {
        var expectedText = string.IsNullOrWhiteSpace(expected) ? "（空）" : expected.Trim();

        if (string.IsNullOrWhiteSpace(expected))
        {
            if (!match.Found)
            {
                details.Add($"{code}：表格为空，照片中未出现该软件 ✓");
                return true;
            }

            details.Add($"{code}：表格为空，但照片中出现该软件（版本 {match.Version ?? "无法识别"}） ✗");
            failures.Add($"{code}：表格为空，照片中出现了该软件（{match.Version ?? "版本无法识别"}）");
            return false;
        }

        if (!match.Found)
        {
            details.Add($"{code}：表格为 {expectedText}，但照片中未找到该软件 ✗");
            failures.Add($"{code}：照片中未安装（表格为 {expectedText}）");
            return false;
        }

        if (string.IsNullOrWhiteSpace(match.Version))
        {
            details.Add($"{code}：照片中找到该软件，但无法识别版本号（期望 {expectedText}） ✗  识别行：{match.Line}");
            failures.Add($"{code}：版本无法识别（表格为 {expectedText}）");
            return false;
        }

        if (!VersionsEqual(expectedText, match.Version))
        {
            details.Add($"{code}：版本不一致，表格 {expectedText}，照片 {match.Version} ✗");
            failures.Add($"{code}：版本不一致（表格 {expectedText}，照片 {match.Version}）");
            return false;
        }

        details.Add($"{code}：表格 {expectedText}，照片 {match.Version} ✓");
        return true;
    }

    private static SoftwareMatch FindSoftware(IReadOnlyList<string> lines, string code)
    {
        var pattern = SoftwarePatterns[code];
        foreach (var line in lines)
        {
            if (!pattern.IsMatch(line))
            {
                continue;
            }

            return new SoftwareMatch(true, ExtractVersion(line), line);
        }

        return new SoftwareMatch(false, null, string.Empty);
    }

    private static string? ExtractVersion(string line)
    {
        var matches = VersionPattern.Matches(line);
        if (matches.Count == 0)
        {
            // 兼容 "7. 01. 10" 这类 OCR 空格断字。
            var compact = Regex.Replace(line, @"(?<=\d)\s+(?=[.\d])", string.Empty);
            matches = VersionPattern.Matches(compact);
        }

        return matches.Count == 0 ? null : matches[^1].Value;
    }

    private static bool VersionsEqual(string expected, string actual) =>
        // 要求表格与照片版本完全一致（仅忽略首尾空格和大小写）。
        string.Equals(expected.Trim(), actual.Trim(), StringComparison.OrdinalIgnoreCase);

    private readonly record struct SoftwareMatch(bool Found, string? Version, string Line);
}