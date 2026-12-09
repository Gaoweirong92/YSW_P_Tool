using System.Text;
using KittingChecker.Data;
using KittingChecker.Models;
using KittingChecker.Services;

namespace KittingChecker;

/// <summary>
/// 命令行自检：KittingChecker.exe --selftest &lt;xlsx&gt; [输出文件] [数据库文件]
/// 用于验证 Excel 解析、照片 OCR 校验与数据库读写。
/// </summary>
internal static class SelfTest
{
    public static async Task RunAsync(string xlsxPath, string? outputPath, string? databasePath = null)
    {
        var output = new StringBuilder();

        try
        {
            var reader = new ExcelKittingReader();
            var parsed = reader.Read(xlsxPath);

            output.AppendLine("==== EXCEL ====");
            output.AppendLine($"文件: {parsed.ExcelFileName}");
            output.AppendLine($"Delivery Date: {parsed.DeliveryDate:yyyy-MM-dd}");
            output.AppendLine($"Delivered to: {parsed.DeliveredTo}");
            output.AppendLine($"VP: {parsed.VpVersion ?? "(空)"}");
            output.AppendLine($"SE: {parsed.SeVersion ?? "(空)"}");
            output.AppendLine($"CI: {parsed.CiVersion ?? "(空)"}");
            output.AppendLine($"Kitting Tag No: {parsed.KittingTagNo}");
            output.AppendLine($"Kitting Date: {parsed.KittingDate:yyyy-MM-dd}");
            output.AppendLine($"照片字节: {parsed.PhotoBytes?.Length ?? 0}");
            foreach (var error in parsed.Errors) output.AppendLine("错误: " + error);

            output.AppendLine();
            output.AppendLine("==== PHOTO CHECK ====");
            var check = await new PhotoVersionVerifier()
                .VerifyAsync(parsed.PhotoBytes, parsed.VpVersion, parsed.SeVersion, parsed.CiVersion);
            output.AppendLine($"状态: {check.StatusText}");
            output.AppendLine($"摘要: {check.Summary}");
            output.AppendLine($"照片版本: VP={check.VpPhotoVersion ?? "(空)"} SE={check.SePhotoVersion ?? "(空)"} CI={check.CiPhotoVersion ?? "(空)"}");
            output.AppendLine($"不通过原因: {check.FailureReason}");
            foreach (var detail in check.Details) output.AppendLine("  " + detail);
            output.AppendLine();
            output.AppendLine("---- OCR TEXT ----");
            output.AppendLine(check.OcrText);

            output.AppendLine();
            output.AppendLine("==== DATABASE ====");
            var dbPath = string.IsNullOrWhiteSpace(databasePath)
                ? Path.Combine(Path.GetTempPath(), "kitting_selftest.db")
                : databasePath;
            if (string.IsNullOrWhiteSpace(databasePath) && File.Exists(dbPath)) File.Delete(dbPath);

            var repository = new KittingRepository(dbPath);
            var record = new KittingRecord
            {
                DeliveryDate = parsed.DeliveryDate,
                DeliveredTo = parsed.DeliveredTo,
                VpVersion = parsed.VpVersion,
                SeVersion = parsed.SeVersion,
                CiVersion = parsed.CiVersion,
                KittingTagNo = parsed.KittingTagNo,
                KittingDate = parsed.KittingDate,
                ExcelFileName = parsed.ExcelFileName,
                ExcelPath = parsed.ExcelPath,
                VerificationStatus = check.StatusText,
                VerificationMessage = check.Summary,
                PhotoVpVersion = check.VpPhotoVersion,
                PhotoSeVersion = check.SePhotoVersion,
                PhotoCiVersion = check.CiPhotoVersion,
                FailureReason = check.FailureReason
            };

            output.AppendLine($"首次 Upsert 为新增: {repository.Upsert(record)}");
            output.AppendLine($"再次 Upsert 为新增: {repository.Upsert(record)}");
            output.AppendLine($"按唯一键过滤条数: {repository.Query(new KittingQuery { KittingTagNo = parsed.KittingTagNo, DeliveredTo = parsed.DeliveredTo }).Count}");
            output.AppendLine($"按状态过滤条数({check.StatusText}): {repository.Query(new KittingQuery { Status = check.StatusText }).Count}");
            var all = repository.Query(new KittingQuery());
            output.AppendLine($"总记录数: {all.Count}");
            foreach (var item in all)
            {
                output.AppendLine($"  {item.Id} | {item.DeliveredTo} | {item.KittingTagNo} | VP表格={item.VpVersion} | VP照片={item.PhotoVpVersion} | 状态={item.VerificationStatus} | 原因={item.FailureReason} | {item.UploadedAt:yyyy-MM-dd HH:mm:ss}");
            }
        }
        catch (Exception ex)
        {
            output.AppendLine("自检异常: " + ex);
        }

        var target = outputPath ?? Path.Combine(Path.GetTempPath(), "kitting_selftest.txt");
        File.WriteAllText(target, output.ToString(), new UTF8Encoding(false));
    }
}