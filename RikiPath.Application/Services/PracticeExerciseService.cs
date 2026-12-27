using System.Net;
using Microsoft.Extensions.Logging;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.PracticeExercises;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.PracticeExercises;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services
{
    public sealed class PracticeExerciseService(
        IUnitOfWork unitOfWork,
        ILogger<PracticeExerciseService> logger) : IPracticeExerciseService
    {
        private const int MaxTextAnswerLength = 2000;

        public async Task<ApiResponse<List<PracticeExerciseSummaryResponse>>> GetByLessonAsync(
            int lessonId,
            int userId,
            CancellationToken cancellationToken)
        {
            if (lessonId <= 0)
                return ApiResponse<List<PracticeExerciseSummaryResponse>>.Fail(
                    "LessonId phải là số nguyên dương.");

            try
            {
                var lesson = await unitOfWork.Lessons.GetByIdAsync(lessonId, cancellationToken);
                if (lesson is null || lesson.IsDeleted || lesson.Status != ContentStatus.Published)
                    return ApiResponse<List<PracticeExerciseSummaryResponse>>.NotFound(
                        "Không tìm thấy bài học.");

                var exercises = await unitOfWork.PracticeExercises.FindAsync(
                    exercise => exercise.LessonId == lessonId && !exercise.IsDeleted,
                    cancellationToken);

                if (exercises.Count == 0)
                    return ApiResponse<List<PracticeExerciseSummaryResponse>>.Success(new());

                var exerciseIds = exercises.Select(exercise => exercise.Id).ToList();
                var skillIds = exercises.Select(exercise => exercise.LanguageSkillId).Distinct().ToList();

                // Các query chạy tuần tự vì DbContext không an toàn khi dùng song song.
                var skills = await unitOfWork.LanguageSkills.FindAsync(
                    skill => skillIds.Contains(skill.Id) && !skill.IsDeleted,
                    cancellationToken);
                var questions = await unitOfWork.PracticeQuestions.FindAsync(
                    question => exerciseIds.Contains(question.PracticeExerciseId) && !question.IsDeleted,
                    cancellationToken);
                var attempts = await unitOfWork.PracticeExerciseAttempts.FindAsync(
                    attempt => attempt.UserId == userId
                               && attempt.HomeworkAssignmentId == null
                               && !attempt.IsDeleted
                               && exerciseIds.Contains(attempt.PracticeExerciseId),
                    cancellationToken);

                var skillNames = skills.ToDictionary(skill => skill.Id, skill => skill.Name);
                var questionCounts = questions
                    .GroupBy(question => question.PracticeExerciseId)
                    .ToDictionary(group => group.Key, group => group.Count());
                var attemptsByExercise = attempts
                    .GroupBy(attempt => attempt.PracticeExerciseId)
                    .ToDictionary(group => group.Key, group => group.ToList());

                var response = exercises
                    .OrderBy(exercise => exercise.SortOrder)
                    .Select(exercise =>
                    {
                        attemptsByExercise.TryGetValue(exercise.Id, out var exerciseAttempts);
                        var latest = exerciseAttempts?
                            .OrderByDescending(attempt => attempt.StartedAt)
                            .FirstOrDefault();
                        var best = exerciseAttempts?
                            .Where(attempt => attempt.IsCompleted && attempt.ScorePercent.HasValue)
                            .Max(attempt => attempt.ScorePercent);

                        return new PracticeExerciseSummaryResponse
                        {
                            Id = exercise.Id,
                            LessonId = exercise.LessonId ?? 0,
                            Title = exercise.Title,
                            ImageUrl = exercise.ImageUrl,
                            Description = exercise.Description,
                            LanguageSkillId = exercise.LanguageSkillId,
                            LanguageSkillName = skillNames.GetValueOrDefault(exercise.LanguageSkillId, string.Empty),
                            SortOrder = exercise.SortOrder,
                            QuestionCount = questionCounts.GetValueOrDefault(exercise.Id),
                            BestScorePercent = best,
                            LatestAttempt = latest is null
                                ? null
                                : new PracticeLatestAttemptResponse
                                {
                                    AttemptId = latest.Id,
                                    IsCompleted = latest.IsCompleted,
                                    ScorePercent = latest.ScorePercent,
                                    StartedAt = latest.StartedAt,
                                    SubmittedAt = latest.SubmittedAt,
                                },
                        };
                    })
                    .ToList();

                return ApiResponse<List<PracticeExerciseSummaryResponse>>.Success(response);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Không thể tải danh sách bài luyện tập của Lesson {LessonId}.", lessonId);
                return ApiResponse<List<PracticeExerciseSummaryResponse>>.Fail(
                    "Không thể tải danh sách bài luyện tập.",
                    HttpStatusCode.InternalServerError);
            }
        }

        public async Task<ApiResponse<List<PracticeExerciseSummaryResponse>>> GetByLanguageSkillAsync(
            int languageSkillId,
            int certificateLevelId,
            int userId,
            CancellationToken cancellationToken)
        {
            if (languageSkillId <= 0 || certificateLevelId <= 0)
                return ApiResponse<List<PracticeExerciseSummaryResponse>>.Fail(
                    "LanguageSkillId và CertificateLevelId phải là số nguyên dương.");

            try
            {
                var level = await unitOfWork.CertificateLevels.FirstOrDefaultAsync(
                    item => item.Id == certificateLevelId
                        && !item.IsDeleted
                        && !item.CertificateType.IsDeleted
                        && item.CertificateType.IsActive
                        && item.CertificateType.Name == "JLPT",
                    cancellationToken);
                if (level is null)
                    return ApiResponse<List<PracticeExerciseSummaryResponse>>.NotFound(
                        $"Không tìm thấy cấp độ JLPT Id = {certificateLevelId}.");

                var skills = await unitOfWork.LanguageSkills.FindAsync(
                    skill => skill.Id == languageSkillId && !skill.IsDeleted,
                    cancellationToken);
                var skillName = skills.FirstOrDefault()?.Name;
                if (string.IsNullOrWhiteSpace(skillName))
                    return ApiResponse<List<PracticeExerciseSummaryResponse>>.NotFound(
                        $"Không tìm thấy kỹ năng Id = {languageSkillId}.");

                var lessons = await unitOfWork.Lessons.GetLearnerVisibleByLevelAsync(
                    certificateLevelId,
                    userId,
                    cancellationToken);
                var lessonIds = lessons.Select(lesson => lesson.Id).ToList();
                var exercises = new List<PracticeExercise>();
                if (lessonIds.Count > 0)
                {
                    exercises.AddRange(await unitOfWork.PracticeExercises.FindAsync(
                        exercise => !exercise.IsDeleted
                                    && exercise.LanguageSkillId == languageSkillId
                                    && exercise.LessonId.HasValue
                                    && lessonIds.Contains(exercise.LessonId.Value),
                        cancellationToken));
                }

                exercises.AddRange(await unitOfWork.PracticeExercises.FindAsync(
                    exercise => !exercise.IsDeleted
                                && exercise.LanguageSkillId == languageSkillId
                                && exercise.Scope == PracticeExerciseScopes.SelfPractice
                                && !exercise.LessonId.HasValue
                                && (!exercise.CertificateLevelId.HasValue
                                    || exercise.CertificateLevelId == certificateLevelId),
                    cancellationToken));
                if (exercises.Count == 0)
                    return ApiResponse<List<PracticeExerciseSummaryResponse>>.Success(new());

                var lessonById = lessons.ToDictionary(lesson => lesson.Id);
                var exerciseIds = exercises.Select(exercise => exercise.Id).ToList();
                var questionIds = (await unitOfWork.PracticeQuestions.FindAsync(
                    question => exerciseIds.Contains(question.PracticeExerciseId) && !question.IsDeleted,
                    cancellationToken)).ToList();
                var questionCounts = questionIds
                    .GroupBy(question => question.PracticeExerciseId)
                    .ToDictionary(group => group.Key, group => group.Count());
                var attempts = await unitOfWork.PracticeExerciseAttempts.FindAsync(
                    attempt => attempt.UserId == userId
                               && attempt.HomeworkAssignmentId == null
                               && !attempt.IsDeleted
                               && exerciseIds.Contains(attempt.PracticeExerciseId),
                    cancellationToken);
                var attemptsByExercise = attempts
                    .GroupBy(attempt => attempt.PracticeExerciseId)
                    .ToDictionary(group => group.Key, group => group.ToList());
                var attemptedLessonIds = await LessonPracticeProgress.AttemptedAsync(
                    unitOfWork,
                    userId,
                    lessonIds,
                    cancellationToken);

                var response = exercises
                    .Where(exercise => questionCounts.ContainsKey(exercise.Id))
                    .OrderBy(exercise => lessonById.GetValueOrDefault(exercise.LessonId ?? 0)?.SortOrder ?? int.MaxValue)
                    .ThenBy(exercise => exercise.SortOrder)
                    .Select(exercise =>
                    {
                        attemptsByExercise.TryGetValue(exercise.Id, out var exerciseAttempts);
                        var latest = exerciseAttempts?
                            .OrderByDescending(attempt => attempt.StartedAt)
                            .FirstOrDefault();
                        var best = exerciseAttempts?
                            .Where(attempt => attempt.IsCompleted && attempt.ScorePercent.HasValue)
                            .Max(attempt => attempt.ScorePercent);
                        var lessonId = exercise.LessonId ?? 0;
                        var lesson = lessonById.GetValueOrDefault(lessonId);
                        var lessonStudied = lesson?.LessonProgresses?.Any(progress => progress.IsCompleted) == true
                            || attemptedLessonIds.Contains(lessonId);

                        return new PracticeExerciseSummaryResponse
                        {
                            Id = exercise.Id,
                            MinimumPassingScorePercent = exercise.PassingScorePercent,
                            Passed = exerciseAttempts?.Any(attempt => attempt.IsCompleted
                                && attempt.ScorePercent.HasValue
                                && attempt.ScorePercent.Value >= exercise.PassingScorePercent) == true,
                            LessonId = lessonId,
                            LessonTitle = lesson?.Title ?? string.Empty,
                            LessonStudied = lessonStudied,
                            CertificateLevelId = lesson is null
                                ? exercise.CertificateLevelId
                                : lesson.CertificateLevelId,
                            Scope = exercise.Scope,
                            Title = exercise.Title,
                            ImageUrl = exercise.ImageUrl,
                            Description = exercise.Description,
                            LanguageSkillId = exercise.LanguageSkillId,
                            LanguageSkillName = skillName,
                            SortOrder = exercise.SortOrder,
                            QuestionCount = questionCounts.GetValueOrDefault(exercise.Id),
                            BestScorePercent = best,
                            LatestAttempt = latest is null
                                ? null
                                : new PracticeLatestAttemptResponse
                                {
                                    AttemptId = latest.Id,
                                    IsCompleted = latest.IsCompleted,
                                    ScorePercent = latest.ScorePercent,
                                    StartedAt = latest.StartedAt,
                                    SubmittedAt = latest.SubmittedAt,
                                },
                        };
                    })
                    .ToList();

                return ApiResponse<List<PracticeExerciseSummaryResponse>>.Success(response);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogError(exception,
                    "Không thể tải Practice Exercise cho LanguageSkill {LanguageSkillId} và CertificateLevel {CertificateLevelId}.",
                    languageSkillId,
                    certificateLevelId);
                return ApiResponse<List<PracticeExerciseSummaryResponse>>.Fail(
                    "Không thể tải bài luyện tập theo kỹ năng.",
                    HttpStatusCode.InternalServerError);
            }
        }

        public async Task<ApiResponse<List<PracticeExerciseSummaryResponse>>> GetSelfPracticeCatalogAsync(
            int? certificateLevelId,
            int userId,
            CancellationToken cancellationToken)
        {
            try
            {
                var exercises = (await unitOfWork.PracticeExercises.FindAsync(
                    exercise => !exercise.IsDeleted
                                && exercise.Scope == PracticeExerciseScopes.SelfPractice
                                && (!certificateLevelId.HasValue
                                    || !exercise.CertificateLevelId.HasValue
                                    || exercise.CertificateLevelId == certificateLevelId.Value),
                    cancellationToken)).ToList();

                if (exercises.Count == 0)
                    return ApiResponse<List<PracticeExerciseSummaryResponse>>.Success(new());

                var exerciseIds = exercises.Select(exercise => exercise.Id).ToList();
                var questions = await unitOfWork.PracticeQuestions.FindAsync(
                    question => exerciseIds.Contains(question.PracticeExerciseId) && !question.IsDeleted,
                    cancellationToken);
                var questionCounts = questions
                    .GroupBy(question => question.PracticeExerciseId)
                    .ToDictionary(group => group.Key, group => group.Count());

                var skills = await unitOfWork.LanguageSkills.GetAllAsync(cancellationToken);
                var skillNameById = skills
                    .Where(skill => !skill.IsDeleted)
                    .ToDictionary(skill => skill.Id, skill => skill.Name);

                var levels = await unitOfWork.CertificateLevels.GetAllAsync(cancellationToken);
                var levelCodeById = levels
                    .Where(level => !level.IsDeleted)
                    .ToDictionary(level => level.Id, level => level.Code);

                var attempts = await unitOfWork.PracticeExerciseAttempts.FindAsync(
                    attempt => attempt.UserId == userId
                               && attempt.HomeworkAssignmentId == null
                               && !attempt.IsDeleted
                               && exerciseIds.Contains(attempt.PracticeExerciseId),
                    cancellationToken);
                var attemptsByExercise = attempts
                    .GroupBy(attempt => attempt.PracticeExerciseId)
                    .ToDictionary(group => group.Key, group => group.ToList());

                var response = exercises
                    .Where(exercise => questionCounts.ContainsKey(exercise.Id))
                    .OrderByDescending(exercise => exercise.CreatedDate)
                    .ThenByDescending(exercise => exercise.Id)
                    .Select(exercise =>
                    {
                        attemptsByExercise.TryGetValue(exercise.Id, out var exerciseAttempts);
                        var orderedAttempts = (exerciseAttempts ?? [])
                            .OrderBy(attempt => attempt.StartedAt)
                            .ThenBy(attempt => attempt.Id)
                            .Select((attempt, index) => new PracticeLatestAttemptResponse
                            {
                                AttemptId = attempt.Id,
                                AttemptNumber = index + 1,
                                IsCompleted = attempt.IsCompleted,
                                ScorePercent = attempt.ScorePercent,
                                StartedAt = attempt.StartedAt,
                                SubmittedAt = attempt.SubmittedAt,
                            })
                            .ToList();
                        var latest = orderedAttempts.LastOrDefault();
                        var best = exerciseAttempts?
                            .Where(attempt => attempt.IsCompleted && attempt.ScorePercent.HasValue)
                            .Max(attempt => attempt.ScorePercent);
                        var levelCode = exercise.CertificateLevelId.HasValue
                            && levelCodeById.TryGetValue(exercise.CertificateLevelId.Value, out var resolvedCode)
                            ? resolvedCode
                            : null;

                        return new PracticeExerciseSummaryResponse
                        {
                            Id = exercise.Id,
                            MinimumPassingScorePercent = exercise.PassingScorePercent,
                            Passed = exerciseAttempts?.Any(attempt => attempt.IsCompleted
                                && attempt.ScorePercent.HasValue
                                && attempt.ScorePercent.Value >= exercise.PassingScorePercent) == true,
                            LessonId = exercise.LessonId ?? 0,
                            LessonTitle = string.Empty,
                            LessonStudied = true,
                            CertificateLevelId = exercise.CertificateLevelId,
                            CertificateLevelName = levelCode,
                            Scope = exercise.Scope,
                            Title = exercise.Title,
                            ImageUrl = exercise.ImageUrl,
                            Description = exercise.Description,
                            LanguageSkillId = exercise.LanguageSkillId,
                            LanguageSkillName = skillNameById.GetValueOrDefault(exercise.LanguageSkillId) ?? string.Empty,
                            SortOrder = exercise.SortOrder,
                            QuestionCount = questionCounts.GetValueOrDefault(exercise.Id),
                            BestScorePercent = best,
                            CreatedDate = exercise.CreatedDate,
                            AttemptCount = orderedAttempts.Count,
                            LatestAttempt = latest,
                            AttemptHistory = orderedAttempts,
                        };
                    })
                    .ToList();

                return ApiResponse<List<PracticeExerciseSummaryResponse>>.Success(response);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogError(
                    exception,
                    "Failed to load self-practice exercise catalog for user {UserId}, level {LevelId}.",
                    userId,
                    certificateLevelId);
                return ApiResponse<List<PracticeExerciseSummaryResponse>>.Fail(
                    "Không thể tải danh sách bài luyện tập tự ôn.",
                    HttpStatusCode.InternalServerError);
            }
        }

        public async Task<ApiResponse<StartPracticeAttemptResponse>> StartAttemptAsync(
            int practiceExerciseId,
            int userId,
            CancellationToken cancellationToken)
        {
            if (practiceExerciseId <= 0)
                return ApiResponse<StartPracticeAttemptResponse>.Fail(
                    "PracticeExerciseId phải là số nguyên dương.");

            try
            {
                var exercise = await unitOfWork.PracticeExercises.GetByIdAsync(
                    practiceExerciseId,
                    cancellationToken);
                if (exercise is null || exercise.IsDeleted)
                    return ApiResponse<StartPracticeAttemptResponse>.NotFound(
                        "Không tìm thấy bài luyện tập.");

                if (exercise.Scope is PracticeExerciseScopes.GroupQuiz or PracticeExerciseScopes.StageAssessment)
                    return ApiResponse<StartPracticeAttemptResponse>.Fail(
                        "Bài kiểm tra chặng phải được mở từ lộ trình học sau khi hoàn thành điều kiện mở khóa.",
                        HttpStatusCode.Conflict, "CHECKPOINT_LOCKED");

                if (exercise.LessonId is int linkedLessonId)
                {
                    var linkedLesson = await unitOfWork.Lessons.GetByIdAsync(linkedLessonId, cancellationToken);
                    if (linkedLesson is null || linkedLesson.IsDeleted || linkedLesson.Status != ContentStatus.Published)
                        return ApiResponse<StartPracticeAttemptResponse>.NotFound("Không tìm thấy bài học.");
                    if (!await LessonPracticeProgress.HasStudiedAsync(unitOfWork, userId, linkedLessonId, cancellationToken))
                        return ApiResponse<StartPracticeAttemptResponse>.Fail(
                            "Hãy đánh dấu đã học xong bài trước khi làm bài luyện tập.",
                            HttpStatusCode.Conflict, "LESSON_STUDY_REQUIRED");
                }

                var questions = await unitOfWork.PracticeQuestions.FindAsync(
                    question => question.PracticeExerciseId == practiceExerciseId && !question.IsDeleted,
                    cancellationToken);
                if (questions.Count == 0)
                    return ApiResponse<StartPracticeAttemptResponse>.Fail(
                        "Bài luyện tập chưa có câu hỏi.");

                var questionIds = questions.Select(question => question.Id).ToList();
                var options = await unitOfWork.PracticeQuestionOptions.FindAsync(
                    option => questionIds.Contains(option.PracticeQuestionId) && !option.IsDeleted,
                    cancellationToken);

                // Nếu learner đang có lượt làm bài chưa hoàn thành thì tiếp tục lượt đó, không tạo lượt mới.
                var openAttempts = await unitOfWork.PracticeExerciseAttempts.FindAsync(
                    attempt => attempt.UserId == userId
                               && attempt.HomeworkAssignmentId == null
                               && attempt.PracticeExerciseId == practiceExerciseId
                               && !attempt.IsCompleted
                               && !attempt.IsDeleted,
                    cancellationToken);

                var attempt = openAttempts
                    .OrderByDescending(item => item.StartedAt)
                    .FirstOrDefault();
                var resumed = attempt is not null;

                if (attempt is null)
                {
                    var now = DateTime.UtcNow;
                    attempt = new PracticeExerciseAttempt
                    {
                        UserId = userId,
                        PracticeExerciseId = practiceExerciseId,
                        StartedAt = now,
                        IsCompleted = false,
                        CreatedDate = now,
                        IsDeleted = false,
                    };

                    await unitOfWork.PracticeExerciseAttempts.AddAsync(attempt, cancellationToken);
                    await unitOfWork.SaveChangesAsync(cancellationToken);
                }

                var savedAnswers = await unitOfWork.LearnerPracticeAnswers.FindAsync(
                    answer => answer.PracticeExerciseAttemptId == attempt.Id && !answer.IsDeleted,
                    cancellationToken);

                var optionsByQuestion = options
                    .GroupBy(option => option.PracticeQuestionId)
                    .ToDictionary(group => group.Key, group => group.OrderBy(option => option.SortOrder).ToList());

                var response = new StartPracticeAttemptResponse
                {
                    AttemptId = attempt.Id,
                    PracticeExerciseId = exercise.Id,
                    Title = exercise.Title,
                    ImageUrl = exercise.ImageUrl,
                    StartedAt = attempt.StartedAt,
                    Resumed = resumed,
                    Questions = questions
                        .OrderBy(question => question.SortOrder)
                        .Select(question => new PracticeQuestionResponse
                        {
                            Id = question.Id,
                            QuestionText = question.QuestionText,
                            ImageUrl = question.ImageUrl,
                            SortOrder = question.SortOrder,
                            Options = optionsByQuestion.TryGetValue(question.Id, out var questionOptions)
                                ? questionOptions.Select(option => new PracticeOptionResponse
                                {
                                    Id = option.Id,
                                    OptionText = option.OptionText,
                                    ImageUrl = option.ImageUrl,
                                    SortOrder = option.SortOrder,
                                }).ToList()
                                : new List<PracticeOptionResponse>(),
                        })
                        .ToList(),
                    SavedAnswers = savedAnswers
                        .Select(answer => new PracticeSavedAnswerResponse
                        {
                            QuestionId = answer.PracticeQuestionId,
                            SelectedOptionId = answer.SelectedOptionId,
                            TextAnswer = answer.TextAnswer,
                        })
                        .ToList(),
                };

                return resumed
                    ? ApiResponse<StartPracticeAttemptResponse>.Success(response)
                    : ApiResponse<StartPracticeAttemptResponse>.Created(response);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Không thể bắt đầu lượt làm bài luyện tập {PracticeExerciseId}.", practiceExerciseId);
                return ApiResponse<StartPracticeAttemptResponse>.Fail(
                    "Không thể bắt đầu lượt làm bài luyện tập.",
                    HttpStatusCode.InternalServerError);
            }
        }

        public async Task<ApiResponse<SubmitPracticeAttemptResponse>> SubmitAttemptAsync(
            int attemptId,
            int userId,
            SubmitPracticeAttemptRequest request,
            CancellationToken cancellationToken)
        {
            var validationError = Validate(attemptId, request);
            if (validationError is not null)
                return ApiResponse<SubmitPracticeAttemptResponse>.Fail(validationError);

            try
            {
                var attempt = await unitOfWork.PracticeExerciseAttempts.GetByIdAsync(
                    attemptId,
                    cancellationToken);
                if (attempt is null || attempt.IsDeleted || attempt.HomeworkAssignmentId != null)
                    return ApiResponse<SubmitPracticeAttemptResponse>.NotFound(
                        "Không tìm thấy lượt làm bài.");

                if (attempt.UserId != userId)
                    return ApiResponse<SubmitPracticeAttemptResponse>.Fail(
                        "Bạn không có quyền nộp lượt làm bài này.",
                        HttpStatusCode.Forbidden);

                if (attempt.IsCompleted)
                    return ApiResponse<SubmitPracticeAttemptResponse>.Fail(
                        "Lượt làm bài đã được nộp trước đó.",
                        HttpStatusCode.Conflict);

                var exercise = await unitOfWork.PracticeExercises.GetByIdAsync(
                    attempt.PracticeExerciseId,
                    cancellationToken);
                if (exercise is null || exercise.IsDeleted)
                    return ApiResponse<SubmitPracticeAttemptResponse>.NotFound(
                        "Không tìm thấy bài luyện tập.");
                if (exercise.Scope is PracticeExerciseScopes.GroupQuiz or PracticeExerciseScopes.StageAssessment)
                    return ApiResponse<SubmitPracticeAttemptResponse>.Fail(
                        "Bài kiểm tra chặng phải được nộp qua đúng luồng kiểm tra chặng.",
                        HttpStatusCode.Conflict, "CHECKPOINT_LOCKED");

                var questions = (await unitOfWork.PracticeQuestions.FindAsync(
                        question => question.PracticeExerciseId == attempt.PracticeExerciseId && !question.IsDeleted,
                        cancellationToken))
                    .OrderBy(question => question.SortOrder)
                    .ToList();

                var questionIds = questions.Select(question => question.Id).ToList();
                var optionsByQuestion = (await unitOfWork.PracticeQuestionOptions.FindAsync(
                        option => questionIds.Contains(option.PracticeQuestionId) && !option.IsDeleted,
                        cancellationToken))
                    .GroupBy(option => option.PracticeQuestionId)
                    .ToDictionary(group => group.Key, group => group.ToList());

                // Mọi câu trả lời phải thuộc bài này và option phải thuộc đúng câu hỏi.
                foreach (var answer in request.Answers)
                {
                    if (!questionIds.Contains(answer.QuestionId))
                        return ApiResponse<SubmitPracticeAttemptResponse>.Fail(
                            $"Câu hỏi {answer.QuestionId} không thuộc bài luyện tập này.");

                    if (answer.SelectedOptionId is int selectedOptionId
                        && !(optionsByQuestion.TryGetValue(answer.QuestionId, out var validOptions)
                             && validOptions.Any(option => option.Id == selectedOptionId)))
                        return ApiResponse<SubmitPracticeAttemptResponse>.Fail(
                            $"Đáp án {selectedOptionId} không thuộc câu hỏi {answer.QuestionId}.");
                }

                // Câu có option đúng → chấm tự động.
                // Câu không có option đúng (tự luận) → IsCorrect = null và không tính vào điểm.
                var submitted = request.Answers.ToDictionary(answer => answer.QuestionId);
                var now = DateTime.UtcNow;
                var newAnswers = new List<LearnerPracticeAnswer>();
                var gradedCount = 0;
                var correctCount = 0;

                foreach (var question in questions)
                {
                    submitted.TryGetValue(question.Id, out var answer);
                    optionsByQuestion.TryGetValue(question.Id, out var questionOptions);
                    var correctOptionId = questionOptions?.FirstOrDefault(option => option.IsCorrect)?.Id;

                    bool? isCorrect = null;
                    if (correctOptionId.HasValue)
                    {
                        gradedCount++;
                        isCorrect = answer?.SelectedOptionId == correctOptionId;
                        if (isCorrect == true)
                            correctCount++;
                    }

                    var textAnswer = NormalizeOptional(answer?.TextAnswer);
                    newAnswers.Add(new LearnerPracticeAnswer
                    {
                        PracticeExerciseAttemptId = attempt.Id,
                        PracticeQuestionId = question.Id,
                        SelectedOptionId = answer?.SelectedOptionId,
                        TextAnswer = textAnswer,
                        IsCorrect = isCorrect,
                        CreatedDate = now,
                        IsDeleted = false,
                    });
                }

                var scorePercent = gradedCount == 0
                    ? 0
                    : Math.Round(correctCount * 100.0 / gradedCount, 2);

                // Bỏ đáp án nháp cũ (nếu có) rồi lưu bộ đáp án cuối cùng.
                var oldAnswers = await unitOfWork.LearnerPracticeAnswers.FindAsync(
                    answer => answer.PracticeExerciseAttemptId == attempt.Id && !answer.IsDeleted,
                    cancellationToken);
                if (oldAnswers.Count > 0)
                    unitOfWork.LearnerPracticeAnswers.RemoveRange(oldAnswers);

                await unitOfWork.LearnerPracticeAnswers.AddRangeAsync(newAnswers, cancellationToken);

                attempt.ScorePercent = scorePercent;
                attempt.IsCompleted = true;
                attempt.SubmittedAt = now;
                attempt.ModifiedDate = now;
                unitOfWork.PracticeExerciseAttempts.Update(attempt);

                // Một lần SaveChanges duy nhất để đáp án và lượt làm bài được lưu cùng lúc.
                await unitOfWork.SaveChangesAsync(cancellationToken);

                var passingThreshold = exercise.PassingScorePercent > 0 ? exercise.PassingScorePercent : 70;
                var passed = gradedCount > 0 && scorePercent >= passingThreshold;
                var wrongCount = Math.Max(0, gradedCount - correctCount);
                var skill = await unitOfWork.LanguageSkills.GetByIdAsync(exercise.LanguageSkillId, cancellationToken);
                var skillLabel = skill?.Name ?? "Luyện tập";
                var (band, label, summary, recommendations) = BuildPracticeEvaluation(
                    scorePercent,
                    passingThreshold,
                    correctCount,
                    wrongCount,
                    gradedCount,
                    skillLabel,
                    exercise.Title);

                var questionById = questions.ToDictionary(question => question.Id);
                var questionNumberById = questions
                    .Select((question, index) => (question.Id, Number: index + 1))
                    .ToDictionary(pair => pair.Id, pair => pair.Number);

                // Trích xuất chữ Kanji trọng tâm theo từng câu để tra bài học liên quan (LessonKanjis).
                var focusKanjisByQuestionId = new Dictionary<int, List<string>>();
                var allFocusKanjiChars = new HashSet<string>(StringComparer.Ordinal);
                foreach (var answer in newAnswers)
                {
                    optionsByQuestion.TryGetValue(answer.PracticeQuestionId, out var qOptions);
                    var correctOption = qOptions?.FirstOrDefault(option => option.IsCorrect);
                    questionById.TryGetValue(answer.PracticeQuestionId, out var question);
                    var extracted = ExtractFocusKanjiCharacters(
                        question?.QuestionText,
                        correctOption?.OptionText,
                        question?.Explanation);
                    if (extracted.Count > 0)
                    {
                        focusKanjisByQuestionId[answer.PracticeQuestionId] = extracted;
                        foreach (var ch in extracted)
                            allFocusKanjiChars.Add(ch);
                    }
                }

                var kanjiRefByChar = await ResolveKanjiLessonLookupAsync(allFocusKanjiChars, cancellationToken);

                var wrongLessonAccum = new Dictionary<int, (PracticeLessonLinkResponse Lesson, HashSet<string> Kanjis, SortedSet<int> Numbers)>();
                var correctLessonAccum = new Dictionary<int, (PracticeLessonLinkResponse Lesson, HashSet<string> Kanjis, SortedSet<int> Numbers)>();
                var wrongUnlinkedKanjis = new List<string>();
                var wrongUnlinkedSet = new HashSet<string>(StringComparer.Ordinal);
                var correctUnlinkedKanjis = new List<string>();
                var correctUnlinkedSet = new HashSet<string>(StringComparer.Ordinal);

                var resultItems = newAnswers.Select(answer =>
                {
                    optionsByQuestion.TryGetValue(answer.PracticeQuestionId, out var qOptions);
                    var correctOption = qOptions?.FirstOrDefault(option => option.IsCorrect);
                    var selectedOption = answer.SelectedOptionId.HasValue
                        ? qOptions?.FirstOrDefault(option => option.Id == answer.SelectedOptionId.Value)
                        : null;
                    questionById.TryGetValue(answer.PracticeQuestionId, out var question);
                    var qNumber = questionNumberById.GetValueOrDefault(answer.PracticeQuestionId);

                    var relatedKanjis = new List<PracticeQuestionKanjiRef>();
                    if (focusKanjisByQuestionId.TryGetValue(answer.PracticeQuestionId, out var chars))
                    {
                        foreach (var ch in chars)
                        {
                            var kanjiRef = kanjiRefByChar.TryGetValue(ch, out var resolved)
                                ? resolved
                                : new PracticeQuestionKanjiRef { Character = ch };
                            relatedKanjis.Add(kanjiRef);

                            if (answer.IsCorrect == false)
                            {
                                if (kanjiRef.Lessons.Count > 0)
                                {
                                    foreach (var lesson in kanjiRef.Lessons)
                                    {
                                        if (!wrongLessonAccum.TryGetValue(lesson.LessonId, out var entry))
                                        {
                                            entry = (lesson, new HashSet<string>(StringComparer.Ordinal), new SortedSet<int>());
                                            wrongLessonAccum[lesson.LessonId] = entry;
                                        }
                                        entry.Kanjis.Add(ch);
                                        if (qNumber > 0) entry.Numbers.Add(qNumber);
                                    }
                                }
                                else if (wrongUnlinkedSet.Add(ch))
                                {
                                    wrongUnlinkedKanjis.Add(ch);
                                }
                            }
                            else if (answer.IsCorrect == true)
                            {
                                if (kanjiRef.Lessons.Count > 0)
                                {
                                    foreach (var lesson in kanjiRef.Lessons)
                                    {
                                        if (!correctLessonAccum.TryGetValue(lesson.LessonId, out var entry))
                                        {
                                            entry = (lesson, new HashSet<string>(StringComparer.Ordinal), new SortedSet<int>());
                                            correctLessonAccum[lesson.LessonId] = entry;
                                        }
                                        entry.Kanjis.Add(ch);
                                        if (qNumber > 0) entry.Numbers.Add(qNumber);
                                    }
                                }
                                else if (correctUnlinkedSet.Add(ch))
                                {
                                    correctUnlinkedKanjis.Add(ch);
                                }
                            }
                        }
                    }

                    return new PracticeQuestionResultResponse
                    {
                        QuestionId = answer.PracticeQuestionId,
                        QuestionNumber = qNumber,
                        QuestionText = question?.QuestionText ?? string.Empty,
                        SelectedOptionId = answer.SelectedOptionId,
                        SelectedOptionText = selectedOption?.OptionText,
                        TextAnswer = answer.TextAnswer,
                        IsCorrect = answer.IsCorrect,
                        CorrectOptionId = correctOption?.Id,
                        CorrectOptionText = correctOption?.OptionText,
                        Explanation = question?.Explanation,
                        RelatedKanjis = relatedKanjis,
                    };
                }).ToList();

                var wrongKanjiLessons = wrongLessonAccum.Values
                    .OrderByDescending(entry => entry.Kanjis.Count)
                    .ThenBy(entry => entry.Lesson.LessonId)
                    .Select(entry => new PracticeRecommendedLessonResponse
                    {
                        LessonId = entry.Lesson.LessonId,
                        LessonTitle = entry.Lesson.LessonTitle,
                        LevelCode = entry.Lesson.LevelCode,
                        MatchedKanjis = entry.Kanjis.ToList(),
                        QuestionNumbers = entry.Numbers.ToList(),
                    })
                    .ToList();

                var correctKanjiLessons = correctLessonAccum.Values
                    .OrderByDescending(entry => entry.Kanjis.Count)
                    .ThenBy(entry => entry.Lesson.LessonId)
                    .Select(entry => new PracticeRecommendedLessonResponse
                    {
                        LessonId = entry.Lesson.LessonId,
                        LessonTitle = entry.Lesson.LessonTitle,
                        LevelCode = entry.Lesson.LevelCode,
                        MatchedKanjis = entry.Kanjis.ToList(),
                        QuestionNumbers = entry.Numbers.ToList(),
                    })
                    .ToList();

                return ApiResponse<SubmitPracticeAttemptResponse>.Success(new SubmitPracticeAttemptResponse
                {
                    AttemptId = attempt.Id,
                    PracticeExerciseId = exercise.Id,
                    ExerciseTitle = exercise.Title,
                    ScorePercent = scorePercent,
                    MinimumPassingScorePercent = passingThreshold,
                    Passed = passed,
                    CorrectCount = correctCount,
                    WrongCount = wrongCount,
                    GradedQuestions = gradedCount,
                    TotalQuestions = questions.Count,
                    SubmittedAt = now,
                    PerformanceBand = band,
                    PerformanceLabel = label,
                    EvaluationSummary = summary,
                    StudyRecommendations = recommendations,
                    WrongKanjiLessons = wrongKanjiLessons,
                    CorrectKanjiLessons = correctKanjiLessons,
                    WrongUnlinkedKanjis = wrongUnlinkedKanjis,
                    CorrectUnlinkedKanjis = correctUnlinkedKanjis,
                    Results = resultItems,
                });
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Không thể nộp lượt làm bài luyện tập {AttemptId}.", attemptId);
                return ApiResponse<SubmitPracticeAttemptResponse>.Fail(
                    "Không thể nộp bài luyện tập.",
                    HttpStatusCode.InternalServerError);
            }
        }

        public async Task<ApiResponse<SubmitPracticeAttemptResponse>> GetAttemptResultAsync(
            int attemptId,
            int userId,
            CancellationToken cancellationToken)
        {
            if (attemptId <= 0)
                return ApiResponse<SubmitPracticeAttemptResponse>.Fail("AttemptId phải là số nguyên dương.");

            try
            {
                var attempt = await unitOfWork.PracticeExerciseAttempts.GetByIdAsync(attemptId, cancellationToken);
                if (attempt is null || attempt.IsDeleted || attempt.HomeworkAssignmentId != null)
                    return ApiResponse<SubmitPracticeAttemptResponse>.NotFound("Không tìm thấy lượt làm bài.");

                if (attempt.UserId != userId)
                    return ApiResponse<SubmitPracticeAttemptResponse>.Fail(
                        "Bạn không có quyền xem kết quả lượt làm bài này.",
                        HttpStatusCode.Forbidden);

                if (!attempt.IsCompleted)
                    return ApiResponse<SubmitPracticeAttemptResponse>.Fail(
                        "Lượt làm bài chưa được nộp.",
                        HttpStatusCode.Conflict);

                var exercise = await unitOfWork.PracticeExercises.GetByIdAsync(attempt.PracticeExerciseId, cancellationToken);
                if (exercise is null || exercise.IsDeleted)
                    return ApiResponse<SubmitPracticeAttemptResponse>.NotFound("Không tìm thấy bài luyện tập.");

                var questions = (await unitOfWork.PracticeQuestions.FindAsync(
                        question => question.PracticeExerciseId == attempt.PracticeExerciseId && !question.IsDeleted,
                        cancellationToken))
                    .OrderBy(question => question.SortOrder)
                    .ToList();

                var questionIds = questions.Select(question => question.Id).ToList();
                var optionsByQuestion = (await unitOfWork.PracticeQuestionOptions.FindAsync(
                        option => questionIds.Contains(option.PracticeQuestionId) && !option.IsDeleted,
                        cancellationToken))
                    .GroupBy(option => option.PracticeQuestionId)
                    .ToDictionary(group => group.Key, group => group.ToList());

                var savedAnswers = (await unitOfWork.LearnerPracticeAnswers.FindAsync(
                        answer => answer.PracticeExerciseAttemptId == attempt.Id && !answer.IsDeleted,
                        cancellationToken))
                    .ToDictionary(answer => answer.PracticeQuestionId);

                var gradedCount = 0;
                var correctCount = 0;
                var focusKanjisByQuestionId = new Dictionary<int, List<string>>();
                var allFocusKanjiChars = new HashSet<string>(StringComparer.Ordinal);
                var evaluatedRows = new List<(PracticeQuestion Question, int Number, LearnerPracticeAnswer? Answer, PracticeQuestionOption? CorrectOption, PracticeQuestionOption? SelectedOption, bool? IsCorrect)>();

                for (var idx = 0; idx < questions.Count; idx++)
                {
                    var question = questions[idx];
                    savedAnswers.TryGetValue(question.Id, out var answer);
                    optionsByQuestion.TryGetValue(question.Id, out var qOptions);
                    var correctOption = qOptions?.FirstOrDefault(option => option.IsCorrect);
                    var selectedOption = answer?.SelectedOptionId is int selectedId
                        ? qOptions?.FirstOrDefault(option => option.Id == selectedId)
                        : null;

                    bool? isCorrect = answer?.IsCorrect;
                    if (correctOption is not null)
                    {
                        gradedCount++;
                        isCorrect ??= answer?.SelectedOptionId == correctOption.Id;
                        if (isCorrect == true)
                            correctCount++;
                    }

                    var extracted = ExtractFocusKanjiCharacters(
                        question.QuestionText,
                        correctOption?.OptionText,
                        question.Explanation);
                    if (extracted.Count > 0)
                    {
                        focusKanjisByQuestionId[question.Id] = extracted;
                        foreach (var ch in extracted)
                            allFocusKanjiChars.Add(ch);
                    }

                    evaluatedRows.Add((question, idx + 1, answer, correctOption, selectedOption, isCorrect));
                }

                var scorePercent = attempt.ScorePercent
                    ?? (gradedCount == 0 ? 0 : Math.Round(correctCount * 100.0 / gradedCount, 2));
                var passingThreshold = exercise.PassingScorePercent > 0 ? exercise.PassingScorePercent : 70;
                var passed = gradedCount > 0 && scorePercent >= passingThreshold;
                var wrongCount = Math.Max(0, gradedCount - correctCount);
                var skill = await unitOfWork.LanguageSkills.GetByIdAsync(exercise.LanguageSkillId, cancellationToken);
                var skillLabel = skill?.Name ?? "Luyện tập";
                var (band, label, summary, recommendations) = BuildPracticeEvaluation(
                    scorePercent,
                    passingThreshold,
                    correctCount,
                    wrongCount,
                    gradedCount,
                    skillLabel,
                    exercise.Title);

                var kanjiRefByChar = await ResolveKanjiLessonLookupAsync(allFocusKanjiChars, cancellationToken);
                var wrongLessonAccum = new Dictionary<int, (PracticeLessonLinkResponse Lesson, HashSet<string> Kanjis, SortedSet<int> Numbers)>();
                var correctLessonAccum = new Dictionary<int, (PracticeLessonLinkResponse Lesson, HashSet<string> Kanjis, SortedSet<int> Numbers)>();
                var wrongUnlinkedKanjis = new List<string>();
                var wrongUnlinkedSet = new HashSet<string>(StringComparer.Ordinal);
                var correctUnlinkedKanjis = new List<string>();
                var correctUnlinkedSet = new HashSet<string>(StringComparer.Ordinal);

                var resultItems = evaluatedRows.Select(row =>
                {
                    var relatedKanjis = new List<PracticeQuestionKanjiRef>();
                    if (focusKanjisByQuestionId.TryGetValue(row.Question.Id, out var chars))
                    {
                        foreach (var ch in chars)
                        {
                            var kanjiRef = kanjiRefByChar.TryGetValue(ch, out var resolved)
                                ? resolved
                                : new PracticeQuestionKanjiRef { Character = ch };
                            relatedKanjis.Add(kanjiRef);

                            if (row.IsCorrect == false)
                            {
                                if (kanjiRef.Lessons.Count > 0)
                                {
                                    foreach (var lesson in kanjiRef.Lessons)
                                    {
                                        if (!wrongLessonAccum.TryGetValue(lesson.LessonId, out var entry))
                                        {
                                            entry = (lesson, new HashSet<string>(StringComparer.Ordinal), new SortedSet<int>());
                                            wrongLessonAccum[lesson.LessonId] = entry;
                                        }
                                        entry.Kanjis.Add(ch);
                                        entry.Numbers.Add(row.Number);
                                    }
                                }
                                else if (wrongUnlinkedSet.Add(ch))
                                {
                                    wrongUnlinkedKanjis.Add(ch);
                                }
                            }
                            else if (row.IsCorrect == true)
                            {
                                if (kanjiRef.Lessons.Count > 0)
                                {
                                    foreach (var lesson in kanjiRef.Lessons)
                                    {
                                        if (!correctLessonAccum.TryGetValue(lesson.LessonId, out var entry))
                                        {
                                            entry = (lesson, new HashSet<string>(StringComparer.Ordinal), new SortedSet<int>());
                                            correctLessonAccum[lesson.LessonId] = entry;
                                        }
                                        entry.Kanjis.Add(ch);
                                        entry.Numbers.Add(row.Number);
                                    }
                                }
                                else if (correctUnlinkedSet.Add(ch))
                                {
                                    correctUnlinkedKanjis.Add(ch);
                                }
                            }
                        }
                    }

                    return new PracticeQuestionResultResponse
                    {
                        QuestionId = row.Question.Id,
                        QuestionNumber = row.Number,
                        QuestionText = row.Question.QuestionText,
                        SelectedOptionId = row.Answer?.SelectedOptionId,
                        SelectedOptionText = row.SelectedOption?.OptionText,
                        TextAnswer = row.Answer?.TextAnswer,
                        IsCorrect = row.IsCorrect,
                        CorrectOptionId = row.CorrectOption?.Id,
                        CorrectOptionText = row.CorrectOption?.OptionText,
                        Explanation = row.Question.Explanation,
                        RelatedKanjis = relatedKanjis,
                    };
                }).ToList();

                var wrongKanjiLessons = wrongLessonAccum.Values
                    .OrderByDescending(entry => entry.Kanjis.Count)
                    .ThenBy(entry => entry.Lesson.LessonId)
                    .Select(entry => new PracticeRecommendedLessonResponse
                    {
                        LessonId = entry.Lesson.LessonId,
                        LessonTitle = entry.Lesson.LessonTitle,
                        LevelCode = entry.Lesson.LevelCode,
                        MatchedKanjis = entry.Kanjis.ToList(),
                        QuestionNumbers = entry.Numbers.ToList(),
                    })
                    .ToList();

                var correctKanjiLessons = correctLessonAccum.Values
                    .OrderByDescending(entry => entry.Kanjis.Count)
                    .ThenBy(entry => entry.Lesson.LessonId)
                    .Select(entry => new PracticeRecommendedLessonResponse
                    {
                        LessonId = entry.Lesson.LessonId,
                        LessonTitle = entry.Lesson.LessonTitle,
                        LevelCode = entry.Lesson.LevelCode,
                        MatchedKanjis = entry.Kanjis.ToList(),
                        QuestionNumbers = entry.Numbers.ToList(),
                    })
                    .ToList();

                return ApiResponse<SubmitPracticeAttemptResponse>.Success(new SubmitPracticeAttemptResponse
                {
                    AttemptId = attempt.Id,
                    PracticeExerciseId = exercise.Id,
                    ExerciseTitle = exercise.Title,
                    ScorePercent = scorePercent,
                    MinimumPassingScorePercent = passingThreshold,
                    Passed = passed,
                    CorrectCount = correctCount,
                    WrongCount = wrongCount,
                    GradedQuestions = gradedCount,
                    TotalQuestions = questions.Count,
                    SubmittedAt = attempt.SubmittedAt ?? attempt.ModifiedDate ?? attempt.StartedAt,
                    PerformanceBand = band,
                    PerformanceLabel = label,
                    EvaluationSummary = summary,
                    StudyRecommendations = recommendations,
                    WrongKanjiLessons = wrongKanjiLessons,
                    CorrectKanjiLessons = correctKanjiLessons,
                    WrongUnlinkedKanjis = wrongUnlinkedKanjis,
                    CorrectUnlinkedKanjis = correctUnlinkedKanjis,
                    Results = resultItems,
                });
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Không thể tải kết quả lượt làm bài luyện tập {AttemptId}.", attemptId);
                return ApiResponse<SubmitPracticeAttemptResponse>.Fail(
                    "Không thể tải kết quả bài luyện tập.",
                    HttpStatusCode.InternalServerError);
            }
        }

        private async Task<Dictionary<string, PracticeQuestionKanjiRef>> ResolveKanjiLessonLookupAsync(
            HashSet<string> characters,
            CancellationToken cancellationToken)
        {
            var result = new Dictionary<string, PracticeQuestionKanjiRef>(StringComparer.Ordinal);
            if (characters.Count == 0
                || unitOfWork.Kanjis is null
                || unitOfWork.LessonKanjis is null
                || unitOfWork.Lessons is null)
            {
                return result;
            }

            var charList = characters.ToList();
            var matchedKanjis = (await unitOfWork.Kanjis.FindAsync(
                kanji => !kanji.IsDeleted && charList.Contains(kanji.Character),
                cancellationToken)).ToList();
            if (matchedKanjis.Count == 0)
                return result;

            var kanjiIds = matchedKanjis.Select(k => k.Id).Distinct().ToList();
            var lessonKanjis = (await unitOfWork.LessonKanjis.FindAsync(
                lk => kanjiIds.Contains(lk.KanjiId),
                cancellationToken)).ToList();

            var lessonIds = lessonKanjis.Select(lk => lk.LessonId).Distinct().ToList();
            var visibleLessons = lessonIds.Count > 0
                ? await unitOfWork.Lessons.GetLearnerVisibleByIdsAsync(lessonIds, cancellationToken)
                : [];
            var lessonById = visibleLessons.ToDictionary(l => l.Id);

            var levelCodeById = new Dictionary<int, string>();
            if (unitOfWork.CertificateLevels is not null && visibleLessons.Count > 0)
            {
                var levels = await unitOfWork.CertificateLevels.GetAllAsync(cancellationToken);
                foreach (var level in levels)
                {
                    if (!level.IsDeleted && !string.IsNullOrWhiteSpace(level.Code))
                        levelCodeById[level.Id] = level.Code;
                }
            }

            var lessonsByKanjiId = lessonKanjis
                .Where(lk => lessonById.ContainsKey(lk.LessonId))
                .GroupBy(lk => lk.KanjiId)
                .ToDictionary(
                    group => group.Key,
                    group => group
                        .Select(lk => lessonById[lk.LessonId])
                        .DistinctBy(lesson => lesson.Id)
                        .OrderBy(lesson => lesson.CertificateLevelId)
                        .ThenBy(lesson => lesson.SortOrder)
                        .ThenBy(lesson => lesson.Id)
                        .Select(lesson => new PracticeLessonLinkResponse
                        {
                            LessonId = lesson.Id,
                            LessonTitle = lesson.Title,
                            LevelCode = lesson.CertificateLevelId is int lvlId
                                ? levelCodeById.GetValueOrDefault(lvlId)
                                : null,
                        })
                        .ToList());

            foreach (var kanjiGroup in matchedKanjis.GroupBy(k => k.Character, StringComparer.Ordinal))
            {
                var primary = kanjiGroup.First();
                var linkedLessons = kanjiGroup
                    .SelectMany(k => lessonsByKanjiId.TryGetValue(k.Id, out var list)
                        ? list
                        : Enumerable.Empty<PracticeLessonLinkResponse>())
                    .DistinctBy(link => link.LessonId)
                    .ToList();

                result[kanjiGroup.Key] = new PracticeQuestionKanjiRef
                {
                    Character = primary.Character,
                    Meaning = primary.Meaning,
                    SinoVietnamese = primary.SinoVietnamese,
                    OnYomi = primary.OnYomi,
                    KunYomi = primary.KunYomi,
                    Lessons = linkedLessons,
                };
            }

            return result;
        }

        private static List<string> ExtractFocusKanjiCharacters(
            string? questionText,
            string? correctOptionText,
            string? explanation)
        {
            var found = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            void CollectFromSpan(string? text, int maxCount)
            {
                if (string.IsNullOrEmpty(text)) return;
                foreach (var ch in text)
                {
                    if (!IsCjkIdeograph(ch)) continue;
                    var s = ch.ToString();
                    if (seen.Add(s))
                    {
                        found.Add(s);
                        if (found.Count >= maxCount) return;
                    }
                }
            }

            // 1. Ưu tiên chữ Kanji nằm trong ngoặc 「...」 hoặc 『...』 của câu hỏi (VD: 「川」, 「雨」).
            if (!string.IsNullOrEmpty(questionText))
            {
                ExtractBracketedKanjis(questionText, '「', '」', found, seen);
                ExtractBracketedKanjis(questionText, '『', '』', found, seen);
            }

            // 2. Nếu trong ngoặc chỉ có hiragana/katakana (câu hỏi chọn chữ Kanji), lấy Kanji từ đáp án đúng.
            if (found.Count == 0)
            {
                CollectFromSpan(correctOptionText, 6);
            }

            // 3. Fallback: lấy tối đa 4 chữ Kanji xuất hiện trong câu hỏi (hoặc giải thích nếu câu hỏi không có).
            if (found.Count == 0)
            {
                CollectFromSpan(questionText, 4);
            }

            if (found.Count == 0)
            {
                CollectFromSpan(explanation, 4);
            }

            return found;
        }

        private static void ExtractBracketedKanjis(
            string text,
            char openBracket,
            char closeBracket,
            List<string> found,
            HashSet<string> seen)
        {
            var index = 0;
            while (index < text.Length)
            {
                var start = text.IndexOf(openBracket, index);
                if (start < 0) break;
                var end = text.IndexOf(closeBracket, start + 1);
                if (end < 0) break;

                for (var i = start + 1; i < end; i++)
                {
                    var ch = text[i];
                    if (!IsCjkIdeograph(ch)) continue;
                    var s = ch.ToString();
                    if (seen.Add(s))
                    {
                        found.Add(s);
                    }
                }

                index = end + 1;
            }
        }

        private static bool IsCjkIdeograph(char ch)
            => (ch >= '\u4E00' && ch <= '\u9FFF') || (ch >= '\u3400' && ch <= '\u4DBF');

        private static (string Band, string Label, string Summary, List<string> Recommendations) BuildPracticeEvaluation(
            double scorePercent,
            double passingThreshold,
            int correctCount,
            int wrongCount,
            int gradedCount,
            string skillLabel,
            string exerciseTitle)
        {
            if (gradedCount == 0)
            {
                return (
                    "SUBMITTED",
                    "Đã ghi nhận bài làm",
                    $"Bài làm \"{exerciseTitle}\" đã được lưu thành công.",
                    ["Xem lại câu trả lời của bạn và đối chiếu với phần giải thích."]);
            }

            if (scorePercent >= 90)
            {
                return (
                    "EXCELLENT",
                    "Xuất sắc",
                    $"Bạn đạt {scorePercent:0.#}% ({correctCount}/{gradedCount} câu đúng), vượt xa ngưỡng đạt {passingThreshold:0.#}%. Nền tảng {skillLabel} của bạn ở bài này rất vững.",
                    [
                        wrongCount > 0
                            ? $"Xem nhanh lại {wrongCount} câu chưa đúng để đạt độ chính xác tuyệt đối."
                            : "Bạn đã trả lời đúng toàn bộ câu hỏi — có thể chuyển sang bài tập nâng cao hoặc cấp độ tiếp theo.",
                        "Duy trì ôn tập ngắn mỗi ngày trên SRS để giữ độ nhớ lâu dài."
                    ]);
            }

            if (scorePercent >= passingThreshold)
            {
                return (
                    "GOOD",
                    "Đạt yêu cầu",
                    $"Bạn đạt {scorePercent:0.#}% ({correctCount}/{gradedCount} câu đúng), đạt ngưỡng tối thiểu {passingThreshold:0.#}%. Bạn đã nắm được phần lớn kiến thức trọng tâm của bài.",
                    [
                        $"Lọc xem lại {wrongCount} câu sai bên dưới và ghi chú vào Sổ tay cá nhân.",
                        $"Làm lại bài tập thêm 1 lượt để nâng tỷ lệ chính xác {skillLabel} lên trên 90%."
                    ]);
            }

            if (scorePercent >= 40)
            {
                return (
                    "NEEDS_IMPROVEMENT",
                    "Cần củng cố thêm",
                    $"Bạn đạt {scorePercent:0.#}% ({correctCount}/{gradedCount} câu đúng), chưa đạt ngưỡng {passingThreshold:0.#}% (còn thiếu {Math.Max(0, passingThreshold - scorePercent):0.#}%). Một số kiến thức {skillLabel} vẫn còn dễ nhầm lẫn.",
                    [
                        $"Ưu tiên xem kỹ {wrongCount} câu sai ở bộ lọc \"Câu sai\" và so sánh với đáp án đúng.",
                        $"Ôn lại kiến thức {skillLabel} liên quan rồi làm lại bài này cho đến khi đạt từ {passingThreshold:0.#}% trở lên."
                    ]);
            }

            return (
                "WEAK",
                "Cần ôn lại nền tảng",
                $"Bạn đạt {scorePercent:0.#}% ({correctCount}/{gradedCount} câu đúng), còn cách khá xa ngưỡng đạt {passingThreshold:0.#}%. Bạn nên ôn lại kiến thức gốc phần {skillLabel} trước khi làm lại.",
                [
                    $"Mở tab \"Câu sai ({wrongCount})\" bên dưới để xem đáp án đúng và giải thích từng câu.",
                    $"Ôn lại phần lý thuyết / thẻ ghi nhớ {skillLabel} tương ứng trước khi thử lại bài tập này.",
                    "Chia nhỏ thành từng nhóm 10–15 câu để luyện chắc từng phần thay vì đoán nhanh."
                ]);
        }

        private static string? Validate(int attemptId, SubmitPracticeAttemptRequest? request)
        {
            if (attemptId <= 0)
                return "AttemptId phải là số nguyên dương.";
            if (request?.Answers is null)
                return "Answers là bắt buộc.";
            if (request.Answers.Any(answer => answer.QuestionId <= 0))
                return "QuestionId phải là số nguyên dương.";
            if (request.Answers.Any(answer => answer.SelectedOptionId is <= 0))
                return "SelectedOptionId phải là số nguyên dương khi được cung cấp.";
            if (request.Answers.Any(answer => answer.TextAnswer?.Trim().Length > MaxTextAnswerLength))
                return $"TextAnswer không được vượt quá {MaxTextAnswerLength} ký tự.";
            if (request.Answers.GroupBy(answer => answer.QuestionId).Any(group => group.Count() > 1))
                return "Mỗi câu hỏi chỉ được trả lời một lần.";

            return null;
        }

        private static string? NormalizeOptional(string? value)
            => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
