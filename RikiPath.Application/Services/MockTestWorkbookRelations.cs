using System.Text.Json;
using ClosedXML.Excel;
using RikiPath.Application.Helpers;
using RikiPath.Application.Responses.Content;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

/// <summary>Joins the normalized Excel sheets by natural keys, never by database IDs.</summary>
internal static class MockTestWorkbookRelations
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private static string? Get(ExcelRow row, string name)
    {
        var value = row.Get(name)?.Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
    private static bool MatchesExam(ExcelRow row, MockTestImportPayloadResponse test)
    {
        var title = Get(row, "MockTestTitle");
        var level = Get(row, "CertificateLevelCode");
        return string.Equals(title, test.Title, StringComparison.Ordinal) &&
            (string.IsNullOrWhiteSpace(level) ||
             string.Equals(level, test.CertificateLevelCode, StringComparison.OrdinalIgnoreCase));
    }
    private static string SectionKey(string? code) => code?.Trim().ToUpperInvariant() ?? "";
    private static string QuestionKey(string? sectionCode, string? order) => $"{SectionKey(sectionCode)}\u001f{order?.Trim()}";
    private static List<ExcelRow> Read(XLWorkbook book, string name)
    {
        var sheet = ExcelSheetReader.FindSheet(book, name);
        return sheet is null ? [] : ExcelSheetReader.ReadRows(sheet);
    }

    public static void Enrich(XLWorkbook book, SheetImportResponse result, bool placement = false)
    {
        var passages = Read(book, placement ? "Placement Passage" : "Mock Passage");
        var questions = Read(book, placement ? "PlacementQuestion" : "MockQuestion");
        var options = placement ? [] : Read(book, "MockQuestionOption");
        if (passages.Count == 0 && questions.Count == 0 && options.Count == 0) return;
        var ambiguousTitles = result.Rows.Select(row => row.ParsedFields.GetValueOrDefault("mockTestTitle"))
            .Where(title => !string.IsNullOrWhiteSpace(title))
            .GroupBy(title => title!, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var diff in result.Rows.Where(row => row.Action != ImportRowAction.Error))
        {
            var raw = diff.PayloadJson;
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var test = JsonSerializer.Deserialize<MockTestImportPayloadResponse>(raw, Json);
            if (test is null) continue;
            var matchingPassages = passages.Where(row => MatchesExam(row, test)).ToList();
            var matchingQuestions = questions.Where(row => MatchesExam(row, test)).ToList();
            var matchingOptions = options.Where(row => MatchesExam(row, test)).ToList();
            var errors = new List<string>();
            if (ambiguousTitles.Contains(test.Title) &&
                matchingPassages.Concat(matchingQuestions).Concat(matchingOptions)
                    .Any(row => Get(row, "CertificateLevelCode") is null))
                errors.Add($"Tên đề '{test.Title}' xuất hiện ở nhiều cấp độ; các sheet liên kết cần cột CertificateLevelCode để phân biệt.");

            var sections = test.Sections.GroupBy(section => SectionKey(section.CertificateSectionCode))
                .ToDictionary(group => group.Key, group => group.ToList());
            var knownQuestions = test.Sections.SelectMany(section => section.Questions.Select(question =>
                (Key: QuestionKey(section.CertificateSectionCode, question.SortOrder.ToString()), Section: section, Question: question)))
                .ToDictionary(item => item.Key, item => (item.Section, item.Question));
            var knownPassages = new Dictionary<string, (MockTestSectionPayloadResponse Section, MockPassageImportPayloadResponse Passage)>(StringComparer.OrdinalIgnoreCase);

            MockTestSectionPayloadResponse? FindSection(ExcelRow row)
            {
                if (!sections.TryGetValue(SectionKey(Get(row, "SectionCode")), out var candidates)) return null;
                if (candidates.Count == 1) return candidates[0];
                var skill = Get(row, "LanguageSkillName") ?? Get(row, "Language Skill Name");
                return candidates.SingleOrDefault(candidate =>
                    string.Equals(candidate.LanguageSkillName, skill, StringComparison.OrdinalIgnoreCase));
            }

            foreach (var row in matchingPassages)
            {
                var passageCode = Get(row, "PassageCode");
                var section = FindSection(row);
                if (section is null || string.IsNullOrWhiteSpace(passageCode))
                {
                    errors.Add($"Mock Passage dòng {row.RowNumber}: thiếu SectionCode/PassageCode hợp lệ.");
                    continue;
                }
                if (knownPassages.ContainsKey(passageCode))
                {
                    errors.Add($"Mock Passage dòng {row.RowNumber}: PassageCode '{passageCode}' bị trùng trong đề.");
                    continue;
                }
                if (!int.TryParse(Get(row, "SortOrder"), out var sortOrder) || sortOrder < 1)
                {
                    errors.Add($"Mock Passage dòng {row.RowNumber}: SortOrder phải là số nguyên dương.");
                    continue;
                }
                var passage = new MockPassageImportPayloadResponse
                {
                    PassageCode = passageCode,
                    Title = Get(row, "Title") ?? passageCode,
                    PassageText = Get(row, "PassageText"),
                    Instructions = Get(row, "Instructions"),
                    ListeningSection = Get(row, "ListeningSection"),
                    AudioUrl = Get(row, "AudioUrl"),
                    AudioTranscript = Get(row, "AudioTranscript"),
                    ImageUrl = Get(row, "ImageUrl"),
                    SortOrder = sortOrder,
                    SourceReference = Get(row, "SourceReference"),
                };
                section.Passages.Add(passage);
                knownPassages.Add(passageCode, (section, passage));
            }

            var seenQuestionKeys = new HashSet<string>();
            foreach (var row in matchingQuestions)
            {
                var key = QuestionKey(Get(row, "SectionCode"), Get(row, "QuestionSortOrder"));
                if (!seenQuestionKeys.Add(key))
                {
                    errors.Add($"MockQuestion dòng {row.RowNumber}: khóa SectionCode + QuestionSortOrder bị trùng.");
                    continue;
                }
                if (!knownQuestions.TryGetValue(key, out var matched))
                {
                    errors.Add($"MockQuestion dòng {row.RowNumber}: câu hỏi không tồn tại trong sheet Mock Test.");
                    continue;
                }
                var passageCode = Get(row, "PassageCode");
                if (passageCode is not null)
                {
                    if (!knownPassages.TryGetValue(passageCode, out var linked) ||
                        !ReferenceEquals(linked.Section, matched.Section))
                        errors.Add($"MockQuestion dòng {row.RowNumber}: PassageCode '{passageCode}' không thuộc section của câu hỏi.");
                    else matched.Question.PassageCode = passageCode;
                }
                var question = matched.Question;
                question.QuestionText = Get(row, "QuestionText") ?? question.QuestionText;
                question.AudioTranscript = Get(row, "AudioTranscript") ?? question.AudioTranscript;
                question.ImageUrl = Get(row, "ImageUrl") ?? question.ImageUrl;
                question.Explanation = Get(row, "Explanation") ?? question.Explanation;
                if (int.TryParse(Get(row, "GroupSortOrder"), out var groupOrder))
                    question.GroupSortOrder = groupOrder;
                foreach (var option in question.Options)
                {
                    var number = option.SortOrder;
                    var optionText = Get(row, $"Option{number}");
                    if (optionText is not null && optionText != option.OptionText)
                        errors.Add($"MockQuestion dòng {row.RowNumber}: Option{number} khác sheet Mock Test.");
                    option.ImageUrl = Get(row, $"Option{number}ImageUrl") ?? option.ImageUrl;
                    option.Explanation = Get(row, $"Option{number}Explanation") ?? option.Explanation;
                    if (bool.TryParse(Get(row, $"Option{number}IsCorrect"), out var correct) &&
                        correct != option.IsCorrect)
                        errors.Add($"MockQuestion dòng {row.RowNumber}: Option{number}IsCorrect khác sheet Mock Test.");
                }
            }

            var seenOptionKeys = new HashSet<string>();
            foreach (var row in matchingOptions)
            {
                var key = QuestionKey(Get(row, "SectionCode"), Get(row, "QuestionSortOrder"));
                if (!knownQuestions.TryGetValue(key, out var matched))
                {
                    errors.Add($"MockQuestionOption dòng {row.RowNumber}: câu hỏi không tồn tại trong sheet Mock Test.");
                    continue;
                }
                if (!int.TryParse(Get(row, "SortOrder"), out var order) || order < 1 ||
                    !seenOptionKeys.Add($"{key}\u001f{order}"))
                {
                    errors.Add($"MockQuestionOption dòng {row.RowNumber}: SortOrder không hợp lệ hoặc bị trùng.");
                    continue;
                }
                var option = matched.Question.Options.SingleOrDefault(item => item.SortOrder == order);
                if (option is null)
                {
                    errors.Add($"MockQuestionOption dòng {row.RowNumber}: đáp án {order} không tồn tại trong sheet Mock Test.");
                    continue;
                }
                var optionText = Get(row, "OptionText");
                if (optionText is not null && optionText != option.OptionText)
                    errors.Add($"MockQuestionOption dòng {row.RowNumber}: OptionText khác sheet Mock Test.");
                option.Explanation = Get(row, "Explanation") ?? option.Explanation;
                option.ImageUrl = Get(row, "ImageUrl") ?? option.ImageUrl;
                if (bool.TryParse(Get(row, "IsCorrect"), out var isCorrect) && isCorrect != option.IsCorrect)
                    errors.Add($"MockQuestionOption dòng {row.RowNumber}: IsCorrect khác sheet Mock Test.");
            }

            if (errors.Count != 0)
            {
                diff.Action = ImportRowAction.Error;
                diff.PayloadJson = null;
                diff.Errors.AddRange(errors);
                continue;
            }
            diff.PayloadJson = JsonSerializer.Serialize(test);
            if (diff.Action == ImportRowAction.Unchanged &&
                (matchingPassages.Count > 0 || matchingQuestions.Count > 0 || matchingOptions.Count > 0))
            {
                diff.Action = ImportRowAction.Modified;
                (diff.ChangedFields ??= new())["normalizedContent"] = "Passage/câu hỏi/đáp án từ các sheet liên kết";
            }
        }
        var knownExams = result.Rows.ToList();
        foreach (var (sheetName, rows) in new[]
                 {
                     ("Mock Passage", passages), ("MockQuestion", questions), ("MockQuestionOption", options)
                 })
        foreach (var row in rows.Where(row => !knownExams.Any(exam =>
                     string.Equals(exam.ParsedFields.GetValueOrDefault("mockTestTitle"),
                         Get(row, "MockTestTitle"), StringComparison.Ordinal) &&
                     (Get(row, "CertificateLevelCode") is not { } level ||
                      string.Equals(exam.ParsedFields.GetValueOrDefault("certificateLevelCode"), level,
                          StringComparison.OrdinalIgnoreCase)))))
        {
            result.Rows.Add(new ImportRowDiffResponse
            {
                SourceRowNumber = row.RowNumber,
                RowKey = Get(row, "MockTestTitle") ?? $"{sheetName} dòng {row.RowNumber}",
                Action = ImportRowAction.Error,
                Errors = [$"{sheetName} dòng {row.RowNumber}: MockTestTitle không có trong sheet Mock Test."]
            });
        }
        result.NewCount = result.Rows.Count(row => row.Action == ImportRowAction.New);
        result.ModifiedCount = result.Rows.Count(row => row.Action == ImportRowAction.Modified);
        result.UnchangedCount = result.Rows.Count(row => row.Action == ImportRowAction.Unchanged);
        result.ErrorCount = result.Rows.Count(row => row.Action == ImportRowAction.Error);
    }
}
