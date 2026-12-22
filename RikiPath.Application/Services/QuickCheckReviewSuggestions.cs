using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Helpers;
using RikiPath.Application.Responses.Reviews;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

/// <summary>
/// Turns the questions a learner got wrong in a lesson Quick Check into SRS suggestions for that lesson's own
/// vocabulary. Practice questions carry no vocabulary id, so a question is linked to a word only through the lesson's
/// real <see cref="LessonVocabulary"/> rows and deterministic text matches against the question and its correct
/// option. Distractors (the options the learner picked wrongly) are never used, nothing is guessed or generated, and
/// words that already have an SRS card in any state are left out so an existing card is never duplicated or
/// overwritten. Suggestions are only returned; enrolling them goes through the existing SRS enroll endpoint.
/// </summary>
internal static class QuickCheckReviewSuggestions
{
    private const int MaxSuggestions = 30;

    /// <summary>A question missed at least this many times across earlier attempts counts as a repeated mistake.</summary>
    private const int RepeatedMistakeThreshold = 2;

    public static async Task<List<SrsSuggestedCardResponse>> BuildAsync(
        IUnitOfWork unit,
        int userId,
        int attemptId,
        int exerciseId,
        Lesson lesson,
        IReadOnlyCollection<PracticeQuestion> questions,
        IReadOnlySet<int> wrongQuestionIds,
        CancellationToken cancellationToken)
    {
        var vocabularies = (lesson.LessonVocabularies ?? [])
            .Select(link => link.Vocabulary)
            .Where(v => v is not null && !v.IsDeleted && v.Status == ContentStatus.Published && !string.IsNullOrWhiteSpace(v.Word))
            .DistinctBy(v => v.Id)
            .ToList();
        var kanjis = (lesson.LessonKanjis ?? [])
            .Select(link => link.Kanji)
            .Where(k => k is not null && !k.IsDeleted && k.Status == ContentStatus.Published && !string.IsNullOrWhiteSpace(k.Character))
            .DistinctBy(k => k.Id)
            .ToList();
        if ((vocabularies.Count == 0 && kanjis.Count == 0) || questions.Count == 0) return [];

        var questionIds = questions.Select(q => q.Id).ToArray();
        var earlierMistakes = await unit.LearnerPracticeAnswers.Query().AsNoTracking()
            .Where(answer => !answer.IsDeleted && answer.IsCorrect == false
                && answer.PracticeExerciseAttemptId != attemptId
                && questionIds.Contains(answer.PracticeQuestionId)
                && answer.PracticeExerciseAttempt.UserId == userId
                && answer.PracticeExerciseAttempt.PracticeExerciseId == exerciseId
                && answer.PracticeExerciseAttempt.HomeworkAssignmentId == null
                && answer.PracticeExerciseAttempt.IsCompleted
                && !answer.PracticeExerciseAttempt.IsDeleted)
            .GroupBy(answer => answer.PracticeQuestionId)
            .Select(group => new { QuestionId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.QuestionId, row => row.Count, cancellationToken);

        // Weight = mistakes on this question (this attempt + earlier ones); repeated mistakes count even when the
        // learner answered correctly this time.
        var weights = new Dictionary<int, int>();
        foreach (var question in questions)
        {
            var earlier = earlierMistakes.GetValueOrDefault(question.Id);
            var wrongNow = wrongQuestionIds.Contains(question.Id);
            if (wrongNow || earlier >= RepeatedMistakeThreshold)
                weights[question.Id] = earlier + (wrongNow ? 1 : 0);
        }
        if (weights.Count == 0) return [];

        var scoreByVocabulary = new Dictionary<int, int>();
        var scoreByKanji = new Dictionary<int, int>();
        foreach (var question in questions.Where(q => weights.ContainsKey(q.Id)))
        {
            var correctText = (question.Options ?? [])
                .FirstOrDefault(option => !option.IsDeleted && option.IsCorrect)?.OptionText;
            var normalizedCorrect = Normalize(correctText);
            var normalizedQuestion = Normalize(question.QuestionText);
            foreach (var vocabulary in vocabularies)
            {
                if (!Matches(vocabulary, normalizedQuestion, normalizedCorrect)) continue;
                scoreByVocabulary[vocabulary.Id] = scoreByVocabulary.GetValueOrDefault(vocabulary.Id) + weights[question.Id];
            }
            foreach (var kanji in kanjis)
            {
                if (!MatchesKanji(kanji, normalizedQuestion, normalizedCorrect)) continue;
                scoreByKanji[kanji.Id] = scoreByKanji.GetValueOrDefault(kanji.Id) + weights[question.Id];
            }
        }
        if (scoreByVocabulary.Count == 0 && scoreByKanji.Count == 0) return [];

        var matchedVocabIds = scoreByVocabulary.Keys.ToArray();
        var existingVocabs = matchedVocabIds.Length == 0
            ? []
            : (await unit.ReviewCards.Query().AsNoTracking()
                .Where(card => card.UserId == userId && !card.IsDeleted
                    && card.VocabularyId.HasValue && matchedVocabIds.Contains(card.VocabularyId.Value))
                .Select(card => card.VocabularyId!.Value)
                .ToListAsync(cancellationToken)).ToHashSet();

        var matchedKanjiIds = scoreByKanji.Keys.ToArray();
        var existingKanjis = matchedKanjiIds.Length == 0
            ? []
            : (await unit.ReviewCards.Query().AsNoTracking()
                .Where(card => card.UserId == userId && !card.IsDeleted
                    && card.KanjiId.HasValue && matchedKanjiIds.Contains(card.KanjiId.Value))
                .Select(card => card.KanjiId!.Value)
                .ToListAsync(cancellationToken)).ToHashSet();

        var levelCode = SrsSchedulingHelper.NormalizeSupportedJlptLevel(lesson.CertificateLevel?.Code);
        var suggestions = new List<(int Score, int SortId, SrsSuggestedCardResponse Card)>();

        foreach (var v in vocabularies.Where(v => scoreByVocabulary.ContainsKey(v.Id) && !existingVocabs.Contains(v.Id)))
        {
            suggestions.Add((scoreByVocabulary[v.Id], v.Id, new SrsSuggestedCardResponse
            {
                SuggestedKey = $"vocabulary:{v.Id}",
                CardType = "Vocabulary",
                SourceType = "Lesson",
                SourceId = lesson.Id,
                LessonId = lesson.Id,
                VocabularyId = v.Id,
                JlptLevel = levelCode,
                FrontText = v.Word,
                BackText = v.Meaning,
                Reading = v.Reading,
                Meaning = v.Meaning,
                ExampleSentence = v.ExampleSentence,
                ExampleMeaning = v.ExampleSentenceMeaning,
                AudioUrl = v.AudioUrl,
                SourceLabel = lesson.Title,
                AlreadyEnrolled = false,
            }));
        }

        foreach (var k in kanjis.Where(k => scoreByKanji.ContainsKey(k.Id) && !existingKanjis.Contains(k.Id)))
        {
            var reading = string.Join(" / ", new[] { k.OnYomi, k.KunYomi }.Where(r => !string.IsNullOrWhiteSpace(r)));
            suggestions.Add((scoreByKanji[k.Id], k.Id, new SrsSuggestedCardResponse
            {
                SuggestedKey = $"kanji:{k.Id}",
                CardType = "Kanji",
                SourceType = "Lesson",
                SourceId = lesson.Id,
                LessonId = lesson.Id,
                KanjiId = k.Id,
                JlptLevel = levelCode,
                FrontText = k.Character,
                BackText = k.Meaning,
                Reading = reading,
                Meaning = k.Meaning,
                AudioUrl = k.AudioUrl,
                SourceLabel = lesson.Title,
                AlreadyEnrolled = false,
            }));
        }

        return suggestions
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.SortId)
            .Take(MaxSuggestions)
            .Select(item => item.Card)
            .ToList();
    }

    private static bool MatchesKanji(Kanji kanji, string question, string correct)
    {
        var ch = Normalize(kanji.Character);
        if (ch.Length == 0) return false;
        if (question.Contains(ch, StringComparison.Ordinal) || correct.Contains(ch, StringComparison.Ordinal))
            return true;
        var meaning = Normalize(kanji.Meaning);
        if (meaning.Length > 0 && correct == meaning)
            return true;
        var sino = Normalize(kanji.SinoVietnamese);
        if (sino.Length > 0 && correct == sino)
            return true;
        return false;
    }

    /// <summary>
    /// The correct answer is exactly the word, its reading or its meaning; or the question names the word itself
    /// (only for words that cannot be a stray substring: two or more characters, or a kanji).
    /// </summary>
    private static bool Matches(Vocabulary vocabulary, string question, string correct)
    {
        var word = Normalize(vocabulary.Word);
        if (word.Length == 0) return false;
        if (correct.Length > 0)
        {
            if (correct == word) return true;
            var reading = Normalize(vocabulary.Reading);
            if (reading.Length > 0 && correct == reading) return true;
            var meaning = Normalize(vocabulary.Meaning);
            if (meaning.Length > 0 && string.Equals(correct, meaning, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return question.Length > 0 && (word.Length >= 2 || word.Any(IsIdeograph)) &&
            question.Contains(word, StringComparison.Ordinal);
    }

    private static bool IsIdeograph(char c) => c is >= '一' and <= '鿿' or >= '㐀' and <= '䶿';

    /// <summary>NFKC (full-width → half-width), trimmed, without the brackets and punctuation that wrap an answer.</summary>
    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var text = value.Normalize(NormalizationForm.FormKC).Trim();
        return text.Trim('「', '」', '『', '』', '(', ')', '[', ']', '"', '\'', '.', '。', '、', ',', ' ').Trim()
            .ToLower(CultureInfo.InvariantCulture);
    }
}
