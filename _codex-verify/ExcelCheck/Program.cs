using ClosedXML.Excel;
using RikiPath.Application.Handlers;
using RikiPath.Application.Helpers;
using RikiPath.Application.Responses.Content;
using RikiPath.Domain.Enums;

var root = args[0];
var names = new[] { "Certificate Lesson.xlsx", "Topic Lesson.xlsx", "PracticeExercise.xlsx", "MockTest.xlsx", "Placement.xlsx" };
var handlers = new[] { "Lesson", "Kanji", "Grammar Pattern", "Vocabulary", "Practice Exercise", "Mock Test" }
    .Select(name => (ISheetImportHandler)new Stub(name)).ToArray();
foreach (var name in names)
{
    using var source = new XLWorkbook(Path.Combine(root, name));
    if (!ZipExcelWorkbookNormalizer.NeedsNormalization(source)) throw new Exception($"Not detected: {name}");
    using var output = ZipExcelWorkbookNormalizer.Combine([(name, source)], handlers, null, null, requireContent: false);
    Console.WriteLine($"{name}: {string.Join(", ", output.Worksheets.Select(sheet => sheet.Name + "=" + ExcelSheetReader.ReadRows(sheet).Count))}");
    var expected = name switch
    {
        "MockTest.xlsx" => "Mock Test",
        "Placement.xlsx" => "Placement Test",
        "PracticeExercise.xlsx" => "Practice Exercise",
        _ => "Lesson",
    };
    if (output.Worksheets.All(sheet => sheet.Name != expected)) throw new Exception($"Missing {expected}");
    if (name == "PracticeExercise.xlsx" && ExcelSheetReader.ReadRows(output.Worksheet("Practice Exercise")).Count != 5)
        throw new Exception("Practice exercise rows lost");
}

using var mock = new XLWorkbook(Path.Combine(root, "MockTest.xlsx"));
using var placement = new XLWorkbook(Path.Combine(root, "Placement.xlsx"));
void Set(IXLWorksheet sheet, int row, string heading, string value)
{
    var column = sheet.Row(1).CellsUsed().Single(cell => ExcelSheetReader.Normalize(cell.GetString()) == ExcelSheetReader.Normalize(heading))
        .Address.ColumnNumber;
    sheet.Cell(row, column).Value = value;
}
Set(mock.Worksheet("MockTest"), 2, "MockTestTitle", "Same title");
Set(mock.Worksheet("MockTest"), 2, "TimeLimitMinutes", "45");
Set(mock.Worksheet("MockTest"), 2, "CertificateLevelCode", "N5");
Set(mock.Worksheet("Mock Test Section"), 2, "Mock Test Title", "Same title");
Set(mock.Worksheet("Mock Test Section"), 2, "Section Code", "N5_VOCABULARY");
Set(mock.Worksheet("Mock Question"), 2, "Section Code", "N5_VOCABULARY");
Set(mock.Worksheet("Mock Question"), 2, "Question Text", "Test question");
Set(placement.Worksheet("Placement Test"), 2, "Title", "Same title");
Set(placement.Worksheet("Placement Test"), 2, "Time Limit Minutes", "30");
Set(placement.Worksheet("Placement Test"), 2, "Certificate Level Code", "N5");
Set(placement.Worksheet("Placement Section"), 2, "Placement Title", "Same title");
Set(placement.Worksheet("Placement Section"), 2, "Section Code", "N5_READING");
Set(placement.Worksheet("Placement Question"), 2, "Section Code", "N5_READING");
Set(placement.Worksheet("Placement Question"), 2, "Question Text", "Placement question");
using var combined = ZipExcelWorkbookNormalizer.Combine([("mock", mock), ("placement", placement)], handlers, null, null);
if (ExcelSheetReader.ReadRows(combined.Worksheet("Mock Test")).Single().Get("IsPlacementAssessment") != "false" ||
    ExcelSheetReader.ReadRows(combined.Worksheet("Placement Test")).Single().Get("IsPlacementAssessment") != "true")
    throw new Exception("Mock and placement mixed");
Console.WriteLine("Mock and Placement remain separate with identical titles and levels.");

sealed class Stub(string name) : ISheetImportHandler
{
    public ImportEntityType EntityType => default;
    public string SheetName => name;
    public Task<SheetImportResponse> BuildDiffAsync(IReadOnlyList<ExcelRow> rows, CancellationToken cancellationToken)
        => throw new NotSupportedException();
}
