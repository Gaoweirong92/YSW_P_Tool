using System.IO.Compression;
using System.Xml.Linq;

namespace KittingChecker.Services;

/// <summary>
/// 直接从 xlsx 包（OOXML）中提取第一个工作表上、锚点位于指定行之后的照片。
/// 不依赖 Excel 组件，也不受 NPOI 图片 API 差异影响。
/// </summary>
public static class EmbeddedPhotoExtractor
{
    private static readonly XNamespace NsSheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace NsRelAttr = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace NsPackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace NsDrawing = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace NsDrawingMain = "http://schemas.openxmlformats.org/drawingml/2006/main";

    /// <summary>
    /// 返回锚点起始行大于等于 <paramref name="minRowOneBased"/> 的最大图片；找不到返回 null。
    /// </summary>
    public static byte[]? ExtractFirstSheetPhoto(string xlsxPath, int minRowOneBased)
    {
        using var zip = ZipFile.OpenRead(xlsxPath);

        var workbookEntry = FindEntry(zip, "xl/workbook.xml");
        if (workbookEntry == null)
        {
            return null;
        }

        var workbook = LoadXml(workbookEntry);
        var firstSheet = workbook.Root?
            .Element(NsSheet + "sheets")?
            .Elements(NsSheet + "sheet")
            .FirstOrDefault();
        var sheetRelId = firstSheet?.Attribute(NsRelAttr + "id")?.Value;
        if (string.IsNullOrEmpty(sheetRelId))
        {
            return null;
        }

        var workbookRels = LoadRelationships(zip, "xl/_rels/workbook.xml.rels");
        if (!workbookRels.TryGetValue(sheetRelId, out var sheetRel))
        {
            return null;
        }

        var sheetPart = ResolvePath("xl", sheetRel.Target);
        var sheetRelsPath = RelationshipPathFor(sheetPart);
        var sheetRels = LoadRelationships(zip, sheetRelsPath);

        var drawingRelsOnSheet = sheetRels.Values
            .Where(r => r.Type.EndsWith("/drawing", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var drawingImages = new List<(int? Row, byte[] Data)>();
        foreach (var drawingRel in drawingRelsOnSheet)
        {
            var drawingPart = ResolvePath(GetDirectory(sheetPart), drawingRel.Target);
            var drawingEntry = FindEntry(zip, drawingPart);
            if (drawingEntry == null)
            {
                continue;
            }

            var drawing = LoadXml(drawingEntry);
            var drawingRelsPath = RelationshipPathFor(drawingPart);
            var drawingRels = LoadRelationships(zip, drawingRelsPath);
            var baseDirectory = GetDirectory(drawingPart);

            foreach (var anchor in drawing.Root?.Elements() ?? Enumerable.Empty<XElement>())
            {
                int? excelRow = null;
                var from = anchor.Element(NsDrawing + "from");
                if (from != null &&
                    int.TryParse(from.Element(NsDrawing + "row")?.Value, out var zeroBasedRow))
                {
                    // 锚点行是 0 基，转换为 Excel 行号。
                    excelRow = zeroBasedRow + 1;
                }

                var embedId = anchor
                    .Descendants(NsDrawingMain + "blip")
                    .Select(blip => blip.Attribute(NsRelAttr + "embed")?.Value)
                    .FirstOrDefault(id => !string.IsNullOrEmpty(id));
                if (string.IsNullOrEmpty(embedId) ||
                    !drawingRels.TryGetValue(embedId, out var imageRel))
                {
                    continue;
                }

                var data = ReadEntryData(zip, ResolvePath(baseDirectory, imageRel.Target));
                if (data != null)
                {
                    drawingImages.Add((excelRow, data));
                }
            }
        }

        // 优先取锚点位于第 60 行之后的照片；多张时取文件最大（通常最清晰）的一张。
        var best = drawingImages
            .Where(item => item.Row is null || item.Row >= minRowOneBased)
            .OrderByDescending(item => item.Data.Length)
            .Select(item => item.Data)
            .FirstOrDefault();

        // 锚点行读取不到时，退而取该工作表内最大的图片。
        best ??= drawingImages
            .OrderByDescending(item => item.Data.Length)
            .Select(item => item.Data)
            .FirstOrDefault();

        // 兼容 WPS / Excel 的「嵌入单元格」图片（保存在 cellimages.xml，不在 drawing 中）。
        best ??= ExtractCellImage(zip);

        // 最后兜底：取包内最大的位图。
        best ??= ExtractLargestMedia(zip);

        return best;
    }

    private static byte[]? ReadEntryData(ZipArchive zip, string partName)
    {
        var entry = FindEntry(zip, partName);
        if (entry == null)
        {
            return null;
        }

        using var source = entry.Open();
        using var buffer = new MemoryStream();
        source.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static byte[]? ExtractCellImage(ZipArchive zip)
    {
        const string part = "xl/cellimages.xml";
        var entry = FindEntry(zip, part);
        if (entry == null)
        {
            return null;
        }

        var rels = LoadRelationships(zip, RelationshipPathFor(part));
        var document = LoadXml(entry);
        byte[]? best = null;
        foreach (var blip in document.Descendants(NsDrawingMain + "blip"))
        {
            var embedId = blip.Attribute(NsRelAttr + "embed")?.Value;
            if (string.IsNullOrEmpty(embedId) || !rels.TryGetValue(embedId, out var rel))
            {
                continue;
            }

            var data = ReadEntryData(zip, ResolvePath(GetDirectory(part), rel.Target));
            if (data != null && (best == null || data.Length > best.Length))
            {
                best = data;
            }
        }

        return best;
    }

    private static byte[]? ExtractLargestMedia(ZipArchive zip)
    {
        string[] rasterExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif" };
        byte[]? best = null;
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (!name.StartsWith("xl/media/", StringComparison.OrdinalIgnoreCase) ||
                !rasterExtensions.Contains(Path.GetExtension(name).ToLowerInvariant()))
            {
                continue;
            }

            using var source = entry.Open();
            using var buffer = new MemoryStream();
            source.CopyTo(buffer);
            var data = buffer.ToArray();
            if (best == null || data.Length > best.Length)
            {
                best = data;
            }
        }

        return best;
    }

    private sealed record Relationship(string Id, string Type, string Target);

    /// <summary>读取 rels 文件，返回 Id -> 关系。</summary>
    private static Dictionary<string, Relationship> LoadRelationships(ZipArchive zip, string relsPath)
    {
        var result = new Dictionary<string, Relationship>(StringComparer.Ordinal);
        var entry = FindEntry(zip, relsPath);
        if (entry == null)
        {
            return result;
        }

        var doc = LoadXml(entry);
        foreach (var node in doc.Root?.Elements(NsPackageRel + "Relationship") ?? Enumerable.Empty<XElement>())
        {
            var id = node.Attribute("Id")?.Value;
            var target = node.Attribute("Target")?.Value;
            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
            {
                result[id] = new Relationship(
                    id,
                    node.Attribute("Type")?.Value ?? string.Empty,
                    target);
            }
        }

        return result;
    }

    private static XDocument LoadXml(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }

    private static ZipArchiveEntry? FindEntry(ZipArchive zip, string partName)
    {
        var normalized = partName.Replace('\\', '/').TrimStart('/');
        return zip.Entries.FirstOrDefault(e =>
            string.Equals(e.FullName.Replace('\\', '/'), normalized, StringComparison.OrdinalIgnoreCase));
    }

    private static string GetDirectory(string partName)
    {
        var index = partName.LastIndexOf('/');
        return index < 0 ? string.Empty : partName[..index];
    }

    private static string RelationshipPathFor(string partName)
    {
        var directory = GetDirectory(partName);
        var file = partName[(partName.LastIndexOf('/') + 1)..];
        return string.IsNullOrEmpty(directory)
            ? $"_rels/{file}.rels"
            : $"{directory}/_rels/{file}.rels";
    }

    /// <summary>按 OOXML 规则把相对 Target 解析成包内绝对路径。</summary>
    private static string ResolvePath(string baseDirectory, string target)
    {
        if (target.StartsWith('/'))
        {
            return target.TrimStart('/');
        }

        var segments = new List<string>(
            baseDirectory.Split('/', StringSplitOptions.RemoveEmptyEntries));

        foreach (var segment in target.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (segments.Count > 0)
                {
                    segments.RemoveAt(segments.Count - 1);
                }

                continue;
            }

            segments.Add(segment);
        }

        return string.Join('/', segments);
    }
}