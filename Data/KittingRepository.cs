using System.Globalization;
using System.Text;
using KittingChecker.Models;
using Microsoft.Data.Sqlite;

namespace KittingChecker.Data;

/// <summary>SQLite 持久化：KittingRecords 表，DeliveredTo + KittingTagNo 唯一。</summary>
public sealed class KittingRepository
{
    private const string DateFormat = "yyyy-MM-dd";
    private const string TimestampFormat = "yyyy-MM-dd HH:mm:ss";

    private readonly string _connectionString;

    public string DatabasePath { get; }

    public KittingRepository(string databasePath)
    {
        DatabasePath = databasePath;
        var directory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString();
        Initialize();
    }

    private void Initialize()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            CREATE TABLE IF NOT EXISTS KittingRecords (
                Id                 INTEGER PRIMARY KEY AUTOINCREMENT,
                DeliveryDate       TEXT NULL,
                DeliveredTo        TEXT NOT NULL,
                VpVersion          TEXT NULL,
                SeVersion          TEXT NULL,
                CiVersion          TEXT NULL,
                KittingTagNo       TEXT NOT NULL,
                KittingDate        TEXT NULL,
                ExcelFileName      TEXT NOT NULL,
                ExcelPath          TEXT NULL,
                VerificationStatus TEXT NOT NULL,
                VerificationMessage TEXT NULL,
                PhotoVpVersion     TEXT NULL,
                PhotoSeVersion     TEXT NULL,
                PhotoCiVersion     TEXT NULL,
                FailureReason      TEXT NULL,
                UploadedAt         TEXT NOT NULL,
                CONSTRAINT UQ_Kitting_DeliveredTo_Tag UNIQUE (DeliveredTo, KittingTagNo)
            );
            """;
        command.ExecuteNonQuery();

        // 兼容旧数据库：缺列时自动补齐。
        EnsureColumn(connection, "PhotoVpVersion", "TEXT NULL");
        EnsureColumn(connection, "PhotoSeVersion", "TEXT NULL");
        EnsureColumn(connection, "PhotoCiVersion", "TEXT NULL");
        EnsureColumn(connection, "FailureReason", "TEXT NULL");

        // 旧版本会把未安装写成“未安装”，统一改为空。
        using var cleanup = connection.CreateCommand();
        cleanup.CommandText =
            """
            UPDATE KittingRecords SET PhotoVpVersion = NULL WHERE PhotoVpVersion = '未安装';
            UPDATE KittingRecords SET PhotoSeVersion = NULL WHERE PhotoSeVersion = '未安装';
            UPDATE KittingRecords SET PhotoCiVersion = NULL WHERE PhotoCiVersion = '未安装';
            """;
        cleanup.ExecuteNonQuery();
    }

    private static void EnsureColumn(SqliteConnection connection, string columnName, string definition)
    {
        var exists = false;
        using (var check = connection.CreateCommand())
        {
            check.CommandText = "PRAGMA table_info(KittingRecords);";
            using var reader = check.ExecuteReader();
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
                {
                    exists = true;
                    break;
                }
            }
        }

        if (exists)
        {
            return;
        }

        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE KittingRecords ADD COLUMN {columnName} {definition};";
        alter.ExecuteNonQuery();
    }

    /// <summary>按唯一键新增或更新，返回 true 表示新增，false 表示更新。</summary>
    public bool Upsert(KittingRecord record)
    {
        using var connection = Open();

        bool exists;
        using (var check = connection.CreateCommand())
        {
            check.CommandText =
                "SELECT COUNT(1) FROM KittingRecords WHERE DeliveredTo = $deliveredTo AND KittingTagNo = $tag;";
            check.Parameters.AddWithValue("$deliveredTo", record.DeliveredTo);
            check.Parameters.AddWithValue("$tag", record.KittingTagNo);
            exists = Convert.ToInt64(check.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
        }

        record.UploadedAt = DateTime.Now;

        using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO KittingRecords
                (DeliveryDate, DeliveredTo, VpVersion, SeVersion, CiVersion, KittingTagNo, KittingDate,
                 ExcelFileName, ExcelPath, VerificationStatus, VerificationMessage,
                 PhotoVpVersion, PhotoSeVersion, PhotoCiVersion, FailureReason, UploadedAt)
            VALUES
                ($deliveryDate, $deliveredTo, $vp, $se, $ci, $tag, $kittingDate,
                 $fileName, $filePath, $status, $message,
                 $photoVp, $photoSe, $photoCi, $failureReason, $uploadedAt)
            ON CONFLICT(DeliveredTo, KittingTagNo) DO UPDATE SET
                DeliveryDate        = excluded.DeliveryDate,
                VpVersion           = excluded.VpVersion,
                SeVersion           = excluded.SeVersion,
                CiVersion           = excluded.CiVersion,
                KittingDate         = excluded.KittingDate,
                ExcelFileName       = excluded.ExcelFileName,
                ExcelPath           = excluded.ExcelPath,
                VerificationStatus  = excluded.VerificationStatus,
                VerificationMessage = excluded.VerificationMessage,
                PhotoVpVersion      = excluded.PhotoVpVersion,
                PhotoSeVersion      = excluded.PhotoSeVersion,
                PhotoCiVersion      = excluded.PhotoCiVersion,
                FailureReason       = excluded.FailureReason,
                UploadedAt          = excluded.UploadedAt;
            """;

        command.Parameters.AddWithValue("$deliveryDate", ToDbValue(record.DeliveryDate?.ToString(DateFormat, CultureInfo.InvariantCulture)));
        command.Parameters.AddWithValue("$deliveredTo", record.DeliveredTo);
        command.Parameters.AddWithValue("$vp", ToDbValue(record.VpVersion));
        command.Parameters.AddWithValue("$se", ToDbValue(record.SeVersion));
        command.Parameters.AddWithValue("$ci", ToDbValue(record.CiVersion));
        command.Parameters.AddWithValue("$tag", record.KittingTagNo);
        command.Parameters.AddWithValue("$kittingDate", ToDbValue(record.KittingDate?.ToString(DateFormat, CultureInfo.InvariantCulture)));
        command.Parameters.AddWithValue("$fileName", record.ExcelFileName);
        command.Parameters.AddWithValue("$filePath", ToDbValue(record.ExcelPath));
        command.Parameters.AddWithValue("$status", record.VerificationStatus);
        command.Parameters.AddWithValue("$message", ToDbValue(record.VerificationMessage));
        command.Parameters.AddWithValue("$photoVp", ToDbValue(record.PhotoVpVersion));
        command.Parameters.AddWithValue("$photoSe", ToDbValue(record.PhotoSeVersion));
        command.Parameters.AddWithValue("$photoCi", ToDbValue(record.PhotoCiVersion));
        command.Parameters.AddWithValue("$failureReason", ToDbValue(record.FailureReason));
        command.Parameters.AddWithValue("$uploadedAt", record.UploadedAt.ToString(TimestampFormat, CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();

        return !exists;
    }

    public void Delete(long id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM KittingRecords WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public List<KittingRecord> Query(KittingQuery query)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();

        var sql = new StringBuilder(
            """
            SELECT Id, DeliveryDate, DeliveredTo, VpVersion, SeVersion, CiVersion, KittingTagNo,
                   KittingDate, ExcelFileName, ExcelPath, VerificationStatus, VerificationMessage,
                   PhotoVpVersion, PhotoSeVersion, PhotoCiVersion, FailureReason, UploadedAt
            FROM KittingRecords
            WHERE 1 = 1
            """);

        if (!string.IsNullOrWhiteSpace(query.DeliveredTo))
        {
            sql.Append(" AND DeliveredTo LIKE $deliveredTo");
            command.Parameters.AddWithValue("$deliveredTo", "%" + query.DeliveredTo.Trim() + "%");
        }

        if (!string.IsNullOrWhiteSpace(query.KittingTagNo))
        {
            sql.Append(" AND KittingTagNo LIKE $kittingTagNo");
            command.Parameters.AddWithValue("$kittingTagNo", "%" + query.KittingTagNo.Trim() + "%");
        }

        if (query.DeliveryDateFrom.HasValue)
        {
            sql.Append(" AND DeliveryDate >= $deliveryFrom");
            command.Parameters.AddWithValue("$deliveryFrom", query.DeliveryDateFrom.Value.ToString(DateFormat, CultureInfo.InvariantCulture));
        }

        if (query.DeliveryDateTo.HasValue)
        {
            sql.Append(" AND DeliveryDate <= $deliveryTo");
            command.Parameters.AddWithValue("$deliveryTo", query.DeliveryDateTo.Value.ToString(DateFormat, CultureInfo.InvariantCulture));
        }

        if (query.KittingDateFrom.HasValue)
        {
            sql.Append(" AND KittingDate >= $kittingFrom");
            command.Parameters.AddWithValue("$kittingFrom", query.KittingDateFrom.Value.ToString(DateFormat, CultureInfo.InvariantCulture));
        }

        if (query.KittingDateTo.HasValue)
        {
            sql.Append(" AND KittingDate <= $kittingTo");
            command.Parameters.AddWithValue("$kittingTo", query.KittingDateTo.Value.ToString(DateFormat, CultureInfo.InvariantCulture));
        }

        if (query.UploadDateFrom.HasValue)
        {
            sql.Append(" AND UploadedAt >= $uploadFrom");
            command.Parameters.AddWithValue(
                "$uploadFrom",
                query.UploadDateFrom.Value.ToString("yyyy-MM-dd 00:00:00", CultureInfo.InvariantCulture));
        }

        if (query.UploadDateTo.HasValue)
        {
            sql.Append(" AND UploadedAt < $uploadTo");
            command.Parameters.AddWithValue(
                "$uploadTo",
                query.UploadDateTo.Value.Date.AddDays(1).ToString(TimestampFormat, CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            sql.Append(" AND VerificationStatus = $status");
            command.Parameters.AddWithValue("$status", query.Status.Trim());
        }

        sql.Append(" ORDER BY UploadedAt DESC, Id DESC;");
        command.CommandText = sql.ToString();

        var records = new List<KittingRecord>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            records.Add(new KittingRecord
            {
                Id = reader.GetInt64(0),
                DeliveryDate = ParseDate(reader.IsDBNull(1) ? null : reader.GetString(1)),
                DeliveredTo = reader.GetString(2),
                VpVersion = reader.IsDBNull(3) ? null : reader.GetString(3),
                SeVersion = reader.IsDBNull(4) ? null : reader.GetString(4),
                CiVersion = reader.IsDBNull(5) ? null : reader.GetString(5),
                KittingTagNo = reader.GetString(6),
                KittingDate = ParseDate(reader.IsDBNull(7) ? null : reader.GetString(7)),
                ExcelFileName = reader.GetString(8),
                ExcelPath = reader.IsDBNull(9) ? null : reader.GetString(9),
                VerificationStatus = reader.GetString(10),
                VerificationMessage = reader.IsDBNull(11) ? string.Empty : reader.GetString(11),
                PhotoVpVersion = reader.IsDBNull(12) ? null : reader.GetString(12),
                PhotoSeVersion = reader.IsDBNull(13) ? null : reader.GetString(13),
                PhotoCiVersion = reader.IsDBNull(14) ? null : reader.GetString(14),
                FailureReason = reader.IsDBNull(15) ? null : reader.GetString(15),
                UploadedAt = DateTime.TryParse(reader.GetString(16), CultureInfo.InvariantCulture, DateTimeStyles.None, out var uploadedAt)
                    ? uploadedAt
                    : DateTime.MinValue
            });
        }

        return records;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private static object ToDbValue(string? value) =>
        string.IsNullOrWhiteSpace(value) ? DBNull.Value : value.Trim();

    private static DateTime? ParseDate(string? value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
}