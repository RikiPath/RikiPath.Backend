using RikiPath.Application.IServices;
using RikiPath.Application.Requests.KanjiWriting;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.KanjiWriting;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using System.Net;

namespace RikiPath.Application.Services
{
    public class KanjiWritingPracticeService(IUnitOfWork unitOfWork, IClaimService claimService)
        : IKanjiWritingPracticeService
    {
        public async Task<ApiResponse<List<KanjiWritingQueueItem>>> GetDueForPracticeAsync(
            int count, CancellationToken cancellationToken)
        {
            try
            {
                var userId = claimService.GetUserClaim().Id;
                var now = DateTime.UtcNow;

                // 1. Chữ đã đến hạn ôn lại (đã luyện ít nhất 1 lần trước đó).
                var dueItems = (await unitOfWork.ReviewCards.FindAsync(
                    r => r.UserId == userId
                        && r.Mode == ReviewMode.Writing
                        && r.KanjiId != null
                        && r.NextReviewDate <= now,
                    cancellationToken))
                    .OrderBy(r => r.NextReviewDate)
                    .Take(count)
                    .ToList();

                var result = new List<KanjiWritingQueueItem>();
                foreach (var item in dueItems)
                {
                    var kanji = await unitOfWork.Kanjis.GetByIdAsync(item.KanjiId!.Value, cancellationToken);
                    if (kanji is not null && !kanji.IsDeleted && kanji.Status == ContentStatus.Published)
                        result.Add(MapToQueueItem(kanji, isNew: false));
                }

                // 2. Nếu chưa đủ count, bổ sung chữ MỚI (chưa từng có ReviewCard Writing) theo cấp độ
                // learner đang nhắm tới.
                var remaining = count - result.Count;
                if (remaining > 0)
                {
                    var user = await unitOfWork.UserAccounts.GetByIdAsync(userId, cancellationToken);
                    var targetLevelId = user?.TargetCertificateLevelId;

                    if (targetLevelId.HasValue)
                    {
                        var existingKanjiIds = (await unitOfWork.ReviewCards.FindAsync(
                            r => r.UserId == userId && r.Mode == ReviewMode.Writing && r.KanjiId != null,
                            cancellationToken))
                            .Select(r => r.KanjiId!.Value)
                            .ToHashSet();

                        var candidates = (await unitOfWork.Kanjis.FindAsync(
                            k => !k.IsDeleted && k.Status == ContentStatus.Published &&
                                 k.ContentLevelMappings != null &&
                                 k.ContentLevelMappings.Any(m => m.CertificateLevelId == targetLevelId.Value && !m.IsDeleted),
                            cancellationToken))
                            .Where(k => !existingKanjiIds.Contains(k.Id))
                            .Take(remaining)
                            .ToList();

                        foreach (var kanji in candidates)
                        {
                            // Tạo sẵn ReviewCard cho chữ mới với lịch mặc định - lần luyện đầu tiên coi
                            // như "review" đầu tiên trong SM-2, không phải thao tác riêng biệt.
                            await unitOfWork.ReviewCards.AddAsync(new ReviewCard
                            {
                                UserId = userId,
                                KanjiId = kanji.Id,
                                Mode = ReviewMode.Writing,
                                CardType = "Kanji",
                                SourceType = "KanjiWritingPractice",
                                EaseFactor = 2.5,
                                IntervalDays = 0,
                                Repetitions = 0,
                                NextReviewDate = now,
                            }, cancellationToken);

                            result.Add(MapToQueueItem(kanji, isNew: true));
                        }

                        await unitOfWork.SaveChangesAsync(cancellationToken);
                    }
                }

                return ApiResponse<List<KanjiWritingQueueItem>>.Success(result);
            }
            catch (Exception ex)
            {
                return ApiResponse<List<KanjiWritingQueueItem>>.Fail($"Không thể tải danh sách chữ cần luyện viết: {ex.Message}");
            }
        }

        public async Task<ApiResponse<List<KanjiWritingQueueItem>>> GetAllForPracticeAsync(
            CancellationToken cancellationToken)
        {
            try
            {
                var userId = claimService.GetUserClaim().Id;
                var user = await unitOfWork.UserAccounts.GetByIdAsync(userId, cancellationToken);
                if (user?.TargetCertificateLevelId is not int targetLevelId)
                    return ApiResponse<List<KanjiWritingQueueItem>>.Success([]);

                var kanjis = (await unitOfWork.Kanjis.FindAsync(
                     k => !k.IsDeleted && k.Status == ContentStatus.Published &&
                          k.ContentLevelMappings != null &&
                          k.ContentLevelMappings.Any(m => m.CertificateLevelId == targetLevelId && !m.IsDeleted),
                     cancellationToken))
                     .OrderBy(k => k.Id)
                     .ToList();

                var cards = await unitOfWork.ReviewCards.FindAsync(
                    r => r.UserId == userId && r.Mode == ReviewMode.Writing && r.KanjiId != null,
                    cancellationToken);
                var cardByKanji = cards.ToDictionary(card => card.KanjiId!.Value);

                return ApiResponse<List<KanjiWritingQueueItem>>.Success(kanjis
                    .Select(kanji => MapToQueueItem(
                        kanji,
                        isNew: !cardByKanji.ContainsKey(kanji.Id),
                        cardByKanji.TryGetValue(kanji.Id, out var card) ? card : null))
                    .ToList());
            }
            catch (Exception ex)
            {
                return ApiResponse<List<KanjiWritingQueueItem>>.Fail($"Không thể tải danh sách Kanji luyện viết: {ex.Message}");
            }
        }

        public async Task<ApiResponse<SubmitKanjiWritingResultResponse>> SubmitResultAsync(
            SubmitKanjiWritingResultRequest request, CancellationToken cancellationToken)
        {
            try
            {
                if (request is null || request.KanjiId <= 0)
                    return ApiResponse<SubmitKanjiWritingResultResponse>.Fail("KanjiId không hợp lệ.", HttpStatusCode.BadRequest);

                var kanji = await unitOfWork.Kanjis.FirstOrDefaultAsync(
                    k => k.Id == request.KanjiId && !k.IsDeleted && k.Status == ContentStatus.Published,
                    cancellationToken);
                if (kanji is null)
                    return ApiResponse<SubmitKanjiWritingResultResponse>.NotFound("Chữ Hán không tồn tại hoặc chưa được xuất bản.");

                var userId = claimService.GetUserClaim().Id;

                var reviewItem = await unitOfWork.ReviewCards.FirstOrDefaultAsync(
                    r => r.UserId == userId && r.Mode == ReviewMode.Writing && r.KanjiId == request.KanjiId,
                    cancellationToken);

                // Phòng trường hợp FE gọi submit cho 1 chữ chưa từng được GetDueForPracticeAsync tạo sẵn.
                reviewItem ??= new ReviewCard
                {
                    UserId = userId,
                    KanjiId = request.KanjiId,
                    Mode = ReviewMode.Writing,
                    CardType = "Kanji",
                    SourceType = "KanjiWritingPractice",
                    EaseFactor = 2.5,
                    IntervalDays = 0,
                    Repetitions = 0,
                    NextReviewDate = DateTime.UtcNow,
                };

                var isNewItem = reviewItem.Id == 0;

                var sanitizedMistakes = Math.Max(0, request.TotalMistakes);
                var sanitizedTotalStrokes = request.TotalStrokeCount > 0 ? request.TotalStrokeCount : Math.Max(0, kanji.StrokeCount);
                var sanitizedCorrectStrokes = sanitizedTotalStrokes > 0
                    ? Math.Clamp(request.CorrectStrokeCount, 0, sanitizedTotalStrokes)
                    : Math.Max(0, request.CorrectStrokeCount);
                var quality = MapMistakesToQuality(sanitizedMistakes);
                ApplySm2(reviewItem, quality);
                reviewItem.LastReviewedAt = DateTime.UtcNow;
                reviewItem.WritingScore = Math.Clamp(request.Score, 0, 100);
                reviewItem.WritingCorrectStrokeCount = sanitizedCorrectStrokes;
                reviewItem.WritingTotalStrokeCount = sanitizedTotalStrokes;
                reviewItem.WritingPracticeMode = request.PracticeMode is "free" ? "free" : "guided";
                reviewItem.WritingScoreUpdatedAt = DateTime.UtcNow;
                reviewItem.CardType = "Kanji";
                reviewItem.SourceType = "KanjiWritingPractice";

                if (isNewItem)
                    await unitOfWork.ReviewCards.AddAsync(reviewItem, cancellationToken);
                else
                    unitOfWork.ReviewCards.Update(reviewItem);

                await unitOfWork.SaveChangesAsync(cancellationToken);
                // SaveChangesAsync ở trên đảm bảo reviewItem.Id đã được DB sinh ra (identity) dù là
                // ReviewCard mới hay cũ, nên log dưới đây luôn dùng đúng Id thật.
                await unitOfWork.ReviewHistories.AddAsync(new ReviewHistory
                {
                    ReviewCardId = reviewItem.Id,
                    Rating = MapQualityToRating(quality),
                    Quality = quality,
                    ReviewedAt = DateTime.UtcNow,
                }, cancellationToken);

                await unitOfWork.SaveChangesAsync(cancellationToken);

                return ApiResponse<SubmitKanjiWritingResultResponse>.Success(new SubmitKanjiWritingResultResponse
                {
                    ReviewCardId = reviewItem.Id,
                    TotalMistakes = request.TotalMistakes,
                    QualityScore = quality,
                    Repetitions = reviewItem.Repetitions,
                    IntervalDays = reviewItem.IntervalDays,
                    NextReviewDate = reviewItem.NextReviewDate,
                    Score = reviewItem.WritingScore.Value,
                });
            }
            catch (Exception ex)
            {
                return ApiResponse<SubmitKanjiWritingResultResponse>.Fail($"Không thể ghi nhận kết quả luyện viết: {ex.Message}");
            }
        }

        public async Task<ApiResponse<List<KanjiWritingScoreResponse>>> GetScoresAsync(
                CancellationToken cancellationToken)
        {
            try
            {
                var userId = claimService.GetUserClaim().Id;
                var cards = await unitOfWork.ReviewCards.FindAsync(
                    r => r.UserId == userId && r.Mode == ReviewMode.Writing && r.KanjiId != null && r.WritingScore != null,
                    cancellationToken);

                return ApiResponse<List<KanjiWritingScoreResponse>>.Success(cards.Select(card => new KanjiWritingScoreResponse
                {
                    KanjiId = card.KanjiId!.Value,
                    Score = card.WritingScore!.Value,
                    CorrectStrokeCount = card.WritingCorrectStrokeCount ?? 0,
                    TotalStrokeCount = card.WritingTotalStrokeCount ?? 0,
                    PracticeMode = card.WritingPracticeMode ?? "guided",
                    CompletedAt = card.WritingScoreUpdatedAt ?? card.LastReviewedAt ?? DateTime.UtcNow,
                }).ToList());
            }
            catch (Exception ex)
            {
                return ApiResponse<List<KanjiWritingScoreResponse>>.Fail($"Không thể tải điểm luyện viết: {ex.Message}");
            }
        }

        public async Task<ApiResponse<KanjiAssessmentSummaryResponse>> GetAssessmentSummaryAsync(
            CancellationToken cancellationToken)
        {
            try
            {
                var userId = claimService.GetUserClaim().Id;
                var now = DateTime.UtcNow;

                var cards = await unitOfWork.ReviewCards.Query()
                    .AsNoTracking()
                    .Where(card => !card.IsDeleted
                        && card.UserId == userId
                        && card.KanjiId.HasValue
                        && (card.SourceType == "KanjiReadingAssessment"
                            || card.SourceType == "KanjiCompoundAssessment"
                            || card.SourceType == "KanjiPronunciationPractice"
                            || (card.Mode == ReviewMode.Writing && card.WritingScore.HasValue)))
                    .Select(card => new
                    {
                        KanjiId = card.KanjiId!.Value,
                        card.Mode,
                        card.SourceType,
                        card.WritingScore,
                        card.WritingPracticeMode,
                        card.WritingScoreUpdatedAt,
                        card.CorrectCount,
                        card.IncorrectCount,
                        card.LastReviewedAt,
                        card.NextReviewDate,
                    })
                    .ToListAsync(cancellationToken);

                var items = new List<KanjiAssessmentItemResponse>();
                var writingScores = new List<int>();
                var totalReadingCorrect = 0;
                var totalReadingAnswers = 0;
                var totalCompoundCorrect = 0;
                var totalCompoundAnswers = 0;
                var totalPronunciationCorrect = 0;
                var totalPronunciationAnswers = 0;

                foreach (var group in cards.GroupBy(c => c.KanjiId))
                {
                    var writingCard = group
                        .Where(c => c.Mode == ReviewMode.Writing && c.WritingScore.HasValue)
                        .OrderByDescending(c => c.WritingScoreUpdatedAt ?? c.LastReviewedAt)
                        .FirstOrDefault();
                    var readingCards = group
                        .Where(c => c.SourceType == "KanjiReadingAssessment")
                        .ToList();
                    var compoundCards = group
                        .Where(c => c.SourceType == "KanjiCompoundAssessment")
                        .ToList();
                    var pronunciationCards = group
                        .Where(c => c.SourceType == "KanjiPronunciationPractice")
                        .ToList();

                    var readCorrect = readingCards.Sum(c => Math.Max(0, c.CorrectCount));
                    var readIncorrect = readingCards.Sum(c => Math.Max(0, c.IncorrectCount));
                    var readTotal = readCorrect + readIncorrect;
                    double? readAcc = readTotal > 0 ? Math.Round(readCorrect * 100d / readTotal, 1) : null;

                    var compoundCorrect = compoundCards.Sum(c => Math.Max(0, c.CorrectCount));
                    var compoundIncorrect = compoundCards.Sum(c => Math.Max(0, c.IncorrectCount));
                    var compoundTotal = compoundCorrect + compoundIncorrect;
                    double? compoundAcc = compoundTotal > 0 ? Math.Round(compoundCorrect * 100d / compoundTotal, 1) : null;

                    var pronCorrect = pronunciationCards.Sum(c => Math.Max(0, c.CorrectCount));
                    var pronIncorrect = pronunciationCards.Sum(c => Math.Max(0, c.IncorrectCount));
                    var pronTotal = pronCorrect + pronIncorrect;
                    double? pronAcc = pronTotal > 0 ? Math.Round(pronCorrect * 100d / pronTotal, 1) : null;

                    if (writingCard is not null)
                        writingScores.Add(writingCard.WritingScore!.Value);
                    if (readTotal > 0)
                    {
                        totalReadingCorrect += readCorrect;
                        totalReadingAnswers += readTotal;
                    }
                    if (compoundTotal > 0)
                    {
                        totalCompoundCorrect += compoundCorrect;
                        totalCompoundAnswers += compoundTotal;
                    }
                    if (pronTotal > 0)
                    {
                        totalPronunciationCorrect += pronCorrect;
                        totalPronunciationAnswers += pronTotal;
                    }

                    var isDue = (writingCard is not null && writingCard.NextReviewDate <= now)
                        || readingCards.Any(c => readTotal > 0 && c.NextReviewDate <= now)
                        || compoundCards.Any(c => compoundTotal > 0 && c.NextReviewDate <= now)
                        || pronunciationCards.Any(c => pronTotal > 0 && c.NextReviewDate <= now);

                    var writingScore = writingCard?.WritingScore;
                    var weakSkills = new List<string>();
                    if (writingScore.HasValue && writingScore.Value < 70) weakSkills.Add("writing");
                    if (readAcc.HasValue && readAcc.Value < 70) weakSkills.Add("reading");
                    if (compoundAcc.HasValue && compoundAcc.Value < 70) weakSkills.Add("compound");
                    if (pronAcc.HasValue && pronAcc.Value < 70) weakSkills.Add("pronunciation");

                    var isWeak = weakSkills.Count > 0;
                    var isMastered = !isWeak && (
                        (writingScore >= 85 && (!readAcc.HasValue || readAcc.Value >= 80) && (!compoundAcc.HasValue || compoundAcc.Value >= 80) && (!pronAcc.HasValue || pronAcc.Value >= 80))
                        || (readTotal >= 2 && readAcc >= 85 && (!writingScore.HasValue || writingScore.Value >= 80))
                        || (compoundTotal >= 2 && compoundAcc >= 85 && (!writingScore.HasValue || writingScore.Value >= 80)));

                    var status = isWeak ? "Weak" : isMastered ? "Mastered" : "Learning";
                    var recommendedAction = weakSkills.Count > 0
                        ? $"practice_{weakSkills[0]}"
                        : isDue
                            ? (writingScore.HasValue ? "practice_writing" : "practice_reading")
                            : null;

                    DateTime? lastAssessed = group
                        .Select(c => c.WritingScoreUpdatedAt ?? c.LastReviewedAt)
                        .Where(d => d.HasValue)
                        .OrderByDescending(d => d)
                        .FirstOrDefault();

                    items.Add(new KanjiAssessmentItemResponse
                    {
                        KanjiId = group.Key,
                        WritingScore = writingScore,
                        WritingPracticeMode = writingCard?.WritingPracticeMode,
                        ReadingCorrectCount = readCorrect,
                        ReadingIncorrectCount = readIncorrect,
                        ReadingAccuracyPercent = readAcc,
                        CompoundReadingCorrectCount = compoundCorrect,
                        CompoundReadingIncorrectCount = compoundIncorrect,
                        CompoundReadingAccuracyPercent = compoundAcc,
                        PronunciationCorrectCount = pronCorrect,
                        PronunciationIncorrectCount = pronIncorrect,
                        PronunciationAccuracyPercent = pronAcc,
                        WeakSkills = weakSkills,
                        RecommendedAction = recommendedAction,
                        Status = status,
                        NeedsPractice = isWeak || isDue,
                        IsDueForReview = isDue,
                        LastAssessedAt = lastAssessed,
                    });
                }

                var assessedReadingCount = items.Count(i => i.ReadingCorrectCount + i.ReadingIncorrectCount > 0);
                var assessedCompoundCount = items.Count(i => i.CompoundReadingCorrectCount + i.CompoundReadingIncorrectCount > 0);
                var assessedPronunciationCount = items.Count(i => i.PronunciationCorrectCount + i.PronunciationIncorrectCount > 0);

                double? avgWriting = writingScores.Count > 0 ? Math.Round(writingScores.Average(), 1) : null;
                double? avgReading = totalReadingAnswers > 0 ? Math.Round(totalReadingCorrect * 100d / totalReadingAnswers, 1) : null;
                double? avgCompound = totalCompoundAnswers > 0 ? Math.Round(totalCompoundCorrect * 100d / totalCompoundAnswers, 1) : null;
                double? avgPronunciation = totalPronunciationAnswers > 0 ? Math.Round(totalPronunciationCorrect * 100d / totalPronunciationAnswers, 1) : null;

                var subSkillAverages = new List<(string Key, string Label, double Score)>();
                if (avgWriting.HasValue) subSkillAverages.Add(("writing", "Viết nét Kanji", avgWriting.Value));
                if (avgReading.HasValue) subSkillAverages.Add(("reading", "Đọc âm On/Kun", avgReading.Value));
                if (avgCompound.HasValue) subSkillAverages.Add(("compound", "Đọc từ ghép Kanji", avgCompound.Value));
                if (avgPronunciation.HasValue) subSkillAverages.Add(("pronunciation", "Phát âm Kanji", avgPronunciation.Value));

                var weakest = subSkillAverages.OrderBy(s => s.Score).FirstOrDefault();
                string? weakestSubSkill = subSkillAverages.Count > 0 ? weakest.Key : null;
                string? recommendedSummary = null;
                if (subSkillAverages.Count > 0 && weakest.Score < 80)
                {
                    recommendedSummary = $"Kỹ năng Kanji yếu nhất hiện tại là {weakest.Label} ({weakest.Score}%). Hãy ưu tiên luyện thêm phần này.";
                }
                else if (items.Any(i => i.NeedsPractice))
                {
                    recommendedSummary = $"Có {items.Count(i => i.NeedsPractice)} chữ Kanji cần ôn lại theo lịch SM-2.";
                }

                return ApiResponse<KanjiAssessmentSummaryResponse>.Success(new KanjiAssessmentSummaryResponse
                {
                    AssessedWritingCount = writingScores.Count,
                    AverageWritingScore = avgWriting,
                    AssessedReadingCount = assessedReadingCount,
                    ReadingCorrectCount = totalReadingCorrect,
                    ReadingTotalAnswers = totalReadingAnswers,
                    ReadingAccuracyPercent = avgReading,
                    AssessedCompoundReadingCount = assessedCompoundCount,
                    CompoundReadingCorrectCount = totalCompoundCorrect,
                    CompoundReadingTotalAnswers = totalCompoundAnswers,
                    CompoundReadingAccuracyPercent = avgCompound,
                    AssessedPronunciationCount = assessedPronunciationCount,
                    PronunciationCorrectCount = totalPronunciationCorrect,
                    PronunciationTotalAnswers = totalPronunciationAnswers,
                    PronunciationAccuracyPercent = avgPronunciation,
                    WeakestSubSkill = weakestSubSkill,
                    RecommendedPracticeSummary = recommendedSummary,
                    WeakCount = items.Count(i => i.Status == "Weak"),
                    MasteredCount = items.Count(i => i.Status == "Mastered"),
                    DueForReviewCount = items.Count(i => i.IsDueForReview),
                    Items = items,
                });
            }
            catch (Exception ex)
            {
                return ApiResponse<KanjiAssessmentSummaryResponse>.Fail(
                    $"Không thể tải tổng quan đánh giá năng lực Kanji: {ex.Message}");
            }
        }

        public async Task<ApiResponse<SubmitKanjiReadingAssessmentResponse>> SubmitReadingAssessmentAsync(
            SubmitKanjiReadingAssessmentRequest request, CancellationToken cancellationToken)
        {
            try
            {
                var answers = request?.Answers;
                if (answers is null || answers.Count is < 3 or > 20)
                    return ApiResponse<SubmitKanjiReadingAssessmentResponse>.Fail(
                        "Bài đánh giá cách đọc cần có từ 3 đến 20 câu.", HttpStatusCode.BadRequest);
                if (answers.Any(answer => answer is null || answer.KanjiId <= 0
                    || string.IsNullOrWhiteSpace(answer.SelectedReading)
                    || answer.SelectedReading.Trim().Length > 30
                    || answer.ReadingType is not ("onYomi" or "kunYomi")))
                    return ApiResponse<SubmitKanjiReadingAssessmentResponse>.Fail(
                        "Câu trả lời cách đọc Kanji không hợp lệ.", HttpStatusCode.BadRequest);
                if (answers.Select(answer => answer.KanjiId).Distinct().Count() != answers.Count)
                    return ApiResponse<SubmitKanjiReadingAssessmentResponse>.Fail(
                        "Bài đánh giá không được lặp lại cùng một chữ Kanji.", HttpStatusCode.BadRequest);

                var kanjiIds = answers.Select(answer => answer.KanjiId).ToArray();
                var kanjiRows = await unitOfWork.Kanjis.FindAsync(
                    kanji => kanjiIds.Contains(kanji.Id) && !kanji.IsDeleted && kanji.Status == ContentStatus.Published,
                    cancellationToken);
                var kanjiById = kanjiRows.ToDictionary(kanji => kanji.Id);
                if (kanjiById.Count != kanjiIds.Length)
                    return ApiResponse<SubmitKanjiReadingAssessmentResponse>.Fail(
                        "Một hoặc nhiều chữ Kanji không tồn tại hoặc chưa được xuất bản.", HttpStatusCode.BadRequest);

                var userId = claimService.GetUserClaim().Id;
                var existingCards = await unitOfWork.ReviewCards.FindAsync(
                    card => card.UserId == userId && card.Mode == ReviewMode.Recognition
                        && card.SourceType == "KanjiReadingAssessment"
                        && card.KanjiId.HasValue && kanjiIds.Contains(card.KanjiId.Value),
                    cancellationToken);
                var cardsByKanji = existingCards
                    .GroupBy(card => card.KanjiId!.Value)
                    .ToDictionary(group => group.Key, group => group.OrderByDescending(card => card.LastReviewedAt).First());
                var now = DateTime.UtcNow;
                var answerResults = new List<(ReviewCard Card, bool IsCorrect, int Quality, string SelectedReading,
                    int PreviousInterval, double PreviousEaseFactor)>();

                foreach (var answer in answers)
                {
                    var kanji = kanjiById[answer.KanjiId];
                    var readings = (answer.ReadingType == "onYomi" ? kanji.OnYomi : kanji.KunYomi)
                        .Split(new[] { '、', ',', '，', ';', '；', '/', '／', '・', ' ', '\r', '\n', '\t' },
                            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    var isCorrect = readings.Contains(answer.SelectedReading.Trim(), StringComparer.Ordinal);
                    var quality = isCorrect ? 4 : 1;
                    var isNewCard = false;
                    if (!cardsByKanji.TryGetValue(answer.KanjiId, out var card))
                    {
                        isNewCard = true;
                        card = new ReviewCard
                        {
                            UserId = userId,
                            KanjiId = kanji.Id,
                            Mode = ReviewMode.Recognition,
                            CardType = "Kanji",
                            SourceType = "KanjiReadingAssessment",
                            FrontText = kanji.Character,
                            BackText = kanji.Meaning,
                            Reading = string.Join("、", new[] { kanji.OnYomi, kanji.KunYomi }.Where(value => !string.IsNullOrWhiteSpace(value))),
                            EaseFactor = 2.5,
                            IntervalDays = 0,
                            Repetitions = 0,
                            NextReviewDate = now,
                        };
                        cardsByKanji.Add(kanji.Id, card);
                        await unitOfWork.ReviewCards.AddAsync(card, cancellationToken);
                    }

                    var previousInterval = card.IntervalDays;
                    var previousEaseFactor = card.EaseFactor;
                    if (isCorrect) card.CorrectCount++;
                    else card.IncorrectCount++;
                    card.CardType = "Kanji";
                    card.SourceType = "KanjiReadingAssessment";
                    card.LastReviewedAt = now;
                    ApplySm2(card, quality);
                    if (!isNewCard) unitOfWork.ReviewCards.Update(card);
                    answerResults.Add((card, isCorrect, quality, answer.SelectedReading.Trim(), previousInterval, previousEaseFactor));
                }

                await unitOfWork.SaveChangesAsync(cancellationToken);
                foreach (var result in answerResults)
                {
                    await unitOfWork.ReviewHistories.AddAsync(new ReviewHistory
                    {
                        ReviewCardId = result.Card.Id,
                        Rating = MapQualityToRating(result.Quality),
                        Quality = result.Quality,
                        ReviewedAt = now,
                        StudyMode = "mcq",
                        UserAnswer = result.SelectedReading,
                        IsCorrect = result.IsCorrect,
                        PreviousIntervalDays = Math.Max(0, result.PreviousInterval),
                        NewIntervalDays = result.Card.IntervalDays,
                        PreviousEaseFactor = result.PreviousEaseFactor,
                        NewEaseFactor = result.Card.EaseFactor,
                    }, cancellationToken);
                }
                await unitOfWork.SaveChangesAsync(cancellationToken);

                var correctCount = answerResults.Count(result => result.IsCorrect);
                return ApiResponse<SubmitKanjiReadingAssessmentResponse>.Success(new SubmitKanjiReadingAssessmentResponse
                {
                    CorrectCount = correctCount,
                    TotalCount = answerResults.Count,
                    ScorePercent = Math.Round(correctCount * 100d / answerResults.Count, 1),
                });
            }
            catch (Exception ex)
            {
                return ApiResponse<SubmitKanjiReadingAssessmentResponse>.Fail(
                    $"Không thể ghi nhận kết quả đánh giá cách đọc Kanji: {ex.Message}");
            }
        }

        public async Task<ApiResponse<SubmitKanjiPronunciationResponse>> SubmitPronunciationAsync(
            SubmitKanjiPronunciationRequest request, CancellationToken cancellationToken)
        {
            try
            {
                if (request is null || request.KanjiId <= 0)
                    return ApiResponse<SubmitKanjiPronunciationResponse>.Fail("KanjiId không hợp lệ.", HttpStatusCode.BadRequest);

                var kanji = await unitOfWork.Kanjis.Query()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(k => k.Id == request.KanjiId && !k.IsDeleted && k.Status == ContentStatus.Published, cancellationToken);
                if (kanji is null)
                    return ApiResponse<SubmitKanjiPronunciationResponse>.NotFound("Không tìm thấy chữ Kanji.");

                var spoken = (request.SpokenText ?? string.Empty).Trim();
                if (spoken.Length > 100) spoken = spoken[..100];

                var serverMatched = MatchesKanjiPronunciation(kanji, spoken);
                var isMatched = serverMatched || (request.ClientMatched && !string.IsNullOrWhiteSpace(spoken));
                var userId = claimService.GetUserClaim().Id;
                var now = DateTime.UtcNow;

                var existing = (await unitOfWork.ReviewCards.FindAsync(
                    card => card.UserId == userId && !card.IsDeleted
                        && card.Mode == ReviewMode.Recognition
                        && card.SourceType == "KanjiPronunciationPractice"
                        && card.KanjiId == kanji.Id,
                    cancellationToken))
                    .OrderByDescending(card => card.LastReviewedAt)
                    .FirstOrDefault();

                var card = existing;
                if (card is null)
                {
                    card = new ReviewCard
                    {
                        UserId = userId,
                        KanjiId = kanji.Id,
                        Mode = ReviewMode.Recognition,
                        CardType = "Kanji",
                        SourceType = "KanjiPronunciationPractice",
                        SourceId = kanji.Id,
                        FrontText = kanji.Character,
                        BackText = kanji.Meaning,
                        Reading = string.Join(" / ", new[] { kanji.OnYomi, kanji.KunYomi }.Where(v => !string.IsNullOrWhiteSpace(v))),
                        Meaning = kanji.Meaning,
                        AudioUrl = kanji.AudioUrl,
                        EaseFactor = 2.5,
                        IntervalDays = 0,
                        Repetitions = 0,
                        NextReviewDate = now,
                    };
                    await unitOfWork.ReviewCards.AddAsync(card, cancellationToken);
                }

                var previousInterval = card.IntervalDays;
                var previousEase = card.EaseFactor;
                var quality = isMatched ? 4 : 1;
                ApplySm2(card, quality);
                card.LastReviewedAt = now;
                if (isMatched) card.CorrectCount += 1;
                else card.IncorrectCount += 1;

                if (existing is not null)
                    unitOfWork.ReviewCards.Update(card);

                await unitOfWork.SaveChangesAsync(cancellationToken);

                await unitOfWork.ReviewHistories.AddAsync(new ReviewHistory
                {
                    ReviewCardId = card.Id,
                    Rating = MapQualityToRating(quality),
                    Quality = quality,
                    ReviewedAt = now,
                    StudyMode = "pronunciation",
                    UserAnswer = spoken,
                    IsCorrect = isMatched,
                    PreviousIntervalDays = Math.Max(0, previousInterval),
                    NewIntervalDays = card.IntervalDays,
                    PreviousEaseFactor = previousEase,
                    NewEaseFactor = card.EaseFactor,
                }, cancellationToken);
                await unitOfWork.SaveChangesAsync(cancellationToken);

                var total = Math.Max(1, card.CorrectCount + card.IncorrectCount);
                return ApiResponse<SubmitKanjiPronunciationResponse>.Success(new SubmitKanjiPronunciationResponse
                {
                    KanjiId = kanji.Id,
                    Character = kanji.Character,
                    IsMatched = isMatched,
                    SpokenText = spoken,
                    CorrectCount = card.CorrectCount,
                    IncorrectCount = card.IncorrectCount,
                    AccuracyPercent = Math.Round(card.CorrectCount * 100d / total, 1),
                    NextReviewDate = card.NextReviewDate,
                });
            }
            catch (Exception ex)
            {
                return ApiResponse<SubmitKanjiPronunciationResponse>.Fail(
                    $"Không thể lưu kết quả luyện phát âm Kanji: {ex.Message}");
            }
        }

        public async Task<ApiResponse<List<KanjiCompoundQuizItemResponse>>> GetCompoundReadingQuizAsync(
            string? levelCode, int count, CancellationToken cancellationToken)
        {
            try
            {
                var safeCount = Math.Clamp(count, 3, 10);
                var userId = claimService.GetUserClaim().Id;
                var normalizedLevel = string.IsNullOrWhiteSpace(levelCode) || string.Equals(levelCode.Trim(), "ALL", StringComparison.OrdinalIgnoreCase)
                    ? null
                    : levelCode.Trim().ToUpperInvariant();

                var kanjiQuery = unitOfWork.Kanjis.Query()
                    .AsNoTracking()
                    .Where(k => !k.IsDeleted && k.Status == ContentStatus.Published && !string.IsNullOrWhiteSpace(k.Character));

                if (normalizedLevel is not null)
                {
                    kanjiQuery = kanjiQuery.Where(k => k.ContentLevelMappings!.Any(m =>
                        !m.IsDeleted && m.CertificateLevel != null && !m.CertificateLevel.IsDeleted
                        && m.CertificateLevel.Code.ToUpper() == normalizedLevel));
                }

                var kanjis = await kanjiQuery
                    .Select(k => new
                    {
                        k.Id,
                        k.Character,
                        LevelCode = k.ContentLevelMappings!
                            .Where(m => !m.IsDeleted && m.CertificateLevel != null && !m.CertificateLevel.IsDeleted)
                            .Select(m => m.CertificateLevel.Code)
                            .FirstOrDefault(),
                    })
                    .Take(250)
                    .ToListAsync(cancellationToken);

                if (kanjis.Count == 0)
                    return ApiResponse<List<KanjiCompoundQuizItemResponse>>.Success([]);

                var vocabCandidates = await unitOfWork.Vocabularies.Query()
                    .AsNoTracking()
                    .Where(v => !v.IsDeleted && v.Status == ContentStatus.Published
                        && !string.IsNullOrWhiteSpace(v.Word)
                        && !string.IsNullOrWhiteSpace(v.Reading)
                        && v.Word.Length >= 2)
                    .Select(v => new { v.Id, v.Word, v.Reading, v.Meaning })
                    .Take(1200)
                    .ToListAsync(cancellationToken);

                if (vocabCandidates.Count < 4)
                    return ApiResponse<List<KanjiCompoundQuizItemResponse>>.Success([]);

                // Ưu tiên chữ Kanji đang yếu hoặc đến hạn ôn của học viên.
                var weakKanjiIds = (await unitOfWork.ReviewCards.Query()
                    .AsNoTracking()
                    .Where(c => !c.IsDeleted && c.UserId == userId && c.KanjiId.HasValue
                        && ((c.Mode == ReviewMode.Writing && c.WritingScore < 70)
                            || (c.IncorrectCount > c.CorrectCount)
                            || c.NextReviewDate <= DateTime.UtcNow))
                    .Select(c => c.KanjiId!.Value)
                    .Distinct()
                    .ToListAsync(cancellationToken)).ToHashSet();

                var orderedKanjis = kanjis
                    .OrderByDescending(k => weakKanjiIds.Contains(k.Id))
                    .ThenBy(k => k.Id)
                    .ToList();

                var allReadings = vocabCandidates
                    .Select(v => v.Reading.Trim())
                    .Where(r => !string.IsNullOrWhiteSpace(r))
                    .Distinct(StringComparer.Ordinal)
                    .ToList();

                var quizItems = new List<KanjiCompoundQuizItemResponse>(safeCount);
                var usedVocabIds = new HashSet<int>();
                var seedSalt = HashCode.Combine(userId, DateTime.UtcNow.DayOfYear, DateTime.UtcNow.Hour);

                foreach (var k in orderedKanjis)
                {
                    if (quizItems.Count >= safeCount) break;
                    var match = vocabCandidates.FirstOrDefault(v =>
                        !usedVocabIds.Contains(v.Id)
                        && v.Word.Contains(k.Character, StringComparison.Ordinal)
                        && !string.Equals(v.Word.Trim(), k.Character.Trim(), StringComparison.Ordinal));
                    if (match is null) continue;

                    var correctReading = match.Reading.Trim();
                    var distractors = allReadings
                        .Where(r => !string.Equals(r, correctReading, StringComparison.Ordinal))
                        .OrderBy(r => HashCode.Combine(seedSalt, match.Id, r))
                        .Take(3)
                        .ToList();
                    if (distractors.Count < 3) continue;

                    var options = new List<string>(4) { correctReading };
                    options.AddRange(distractors);
                    options = [.. options.OrderBy(opt => HashCode.Combine(seedSalt, k.Id, opt))];

                    usedVocabIds.Add(match.Id);
                    quizItems.Add(new KanjiCompoundQuizItemResponse
                    {
                        KanjiId = k.Id,
                        KanjiCharacter = k.Character,
                        VocabularyId = match.Id,
                        Word = match.Word.Trim(),
                        Meaning = match.Meaning?.Trim() ?? string.Empty,
                        LevelCode = k.LevelCode ?? normalizedLevel,
                        Options = options,
                    });
                }

                return ApiResponse<List<KanjiCompoundQuizItemResponse>>.Success(quizItems);
            }
            catch (Exception ex)
            {
                return ApiResponse<List<KanjiCompoundQuizItemResponse>>.Fail(
                    $"Không thể tải bài luyện đọc từ ghép Kanji: {ex.Message}");
            }
        }

        public async Task<ApiResponse<SubmitKanjiCompoundAssessmentResponse>> SubmitCompoundReadingAssessmentAsync(
            SubmitKanjiCompoundAssessmentRequest request, CancellationToken cancellationToken)
        {
            try
            {
                var answers = request?.Answers;
                if (answers is null || answers.Count is < 1 or > 20)
                    return ApiResponse<SubmitKanjiCompoundAssessmentResponse>.Fail(
                        "Bài luyện đọc từ ghép cần có từ 1 đến 20 câu.", HttpStatusCode.BadRequest);

                var vocabIds = answers.Select(a => a.VocabularyId).Distinct().ToArray();
                var kanjiIds = answers.Select(a => a.KanjiId).Distinct().ToArray();

                var vocabs = await unitOfWork.Vocabularies.FindAsync(
                    v => vocabIds.Contains(v.Id) && !v.IsDeleted && v.Status == ContentStatus.Published,
                    cancellationToken);
                var vocabById = vocabs.ToDictionary(v => v.Id);

                var kanjis = await unitOfWork.Kanjis.FindAsync(
                    k => kanjiIds.Contains(k.Id) && !k.IsDeleted && k.Status == ContentStatus.Published,
                    cancellationToken);
                var kanjiById = kanjis.ToDictionary(k => k.Id);

                var userId = claimService.GetUserClaim().Id;
                var existingCards = await unitOfWork.ReviewCards.FindAsync(
                    card => card.UserId == userId && !card.IsDeleted
                        && card.Mode == ReviewMode.Recognition
                        && card.SourceType == "KanjiCompoundAssessment"
                        && card.KanjiId.HasValue && kanjiIds.Contains(card.KanjiId.Value),
                    cancellationToken);
                var cardsByKanji = existingCards
                    .GroupBy(c => c.KanjiId!.Value)
                    .ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.LastReviewedAt).First());

                var now = DateTime.UtcNow;
                var results = new List<KanjiCompoundAnswerResultResponse>();
                var historyBuffer = new List<(ReviewCard Card, bool IsCorrect, int Quality, string Selected, int PrevInterval, double PrevEase)>();

                foreach (var ans in answers)
                {
                    if (!vocabById.TryGetValue(ans.VocabularyId, out var vocab) || !kanjiById.TryGetValue(ans.KanjiId, out var kanji))
                        continue;

                    var selected = (ans.SelectedReading ?? string.Empty).Trim();
                    var expected = (vocab.Reading ?? string.Empty).Trim();
                    var isCorrect = string.Equals(NormalizeKanaForComparison(selected), NormalizeKanaForComparison(expected), StringComparison.Ordinal);

                    if (!cardsByKanji.TryGetValue(kanji.Id, out var card))
                    {
                        card = new ReviewCard
                        {
                            UserId = userId,
                            KanjiId = kanji.Id,
                            Mode = ReviewMode.Recognition,
                            CardType = "Kanji",
                            SourceType = "KanjiCompoundAssessment",
                            SourceId = vocab.Id,
                            FrontText = vocab.Word,
                            BackText = vocab.Meaning,
                            Reading = expected,
                            Meaning = vocab.Meaning,
                            EaseFactor = 2.5,
                            IntervalDays = 0,
                            Repetitions = 0,
                            NextReviewDate = now,
                        };
                        await unitOfWork.ReviewCards.AddAsync(card, cancellationToken);
                        cardsByKanji[kanji.Id] = card;
                    }
                    else
                    {
                        unitOfWork.ReviewCards.Update(card);
                    }

                    var prevInterval = card.IntervalDays;
                    var prevEase = card.EaseFactor;
                    var quality = isCorrect ? 4 : 1;
                    ApplySm2(card, quality);
                    card.LastReviewedAt = now;
                    if (isCorrect) card.CorrectCount += 1;
                    else card.IncorrectCount += 1;

                    historyBuffer.Add((card, isCorrect, quality, selected, prevInterval, prevEase));
                    results.Add(new KanjiCompoundAnswerResultResponse
                    {
                        KanjiId = kanji.Id,
                        VocabularyId = vocab.Id,
                        Word = vocab.Word,
                        SelectedReading = selected,
                        ExpectedReading = expected,
                        IsCorrect = isCorrect,
                    });
                }

                if (results.Count == 0)
                    return ApiResponse<SubmitKanjiCompoundAssessmentResponse>.Fail("Không có câu trả lời hợp lệ.", HttpStatusCode.BadRequest);

                await unitOfWork.SaveChangesAsync(cancellationToken);

                foreach (var h in historyBuffer)
                {
                    await unitOfWork.ReviewHistories.AddAsync(new ReviewHistory
                    {
                        ReviewCardId = h.Card.Id,
                        Rating = MapQualityToRating(h.Quality),
                        Quality = h.Quality,
                        ReviewedAt = now,
                        StudyMode = "compound_mcq",
                        UserAnswer = h.Selected,
                        IsCorrect = h.IsCorrect,
                        PreviousIntervalDays = Math.Max(0, h.PrevInterval),
                        NewIntervalDays = h.Card.IntervalDays,
                        PreviousEaseFactor = h.PrevEase,
                        NewEaseFactor = h.Card.EaseFactor,
                    }, cancellationToken);
                }
                await unitOfWork.SaveChangesAsync(cancellationToken);

                var correctCount = results.Count(r => r.IsCorrect);
                return ApiResponse<SubmitKanjiCompoundAssessmentResponse>.Success(new SubmitKanjiCompoundAssessmentResponse
                {
                    CorrectCount = correctCount,
                    TotalQuestions = results.Count,
                    AccuracyPercent = Math.Round(correctCount * 100d / results.Count, 1),
                    Results = results,
                });
            }
            catch (Exception ex)
            {
                return ApiResponse<SubmitKanjiCompoundAssessmentResponse>.Fail(
                    $"Không thể lưu kết quả luyện đọc từ ghép Kanji: {ex.Message}");
            }
        }

        private static bool MatchesKanjiPronunciation(Kanji kanji, string spokenText)
        {
            var normalizedSpoken = NormalizeKanaForComparison(spokenText);
            if (string.IsNullOrWhiteSpace(normalizedSpoken)) return false;
            if (!string.IsNullOrWhiteSpace(kanji.Character) && spokenText.Contains(kanji.Character, StringComparison.Ordinal))
                return true;

            var readings = new[] { kanji.OnYomi, kanji.KunYomi }
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .SelectMany(r => r!.Split(['、', ',', '/', '・', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Select(r => NormalizeKanaForComparison(r.Replace(".", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal)))
                .Where(r => !string.IsNullOrWhiteSpace(r));

            return readings.Any(target =>
                string.Equals(normalizedSpoken, target, StringComparison.Ordinal)
                || normalizedSpoken.Contains(target, StringComparison.Ordinal)
                || target.Contains(normalizedSpoken, StringComparison.Ordinal));
        }

        private static string NormalizeKanaForComparison(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            var chars = input.Trim().Where(c => !char.IsWhiteSpace(c) && !char.IsPunctuation(c)).ToArray();
            for (var i = 0; i < chars.Length; i++)
            {
                // Chuyển Katakana (U+30A1..U+30F6) sang Hiragana (U+3041..U+3096) để so sánh đồng nhất.
                if (chars[i] is >= '\u30A1' and <= '\u30F6')
                    chars[i] = (char)(chars[i] - 0x60);
            }
            return new string(chars);
        }

        private static KanjiWritingQueueItem MapToQueueItem(Kanji kanji, bool isNew, ReviewCard? card = null) => new()
        {
            KanjiId = kanji.Id,
            Character = kanji.Character,
            Meaning = kanji.Meaning,
            SinoVietnamese = kanji.SinoVietnamese,
            OnYomi = kanji.OnYomi,
            KunYomi = kanji.KunYomi,
            StrokeCount = kanji.StrokeCount,
            IsNew = isNew,
            WritingScore = card?.WritingScore,
            WritingPracticeMode = card?.WritingPracticeMode,
        };

        // 0 lỗi -> nhớ hoàn hảo (5); mỗi lỗi thêm trừ dần; >=4 lỗi coi như chưa nhớ cách viết (1).
        private static int MapMistakesToQuality(int totalMistakes) => totalMistakes switch
        {
            0 => 5,
            1 => 4,
            2 => 3,
            3 => 2,
            _ => 1,
        };

        private static ReviewRating MapQualityToRating(int quality) => quality switch
        {
            >= 4 => ReviewRating.Easy,
            3 => ReviewRating.Good,
            2 => ReviewRating.Hard,
            _ => ReviewRating.Again,
        };

        // Công thức SM-2 chuẩn (SuperMemo 2).
        private static void ApplySm2(ReviewCard item, int quality)
        {
            if (quality >= 3)
            {
                item.IntervalDays = item.Repetitions switch
                {
                    0 => 1,
                    1 => 6,
                    _ => (int)Math.Round(item.IntervalDays * item.EaseFactor),
                };
                item.Repetitions += 1;
            }
            else
            {
                item.Repetitions = 0;
                item.IntervalDays = 1;
            }

            item.EaseFactor += 0.1 - (5 - quality) * (0.08 + (5 - quality) * 0.02);
            if (item.EaseFactor < 1.3) item.EaseFactor = 1.3;

            item.NextReviewDate = DateTime.UtcNow.AddDays(item.IntervalDays);
        }
    }
}
