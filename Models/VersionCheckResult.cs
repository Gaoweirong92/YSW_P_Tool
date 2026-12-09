namespace KittingChecker.Models;

public enum CheckStatus
{
    Pass,
    Mismatch
}

/// <summary>照片版本校验结果。</summary>
public sealed class VersionCheckResult
{
    public CheckStatus Status { get; init; }

    public string Summary { get; init; } = string.Empty;

    public IReadOnlyList<string> Details { get; init; } = Array.Empty<string>();

    /// <summary>OCR 原始识别文本，便于人工复核。</summary>
    public string OcrText { get; init; } = string.Empty;

    /// <summary>照片中检测到的 VP / SE / CI 版本，未安装时为“未安装”。</summary>
    public string? VpPhotoVersion { get; init; }

    public string? SePhotoVersion { get; init; }

    public string? CiPhotoVersion { get; init; }

    /// <summary>不通过的具体原因，通过时为空。</summary>
    public string FailureReason { get; init; } = string.Empty;

    public string StatusText => Status switch
    {
        CheckStatus.Pass => "通过",
        _ => "不一致"
    };
}