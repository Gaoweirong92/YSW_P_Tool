using System.Globalization;
using KittingChecker.Models;
using NPOI.SS.UserModel;
using NPOI.SS.Util;

namespace KittingChecker.Services;

/// <summary>
/// 解析 Global PC Kitting Sheet（第一个工作表）：
/// VP 版本取 B14、SE 版本取 B15、CI 版本取 B27，同时读取交付信息与第 60 行之后内嵌的照片。
/// </summary>
public sealed class ExcelKittingReader
{
    private const string AddressDeliveryDate = "B6";
    private const string AddressDeliveredTo = "B7";
    private const string AddressVpVersion = "B14";
    private const string AddressSeVersion = "B15";
    private const string AddressCiVersion = "B27";
    private const string AddressKittingTagNo = "B37";
    private const string AddressKittingDate = "B54";

    /// <summary>照片位于表格第 60 行之后。</summary>
    private const int PhotoStartRow = 60;

    private static readonly string[] DateFormats =
    {
        "yyyy/M/d", "yyyy/M/dd", "yyyy/MM/dd", "yyyy-MM-dd", "yyyy-M-d", "yyyy.MM.dd",
        "d/M/yyyy", "dd/MM/yyyy", "M/d/yyyy", "MM/dd/yyyy", "yyyy年M月d日"
    };

    private readonly DataFormatter _formatter = new(CultureInfo.InvariantCulture);

    public KittingImportResult Read(string filePath)
    {
        var result = new KittingImportResult
        {
            ExcelFileName = Path.GetFileName(filePath),
            ExcelPath = filePath
        };

        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var workbook = WorkbookFactory.Create(stream);

            if (workbook.NumberOfSheets == 0)
            {
                result.Errors.Add("工作簿中没有工作表。");
                return result;
            }

            var sheet = workbook.GetSheetAt(0);

            result.DeliveryDate = ReadDate(sheet, AddressDeliveryDate);
            result.DeliveredTo = ReadText(sheet, AddressDeliveredTo) ?? string.Empty;
            result.VpVersion = ReadText(sheet, AddressVpVersion);
            result.SeVersion = ReadText(sheet, AddressSeVersion);
            result.CiVersion = ReadText(sheet, AddressCiVersion);
            result.KittingTagNo = ReadText(sheet, AddressKittingTagNo) ?? string.Empty;
            result.KittingDate = ReadDate(sheet, AddressKittingDate);
        }
        catch (Exception ex)
        {
            result.Errors.Add("无法读取 Excel 文件：" + ex.Message);
            return result;
        }

        if (string.IsNullOrWhiteSpace(result.DeliveredTo))
        {
            result.Errors.Add($"未读取到 Delivered to（{AddressDeliveredTo}），无法生成唯一记录。");
        }

        if (string.IsNullOrWhiteSpace(result.KittingTagNo))
        {
            result.Errors.Add($"未读取到 Kitting Tag No（{AddressKittingTagNo}），无法生成唯一记录。");
        }

        // 照片在第 60 行之后，单独从 OOXML 包中提取，避免依赖 Excel 组件。
        try
        {
            result.PhotoBytes = EmbeddedPhotoExtractor.ExtractFirstSheetPhoto(filePath, PhotoStartRow);
        }
        catch (Exception)
        {
            // 照片提取失败按未找到照片处理，版本校验会判定为不一致。
            result.PhotoBytes = null;
        }

        return result;
    }

    private string? ReadText(ISheet sheet, string address)
    {
        var cell = GetCell(sheet, address);
        if (cell == null)
        {
            return null;
        }

        var text = _formatter.FormatCellValue(cell).Trim();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private DateTime? ReadDate(ISheet sheet, string address)
    {
        var cell = GetCell(sheet, address);
        if (cell == null)
        {
            return null;
        }

        try
        {
            if (cell.CellType == CellType.Numeric)
            {
                if (DateUtil.IsCellDateFormatted(cell))
                {
                    return cell.DateCellValue;
                }

                var serial = cell.NumericCellValue;
                // 未套用日期格式但落在合理日期区间时，按 Excel 序列号处理。
                if (serial is > 20000 and < 80000)
                {
                    return DateTime.FromOADate(serial);
                }

                return null;
            }

            var text = _formatter.FormatCellValue(cell).Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            if (DateTime.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
                DateTime.TryParse(text, CultureInfo.GetCultureInfo("zh-CN"), DateTimeStyles.None, out date) ||
                DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
            {
                return date;
            }

            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static ICell? GetCell(ISheet sheet, string address)
    {
        var reference = new CellReference(address);
        return sheet.GetRow(reference.Row)?.GetCell(reference.Col);
    }
}