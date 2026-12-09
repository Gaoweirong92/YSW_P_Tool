namespace KittingChecker.Models;

/// <summary>Excel 解析结果。</summary>
public sealed class KittingImportResult
{
    public string ExcelFileName { get; set; } = string.Empty;

    public string ExcelPath { get; set; } = string.Empty;

    public DateTime? DeliveryDate { get; set; }

    public string DeliveredTo { get; set; } = string.Empty;

    public string? VpVersion { get; set; }

    public string? SeVersion { get; set; }

    public string? CiVersion { get; set; }

    public string KittingTagNo { get; set; } = string.Empty;

    public DateTime? KittingDate { get; set; }

    /// <summary>表格第 60 行之后内嵌的控制面板照片。</summary>
    public byte[]? PhotoBytes { get; set; }

    public List<string> Errors { get; } = new();

    public bool IsValid => Errors.Count == 0;
}