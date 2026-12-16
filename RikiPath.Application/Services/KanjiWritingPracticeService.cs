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

                foreach (var group in cards.GroupBy(c => c.KanjiId))
                {
                    var writingCard = group
                        .Where(c => c.Mode == ReviewMode.Writing && c.WritingScore.HasValue)
                        .OrderByDescending(c => c.WritingScoreUpdatedAt ?? c.LastReviewedAt)
                        .FirstOrDefault();
                    var readingCards = group
                        .Where(c => c.SourceType == "KanjiReadingAssessment")
                        .ToList();

                    var readCorrect = readingCards.Sum(c => Math.Max(0, c.CorrectCount));
                    var readIncorrect = readingCards.Sum(c => Math.Max(0, c.IncorrectCount));
                    var readTotal = readCorrect + readIncorrect;
                    double? readAcc = readTotal > 0 ? Math.Round(readCorrect * 100d / readTotal, 1) : null;

                    if (writingCard is not null)
                        writingScores.Add(writingCard.WritingScore!.Value);
                    if (readTotal > 0)
                    {
                        totalReadingCorrect += readCorrect;
                        totalReadingAnswers += readTotal;
                    }

                    var isDue = (writingCard is not null && writingCard.NextReviewDate <= now)
                        || readingCards.Any(c => readTotal > 0 && c.NextReviewDate <= now);

                    var writingScore = writingCard?.WritingScore;
                    var isWeak = (writingScore.HasValue && writingScore.Value < 70)
                        || (readAcc.HasValue && readAcc.Value < 70);
                    var isMastered = !isWeak && (
                        (writingScore >= 85 && (!readAcc.HasValue || readAcc.Value >= 80))
                        || (readTotal >= 2 && readAcc >= 85 && (!writingScore.HasValue || writingScore.Value >= 80)));

                    var status = isWeak ? "Weak" : isMastered ? "Mastered" : "Learning";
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
                        Status = status,
                        NeedsPractice = isWeak || isDue,
                        IsDueForReview = isDue,
                        LastAssessedAt = lastAssessed,
                    });
                }

                var assessedReadingCount = items.Count(i => i.ReadingCorrectCount + i.ReadingIncorrectCount > 0);
                return ApiResponse<KanjiAssessmentSummaryResponse>.Success(new KanjiAssessmentSummaryResponse
                {
                    AssessedWritingCount = writingScores.Count,
                    AverageWritingScore = writingScores.Count > 0 ? Math.Round(writingScores.Average(), 1) : null,
                    AssessedReadingCount = assessedReadingCount,
                    ReadingCorrectCount = totalReadingCorrect,
                    ReadingTotalAnswers = totalReadingAnswers,
                    ReadingAccuracyPercent = totalReadingAnswers > 0
                        ? Math.Round(totalReadingCorrect * 100d / totalReadingAnswers, 1)
                        : null,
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
