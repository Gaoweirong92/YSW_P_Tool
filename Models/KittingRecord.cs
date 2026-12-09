namespace KittingChecker.Models;

/// <summary>
/// 一条 Kitting Sheet 记录，(DeliveredTo, KittingTagNo) 为业务唯一键。
/// </summary>
public sealed class KittingRecord
{
    public long Id { get; set; }

    public DateTime? DeliveryDate { get; set; }

    public string DeliveredTo { get; set; } = string.Empty;

    public string? VpVersion { get; set; }

    public string? SeVersion { get; set; }

    public string? CiVersion { get; set; }

    public string KittingTagNo { get; set; } = string.Empty;

    public DateTime? KittingDate { get; set; }

    public string ExcelFileName { get; set; } = string.Empty;

    public string? ExcelPath { get; set; }

    /// <summary>通过 / 不一致</summary>
    public string VerificationStatus { get; set; } = string.Empty;

    public string VerificationMessage { get; set; } = string.Empty;

    /// <summary>照片中检测到的 VP / SE / CI 版本。</summary>
    public string? PhotoVpVersion { get; set; }

    public string? PhotoSeVersion { get; set; }

    public string? PhotoCiVersion { get; set; }

    /// <summary>校验不通过的具体原因，通过时为空。</summary>
    public string? FailureReason { get; set; }

    public DateTime UploadedAt { get; set; }
}

/// <summary>列表查询条件，空值表示不过滤。</summary>
public sealed class KittingQuery
{
    public string? DeliveredTo { get; set; }

    public string? KittingTagNo { get; set; }

    public DateTime? DeliveryDateFrom { get; set; }

    public DateTime? DeliveryDateTo { get; set; }

    public DateTime? KittingDateFrom { get; set; }

    public DateTime? KittingDateTo { get; set; }

    public DateTime? UploadDateFrom { get; set; }

    public DateTime? UploadDateTo { get; set; }

    public string? Status { get; set; }
}