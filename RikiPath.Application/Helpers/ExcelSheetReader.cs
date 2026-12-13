using ClosedXML.Excel;

using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using RikiPath.Application.Requests.Content;
using RikiPath.Application.Responses.Content;

namespace RikiPath.Application.Helpers
{
    /// <summary>1 dòng dữ liệu đã đọc từ Excel, key của Fields đã chuẩn hoá qua <see cref="ExcelSheetReader.Normalize"/>.</summary>
    public sealed class ExcelRow
    {
        public int RowNumber { get; init; }
        public Dictionary<string, string> Fields { get; init; } = new();
        internal List<string> MediaImportErrors { get; } = [];

        /// <summary>Lấy giá trị theo tên cột gốc (vd "Certificate Level Code") - tự chuẩn hoá để so khớp, không cần biết thứ tự cột.</summary>
        public string? Get(string headerName)
            => Fields.TryGetValue(ExcelSheetReader.Normalize(headerName), out var v) && v.Length > 0 ? v : null;

        public bool Has(string headerName) => Get(headerName) is not null;
    }

    /// <summary>
    /// Đọc Excel theo tên cột/tên sheet (KHÔNG hardcode index) bằng ClosedXML.
    /// Yêu cầu "Dynamic Columns" + "Dynamic Sheets" + "ignore case/spaces" nằm hết ở đây,
    /// mỗi ISheetImportHandler chỉ việc gọi row.Get("Tên cột") là lấy được giá trị.
    /// </summary>
    public static class ExcelSheetReader
    {
        public static XLWorkbook OpenWorkbook(Stream stream)
        {
            MemoryStream buffer;
            if (stream is MemoryStream existing && existing.CanSeek)
            {
                existing.Position = 0;
                buffer = existing;
            }
            else
            {
                buffer = new MemoryStream();
                stream.CopyTo(buffer);
                buffer.Position = 0;
            }

            try
            {
                return new XLWorkbook(buffer);
            }
            catch (ArgumentOutOfRangeException)
            {
                buffer.Position = 0;
                var sanitized = SanitizeStylesIfNeeded(buffer.ToArray());
                return new XLWorkbook(new MemoryStream(sanitized, writable: false));
            }
        }

        public static byte[] SaveWorkbookSafely(XLWorkbook workbook)
        {
            using var output = new MemoryStream();
            workbook.SaveAs(output);
            return SanitizeStylesIfNeeded(output.ToArray());
        }

        /// <summary>
        /// ClosedXML can emit out-of-range &lt;cellStyle xfId="..."/&gt; entries when re-saving third-party
        /// .xlsx files (e.g. ChatGPT/OpenXML minimal styles.xml), which later crashes XLWorkbook.LoadStyle
        /// with ArgumentOutOfRangeException. Strip any invalid style references in xl/styles.xml.
        /// </summary>
        private static byte[] SanitizeStylesIfNeeded(byte[] xlsxBytes)
        {
            try
            {
                using var input = new MemoryStream(xlsxBytes, writable: false);
                using var readArchive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
                var stylesEntry = readArchive.GetEntry("xl/styles.xml");
                if (stylesEntry is null) return xlsxBytes;

                XDocument doc;
                using (var entryStream = stylesEntry.Open())
                    doc = XDocument.Load(entryStream);

                var root = doc.Root;
                if (root is null) return xlsxBytes;
                var ns = root.Name.Namespace;
                var modified = false;

                var cellStyleXfsCount = root.Element(ns + "cellStyleXfs")?.Elements(ns + "xf").Count() ?? 0;
                var cellStyles = root.Element(ns + "cellStyles");
                if (cellStyles is not null)
                {
                    var invalid = cellStyles.Elements(ns + "cellStyle")
                        .Where(el => !int.TryParse(el.Attribute("xfId")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var xfId)
                            || xfId < 0 || xfId >= cellStyleXfsCount)
                        .ToList();
                    if (invalid.Count > 0)
                    {
                        foreach (var el in invalid) el.Remove();
                        var remaining = cellStyles.Elements(ns + "cellStyle").Count();
                        if (remaining == 0)
                            cellStyles.Remove();
                        else
                            cellStyles.SetAttributeValue("count", remaining);
                        modified = true;
                    }
                }

                if (!modified) return xlsxBytes;

                using var output = new MemoryStream(xlsxBytes.Length);
                using (var writeArchive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
                {
                    foreach (var entry in readArchive.Entries)
                    {
                        var dest = writeArchive.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                        if (string.Equals(entry.FullName, "xl/styles.xml", StringComparison.Ordinal))
                        {
                            using var destStream = dest.Open();
                            doc.Save(destStream);
                        }
                        else
                        {
                            using var srcStream = entry.Open();
                            using var destStream = dest.Open();
                            srcStream.CopyTo(destStream);
                        }
                    }
                }

                return output.ToArray();
            }
            catch
            {
                return xlsxBytes;
            }
        }

        public static WorkbookPreviewResponse ReadWorkbookPreview(Stream stream, string fileName, CancellationToken ct)
        {
            const int maxCells = 100_000;
            const int maxCharacters = 4_000_000;
            var culture = CultureInfo.GetCultureInfo("vi-VN");
            using var workbook = OpenWorkbook(stream);
            var sheets = new List<WorkbookPreviewSheet>();
            var cellCount = 0;
            var characterCount = 0;

            foreach (var sheet in workbook.Worksheets)
            {
                ct.ThrowIfCancellationRequested();
                if (sheet.Visibility != XLWorksheetVisibility.Visible) continue;
                var columns = new SortedDictionary<int, WorkbookPreviewColumn>();
                var rows = new SortedDictionary<int, WorkbookPreviewRow>();
                foreach (var cell in sheet.CellsUsed(XLCellsUsedOptions.Contents))
                {
                    ct.ThrowIfCancellationRequested();
                    var value = cell.HasFormula
                        ? (cell.CachedValue.IsBlank ? "=" + cell.FormulaA1 : cell.CachedValue.ToString(culture))
                        : cell.GetFormattedString(culture);
                    if (value.Length == 0) continue;
                    if (cellCount == maxCells || characterCount + value.Length > maxCharacters)
                    {
                        sheets.Add(new WorkbookPreviewSheet(sheet.Name, columns.Values.ToList(), rows.Values.ToList()));
                        return new WorkbookPreviewResponse(fileName, sheets, IsTruncated: true);
                    }

                    var column = cell.Address.ColumnNumber;
                    var row = cell.Address.RowNumber;
                    if (!rows.TryGetValue(row, out var previewRow))
                        rows[row] = previewRow = new WorkbookPreviewRow(row, new Dictionary<int, string>());
                    columns.TryAdd(column, new WorkbookPreviewColumn(column, cell.Address.ColumnLetter));
                    previewRow.Cells.Add(column, value);
                    if (cell.HasFormula)
                        (previewRow.FormulaColumns ??= []).Add(column);
                    else if (cell.DataType == XLDataType.Number)
                        (previewRow.NumericValues ??= [])[column] = cell.GetDouble().ToString("R", CultureInfo.InvariantCulture);
                    cellCount++;
                    characterCount += value.Length;
                }
                sheets.Add(new WorkbookPreviewSheet(sheet.Name, columns.Values.ToList(), rows.Values.ToList()));
            }

            return new WorkbookPreviewResponse(fileName, sheets, IsTruncated: false);
        }

        public static byte[] ApplyWorkbookEdits(Stream stream, IReadOnlyList<WorkbookCellEdit> edits, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            using var workbook = OpenWorkbook(stream);
            var visibleSheets = workbook.Worksheets.Where(sheet => sheet.Visibility == XLWorksheetVisibility.Visible)
                .ToDictionary(sheet => sheet.Name, StringComparer.Ordinal);
            var addresses = new HashSet<(string Sheet, int Row, int Column)>();
            foreach (var edit in edits)
            {
                ct.ThrowIfCancellationRequested();
                if (edit is null || string.IsNullOrWhiteSpace(edit.SheetName) ||
                    !visibleSheets.TryGetValue(edit.SheetName, out var sheet) ||
                    edit.Row is < 1 or > 1_048_576 || edit.Column is < 1 or > 16_384 ||
                    edit.Value is null || edit.Value.Length > 32_767)
                    throw new ArgumentException("Vị trí ô hoặc giá trị sửa không hợp lệ.");
                if (!addresses.Add((edit.SheetName, edit.Row, edit.Column)))
                    throw new ArgumentException("Một ô Excel chỉ được sửa một lần trong mỗi yêu cầu.");

                var cell = sheet.Cell(edit.Row, edit.Column);
                if (cell.HasFormula)
                    throw new ArgumentException($"Ô {cell.Address} trong sheet {sheet.Name} chứa công thức.");
                if (cell.IsMerged())
                {
                    var first = cell.MergedRange().FirstCell().Address;
                    if (first.RowNumber != edit.Row || first.ColumnNumber != edit.Column)
                        throw new ArgumentException($"Hãy sửa ô đầu tiên của vùng gộp tại {sheet.Name}!{first}.");
                }

                if (edit.Value.Length == 0)
                    cell.Clear(XLClearOptions.Contents);
                else if (cell.DataType == XLDataType.Number &&
                    double.TryParse(edit.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
                    double.IsFinite(number))
                    cell.Value = number;
                else if (cell.DataType == XLDataType.Boolean && bool.TryParse(edit.Value, out var flag))
                    cell.Value = flag;
                else
                    cell.Value = edit.Value;
            }

            return SaveWorkbookSafely(workbook);
        }

        /// <summary>Chuẩn hoá tên để so khớp: bỏ hết khoảng trắng, hạ thường. "Certificate Level Code" == "certificatelevelcode".</summary>
        public static string Normalize(string input)
            => string.IsNullOrWhiteSpace(input)
                ? string.Empty
                : new string(input.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToLowerInvariant();

        public static IXLWorksheet? FindSheet(XLWorkbook workbook, string wantedName)
        {
            var target = Normalize(wantedName);
            return workbook.Worksheets.FirstOrDefault(ws => Normalize(ws.Name) == target);
        }

        /// <summary>
        /// Đọc toàn bộ dòng dữ liệu của 1 sheet. Dòng đầu tiên có dữ liệu luôn được coi là header.
        /// Dòng trống hoàn toàn bị bỏ qua (không tính vào TotalRows).
        /// </summary>
        public static List<ExcelRow> ReadRows(IXLWorksheet sheet)
        {
            var result = new List<ExcelRow>();

            var headerRow = sheet.FirstRowUsed();
            var lastRow = sheet.LastRowUsed();
            if (headerRow is null || lastRow is null) return result;

            // column index -> tên cột đã chuẩn hoá. Cột header rỗng (file có cột thừa) bị bỏ qua.
            var headerMap = new Dictionary<int, string>();
            foreach (var cell in headerRow.CellsUsed())
            {
                var normalized = Normalize(cell.GetString());
                if (normalized.Length > 0) headerMap[cell.Address.ColumnNumber] = normalized;
            }

            for (var r = headerRow.RowNumber() + 1; r <= lastRow.RowNumber(); r++)
            {
                var xlRow = sheet.Row(r);
                if (xlRow.IsEmpty()) continue;

                var fields = new Dictionary<string, string>();
                var hasValue = false;
                foreach (var (colIndex, header) in headerMap)
                {
                    var value = xlRow.Cell(colIndex).GetString().Trim();
                    fields[header] = value;
                    if (value.Length > 0) hasValue = true;
                }

                if (!hasValue) continue; // dòng trống xét theo đúng các cột đã khai báo ở header

                result.Add(new ExcelRow { RowNumber = r, Fields = fields });
            }

            return result;
        }
    }
}
