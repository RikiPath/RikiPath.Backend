using ClosedXML.Excel;
using RikiPath.Application.Handlers;
using RikiPath.Application.Helpers;

namespace RikiPath.Application.Helpers;

/// <summary>Adapts the supplied Excel templates to the existing import handlers.</summary>
public static class ZipExcelWorkbookNormalizer
{
    private const int MaxDataRows = 100_000;

    public static bool NeedsNormalization(XLWorkbook workbook)
    {
        var names = workbook.Worksheets.Select(sheet => ExcelSheetReader.Normalize(sheet.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (names.Contains("mocktestsection") || names.Contains("placementsection") ||
            names.Contains("practicepassage") || names.Contains("practicequestion")) return true;
        // A prepared ZIP already contains Placement Test rows with QuestionText and
        // no PlacementSection sheet. Re-normalizing it would lose the sections.
        if (names.Contains("placementtest") && workbook.Worksheets.Any(sheet =>
            ExcelSheetReader.Normalize(sheet.Name) == "placementtest" &&
            !sheet.FirstRowUsed()?.CellsUsed().Any(cell =>
                ExcelSheetReader.Normalize(cell.GetString()) == "questiontext") == true)) return true;
        if (names.Contains("mocktest") && workbook.Worksheets.Any(sheet =>
            ExcelSheetReader.Normalize(sheet.Name) == "mocktest" &&
            !sheet.FirstRowUsed()?.CellsUsed().Any(cell =>
                ExcelSheetReader.Normalize(cell.GetString()) == "questiontext") == true)) return true;
        return workbook.Worksheets.Any(sheet =>
            ExcelSheetReader.Normalize(sheet.Name) == "lesson" &&
            sheet.FirstRowUsed()?.CellsUsed().Any(cell =>
                ExcelSheetReader.Normalize(cell.GetString()) == "title") == true);
    }

    public static XLWorkbook Combine(IReadOnlyList<(string Name, XLWorkbook Book)> sources,
        IEnumerable<ISheetImportHandler> handlers, double? passingScorePercent, double? questionPoints,
        bool requireContent = true)
    {
        var known = handlers.Select(handler => ExcelSheetReader.Normalize(handler.SheetName))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sheets = new Dictionary<string, List<Dictionary<string, string>>>(StringComparer.OrdinalIgnoreCase);
        var recognizedTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var total = 0;

        void Add(string sheet, Dictionary<string, string> fields)
        {
            if (++total > MaxDataRows) throw new InvalidDataException("ZIP vượt quá 100.000 dòng nội dung.");
            if (!sheets.TryGetValue(sheet, out var rows)) sheets[sheet] = rows = [];
            rows.Add(fields);
        }

        foreach (var source in sources)
        {
            var sourceSheets = source.Book.Worksheets
                .ToDictionary(sheet => ExcelSheetReader.Normalize(sheet.Name), StringComparer.OrdinalIgnoreCase);
            if (sourceSheets.Count == 0)
                throw new InvalidDataException($"Excel {source.Name} không có trang tính.");
            var practiceQuestionTitles = Read(sourceSheets, "practicequestion")
                .Select(row => Get(row, "exercisetitle"))
                .OfType<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var recognized = false;
            var topicDescriptions = Read(sourceSheets, "topic")
                .Where(row => Get(row, "title") is not null)
                .GroupBy(row => Get(row, "title")!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => Get(group.First(), "description"),
                    StringComparer.OrdinalIgnoreCase);
            if (topicDescriptions.Count > 0)
            {
                var lessonTopics = Read(sourceSheets, "lesson")
                    .Select(row => Get(row, "topictitle"))
                    .Where(title => title is not null)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var orphan = topicDescriptions.Keys.FirstOrDefault(title => !lessonTopics.Contains(title));
                if (orphan is not null)
                    throw new InvalidDataException($"Topic '{orphan}' trong {source.Name} chưa có Lesson tham chiếu.");
            }

            foreach (var sheet in source.Book.Worksheets)
            {
                var name = ExcelSheetReader.Normalize(sheet.Name);
                var rows = ExcelSheetReader.ReadRows(sheet);
                if (name == "topic")
                {
                    recognized = true;
                    foreach (var row in rows)
                        Add("Topic", Copy(row));
                    continue;
                }
                if (name is "practicemanifest" or "practicepassage" or "practicequestion" or
                    "mocktestsection" or "mockpassage" or "mockquestion" or
                    "placementtest" or "placementsection" or "placementpassage" or "placementquestion")
                {
                    recognized = true;
                    if (name is "practicepassage" or "practicequestion") recognizedTargets.Add("Practice Exercise");
                    if (name.StartsWith("placement", StringComparison.Ordinal)) recognizedTargets.Add("Placement Test");
                    if (name.StartsWith("mock", StringComparison.Ordinal)) recognizedTargets.Add("Mock Test");
                    continue;
                }
                if (name == "mocktest" && rows.All(row => !row.Has("QuestionText")))
                {
                    recognized = true;
                    recognizedTargets.Add("Mock Test");
                    continue;
                }
                var target = name == "practiceexercise" ? "Practice Exercise"
                    : known.Contains(name) ? sheet.Name : null;
                if (target is null)
                {
                    if (rows.Count > 0)
                        throw new InvalidDataException($"Excel {source.Name} có sheet '{sheet.Name}' chưa được hỗ trợ.");
                    continue;
                }
                recognized = true;
                recognizedTargets.Add(target);
                foreach (var row in rows)
                {
                    if (name == "practiceexercise" &&
                        practiceQuestionTitles.Contains(Get(row, "exercisetitle") ?? string.Empty))
                        continue; // PracticeQuestion supplies these exercises; keep the other exercise rows.
                    var fields = Copy(row);
                    if (name == "lesson")
                    {
                        Alias(fields, "title", "lessontitle");
                        Alias(fields, "languageskillcode", "languageskillname");
                        if (fields.TryGetValue("topictitle", out var topicTitle) &&
                            topicDescriptions.TryGetValue(topicTitle, out var description) && description is not null)
                            fields["topicdescription"] = description;
                    }
                    if (name == "practiceexercise")
                    {
                        if ((!fields.TryGetValue("passingscorepercent", out var pass) || string.IsNullOrWhiteSpace(pass))
                            && passingScorePercent.HasValue)
                            fields["passingscorepercent"] = passingScorePercent.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        if ((!fields.TryGetValue("questionpoints", out var points) || string.IsNullOrWhiteSpace(points))
                            && questionPoints.HasValue)
                            fields["questionpoints"] = questionPoints.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    }
                    Add(target, fields);
                }
            }
            if (sourceSheets.ContainsKey("practicequestion"))
                AppendPractice(sourceSheets, Add, passingScorePercent, questionPoints);
            if (sourceSheets.ContainsKey("placementtest")) AppendMock(sourceSheets, Add, placement: true);
            if (sourceSheets.TryGetValue("mocktest", out var mockSheet) &&
                ExcelSheetReader.ReadRows(mockSheet).All(row => !row.Has("QuestionText")))
                AppendMock(sourceSheets, Add, placement: false);
            if (!recognized)
                throw new InvalidDataException($"Excel {source.Name} không có sheet nội dung được hỗ trợ.");
        }

        var output = new XLWorkbook();
        if (!requireContent)
            foreach (var target in recognizedTargets)
                sheets.TryAdd(target, []);
        foreach (var (sheetName, rows) in sheets)
        {
            var sheet = output.Worksheets.Add(sheetName);
            if (rows.Count == 0) { sheet.Cell(1, 1).Value = "Preview"; continue; }
            var columns = rows.SelectMany(row => row.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            for (var column = 0; column < columns.Count; column++) sheet.Cell(1, column + 1).Value = columns[column];
            for (var row = 0; row < rows.Count; row++)
                for (var column = 0; column < columns.Count; column++)
                    if (rows[row].TryGetValue(columns[column], out var value))
                        sheet.Cell(row + 2, column + 1).Value = value;
        }
        if (requireContent && total == 0 || !output.Worksheets.Any())
        {
            output.Dispose();
            throw new InvalidDataException("Excel chỉ có các mẫu trống; hãy nhập ít nhất một dòng nội dung.");
        }
        return output;
    }

    private static void AppendPractice(IReadOnlyDictionary<string, IXLWorksheet> sheets,
        Action<string, Dictionary<string, string>> add, double? passingScorePercent, double? questionPoints)
    {
        var questions = Read(sheets, "practicequestion");
        if (questions.Count == 0) return;
        var exerciseGroups = Read(sheets, "practiceexercise")
            .Where(row => Get(row, "exercisetitle") is not null)
            .GroupBy(row => Get(row, "exercisetitle")!, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var duplicate = exerciseGroups.FirstOrDefault(group => group
            .Select(row => Get(row, "lessontitle") ?? Get(row, "topictitle") ?? Get(row, "certificatelevelcode"))
            .Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any());
        if (duplicate is not null)
            throw new InvalidDataException($"PracticeQuestion không thể phân biệt các bài tập cùng tên '{duplicate.Key}' gắn với nhiều Lesson; hãy dùng Exercise Title riêng.");
        var exercises = exerciseGroups
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var passages = Read(sheets, "practicepassage");
        foreach (var question in questions)
        {
            var title = Get(question, "exercisetitle")
                ?? throw new InvalidDataException($"PracticeQuestion dòng {question.RowNumber} thiếu Exercise Title.");
            if (!exercises.TryGetValue(title, out var exercise))
                throw new InvalidDataException($"PracticeQuestion dòng {question.RowNumber}: không tìm thấy bài tập '{title}'.");
            var fields = Copy(exercise);
            fields.Remove("questiontext");
            fields.Remove("questionsortorder");
            foreach (var (key, value) in question.Fields) fields[key] = value;
            Alias(fields, "points", "questionpoints");
            Alias(fields, "correctoptions", "correctoptionnumber");
            Alias(fields, "sortorder", "questionsortorder");
            if ((!fields.TryGetValue("passingscorepercent", out var pass) || string.IsNullOrWhiteSpace(pass))
                && passingScorePercent.HasValue)
                fields["passingscorepercent"] = passingScorePercent.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if ((!fields.TryGetValue("questionpoints", out var points) || string.IsNullOrWhiteSpace(points))
                && questionPoints.HasValue)
                fields["questionpoints"] = questionPoints.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            for (var i = 1; i <= 4; i++)
                Alias(fields, $"option{i}text", $"option{i}");
            var passageTitle = Get(question, "passagetitle");
            if (passageTitle is not null)
            {
                var passage = passages.SingleOrDefault(row =>
                    string.Equals(Get(row, "exercisetitle"), title, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(Get(row, "title"), passageTitle, StringComparison.OrdinalIgnoreCase));
                if (passage is null)
                    throw new InvalidDataException($"PracticeQuestion dòng {question.RowNumber}: không tìm thấy đoạn '{passageTitle}'.");
                fields["passagecode"] = passageTitle;
                fields["passagetitle"] = passageTitle;
                foreach (var key in new[] { "passagetext", "instructions", "audiourl", "audiotranscript", "imageurl" })
                    if (passage.Fields.TryGetValue(key, out var value))
                        fields[key is "audiourl" or "audiotranscript" or "imageurl" ? "passage" + key : key] = value;
            }
            add("Practice Exercise", fields);
        }
    }

    private static void AppendMock(IReadOnlyDictionary<string, IXLWorksheet> sheets,
        Action<string, Dictionary<string, string>> add, bool placement)
    {
        var target = placement ? "Placement Test" : "Mock Test";
        var passageTarget = placement ? "Placement Passage" : "Mock Passage";
        var questionTarget = placement ? "PlacementQuestion" : "MockQuestion";
        var tests = Read(sheets, placement ? "placementtest" : "mocktest");
        var sections = Read(sheets, placement ? "placementsection" : "mocktestsection");
        var questions = Read(sheets, placement ? "placementquestion" : "mockquestion");
        var passages = Read(sheets, placement ? "placementpassage" : "mockpassage");
        var questionOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var sectionTests = new Dictionary<string, ExcelRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in sections)
        {
            var sectionCode = Get(section, "sectioncode");
            var title = Get(section, placement ? "placementtitle" : "mocktesttitle");
            if (sectionCode is null || title is null) continue;
            var test = tests.SingleOrDefault(row => string.Equals(Get(row,
                placement ? "title" : "mocktesttitle"), title, StringComparison.OrdinalIgnoreCase));
            if (test is null) throw new InvalidDataException($"Phần thi '{sectionCode}' tham chiếu đề '{title}' không tồn tại.");
            if (!sectionTests.TryAdd(sectionCode, test))
                throw new InvalidDataException($"Section Code '{sectionCode}' bị lặp trong file; hãy dùng mã riêng cho mỗi đề.");
        }

        var passageOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var passage in passages)
        {
            var sectionCode = Get(passage, "sectioncode")
                ?? throw new InvalidDataException($"Passage dòng {passage.RowNumber} thiếu Section Code.");
            if (!sectionTests.TryGetValue(sectionCode, out var test))
                throw new InvalidDataException($"Passage dòng {passage.RowNumber}: không tìm thấy phần thi '{sectionCode}'.");
            var title = Get(test, placement ? "title" : "mocktesttitle")!;
            var next = passageOrder.GetValueOrDefault(sectionCode) + 1;
            passageOrder[sectionCode] = next;
            var fields = Copy(passage);
            fields["mocktesttitle"] = title;
            fields["certificatelevelcode"] = Get(test, "certificatelevelcode") ?? string.Empty;
            fields["sortorder"] = next.ToString();
            add(passageTarget, fields);
        }

        foreach (var question in questions)
        {
            var sectionCode = Get(question, "sectioncode")
                ?? throw new InvalidDataException($"{(placement ? "Placement" : "Mock")} Question dòng {question.RowNumber} thiếu Section Code.");
            var section = sections.SingleOrDefault(row =>
                string.Equals(Get(row, "sectioncode"), sectionCode, StringComparison.OrdinalIgnoreCase));
            if (section is null)
                throw new InvalidDataException($"Không tìm thấy phần thi '{sectionCode}' cho câu hỏi dòng {question.RowNumber}.");
            var title = Get(section, placement ? "placementtitle" : "mocktesttitle");
            var test = tests.SingleOrDefault(row => string.Equals(Get(row,
                placement ? "title" : "mocktesttitle"), title, StringComparison.OrdinalIgnoreCase));
            if (test is null || title is null)
                throw new InvalidDataException($"Không tìm thấy đề thi '{title}' cho phần '{sectionCode}'.");
            var nextOrder = questionOrder.GetValueOrDefault(title) + 1;
            questionOrder[title] = nextOrder;
            var fields = Copy(question);
            fields["mocktesttitle"] = title;
            fields["mocktestdescription"] = Get(test, placement ? "description" : "mocktestdescription") ?? string.Empty;
            fields["timelimitminutes"] = Get(test, placement ? "timelimitminutes" : "timelimitminutes") ?? string.Empty;
            fields["certificatelevelcode"] = Get(test, "certificatelevelcode") ?? string.Empty;
            fields["isplacementassessment"] = placement ? "true" : "false";
            fields["questionsortorder"] = nextOrder.ToString();
            fields["sectioncode"] = sectionCode;
            fields["sectiontitle"] = Get(section, "title") ?? string.Empty;
            fields["languageskillname"] = Get(section, "languageskillcode") ?? string.Empty;
            Alias(fields, "audiotranscript", "audiotext");
            Alias(fields, "sortorder", "groupsortorder");
            for (var option = 1; option <= 4; option++)
                Alias(fields, $"explanationoption{option}", $"option{option}explanation");
            var passageCode = Get(question, "passagecode");
            if (passageCode is not null)
            {
                var passage = passages.SingleOrDefault(row =>
                    string.Equals(Get(row, "sectioncode"), sectionCode, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(Get(row, "passagecode"), passageCode, StringComparison.OrdinalIgnoreCase));
                if (passage is null)
                    throw new InvalidDataException($"Không tìm thấy PassageCode '{passageCode}' của phần '{sectionCode}'.");
                fields["passage"] = Get(passage, "passagetext") ?? string.Empty;
                if (string.IsNullOrWhiteSpace(Get(question, "audiourl")) &&
                    Get(passage, "audiourl") is { } passageAudio)
                    fields["audiourl"] = passageAudio;
            }
            add(target, fields);
            var detail = new Dictionary<string, string>(fields, StringComparer.OrdinalIgnoreCase);
            detail["audiotranscript"] = Get(question, "audiotranscript") ?? string.Empty;
            add(questionTarget, detail);
        }
        // A test with metadata but no questions still appears in preview as a validation error.
        foreach (var test in tests.Where(row => Get(row, placement ? "title" : "mocktesttitle") is { } title &&
                     !questionOrder.ContainsKey(title)))
        {
            var fields = Copy(test);
            if (placement)
            {
                Alias(fields, "title", "mocktesttitle");
                Alias(fields, "description", "mocktestdescription");
                fields["isplacementassessment"] = "true";
            }
            add(target, fields);
        }
    }

    private static List<ExcelRow> Read(IReadOnlyDictionary<string, IXLWorksheet> sheets, string name) =>
        sheets.TryGetValue(name, out var sheet) ? ExcelSheetReader.ReadRows(sheet) : [];

    private static Dictionary<string, string> Copy(ExcelRow row) =>
        new(row.Fields, StringComparer.OrdinalIgnoreCase);

    private static string? Get(ExcelRow row, string key) => row.Get(key);

    private static void Alias(Dictionary<string, string> fields, string source, string target)
    {
        if (!fields.ContainsKey(target) && fields.TryGetValue(source, out var value)) fields[target] = value;
    }
}
