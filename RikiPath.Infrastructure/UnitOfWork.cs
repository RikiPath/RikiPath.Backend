using Microsoft.EntityFrameworkCore;
using RikiPath.Application;
using RikiPath.Application.IRepositories;
using RikiPath.Domain.Entities;
using RikiPath.Infrastructure.Repositories;
using System.Data;

namespace RikiPath.Infrastructure
{
    public class UnitOfWork : IUnitOfWork
    {
        private readonly AppDbContext _context;
        public IStudyCourseRepository StudyCourses { get; }
        public IGenericRepository<StudyCoursePlan> StudyCoursePlans { get; }
        public IGenericRepository<StudyCohort> StudyCohorts { get; }
        public IGenericRepository<StudyCohortPreparationMaterial> StudyCohortPreparationMaterials { get; }
        public IGenericRepository<PreparationMaterialPack> PreparationMaterialPacks { get; }
        public IGenericRepository<ClassQuiz> ClassQuizzes { get; }
        public IGenericRepository<ClassQuizAssignment> ClassQuizAssignments { get; }
        public IGenericRepository<CohortEnrollmentEntitlement> CohortEnrollmentEntitlements { get; }
        public IGenericRepository<CourseScheduleRequest> CourseScheduleRequests { get; }
        public IGenericRepository<CohortTransferRequest> CohortTransferRequests { get; }
        public IGenericRepository<StudyCohortMentorAssignment> StudyCohortMentorAssignments { get; }
        public IGenericRepository<StudyCohortMentorInvitation> StudyCohortMentorInvitations { get; }
        public IGenericRepository<CohortScheduleRequest> CohortScheduleRequests { get; }
        public IGenericRepository<CohortMentorReview> CohortMentorReviews { get; }
        public IGenericRepository<CohortComplaint> CohortComplaints { get; }
        public IGenericRepository<CohortLearningFeedback> CohortLearningFeedback { get; }
        public IGenericRepository<JlptExamSchedule> JlptExamSchedules { get; }
        public IGenericRepository<AdminAuditLog> AdminAuditLogs { get; }

        // 1. Users & Core Auth
        public IUserAccountRepository UserAccounts { get; }
        public IEmailVerificationRepository EmailVerifications { get; }
        public INotificationRepository Notifications { get; }
        public IUserDeviceTokenRepository UserDeviceTokens { get; }

        // 2. Master Data / CertificateTypes & LanguageSkills
        public ICertificateTypeRepository CertificateTypes { get; }
        public ICertificateLevelRepository CertificateLevels { get; }
        public ICertificateSectionRepository CertificateSections { get; }
        public IGenericRepository<CertificateGradingRubric> CertificateGradingRubrics { get; }
        public IGenericRepository<CertificateGradingCriterion> CertificateGradingCriteria { get; }
        public ILanguageSkillRepository LanguageSkills { get; }
        public IGenericRepository<PlacementAssessmentConfig> PlacementAssessmentConfigs { get; }
        public IGenericRepository<PlacementAssessmentSkillConfig> PlacementAssessmentSkillConfigs { get; }

        // 3. Lessons & Learning Progress
        public ILessonRepository Lessons { get; }
        public ITopicRepository Topics { get; }
        public ILessonProgressRepository LessonProgresses { get; }

        // 4. Content Banks
        public IKanjiRepository Kanjis { get; }
        public IKanaCharacterRepository KanaCharacters { get; }
        public IKanaWritingPracticeCardRepository KanaWritingPracticeCards { get; }
        public IKanaWritingPracticeHistoryRepository KanaWritingPracticeHistories { get; }
        public IVocabularyRepository Vocabularies { get; }
        public IGrammarPatternRepository GrammarPatterns { get; }
        public IContentLevelMappingRepository ContentLevelMappings { get; }
        public ILessonKanjiRepository LessonKanjis { get; }
        public ILessonVocabularyRepository LessonVocabularies { get; }
        public ILessonGrammarRepository LessonGrammars { get; }

        // 5. Personal Vocabulary Notebook
        public INotebookFolderRepository NotebookFolders { get; }
        public ILearnerNoteRepository LearnerNotes { get; }
        public INotebookPageRepository NotebookPages { get; }
        public ILearnerNoteEntryRepository LearnerNoteEntries { get; }
        public ILearnerEssayRepository LearnerEssays { get; }

        // 6. JLPT Practice Tests & Submissions
        public IMockTestRepository MockTests { get; }
        public IMockTestSectionRepository MockTestSections { get; }
        public IMockQuestionRepository MockQuestions { get; }
        public IMockQuestionOptionRepository MockQuestionOptions { get; }
        public IMockTestAttemptRepository MockTestAttempts { get; }
        public IMockTestAnswerRepository MockTestAnswers { get; }
        public IMockTestSectionResultRepository MockTestSectionResults { get; }
        public IPracticeExerciseRepository PracticeExercises { get; }
        public IPracticeExerciseAttemptRepository PracticeExerciseAttempts { get; }
        public IPracticeQuestionRepository PracticeQuestions { get; }
        public IPracticeQuestionOptionRepository PracticeQuestionOptions { get; }
        public ILearnerPracticeAnswerRepository LearnerPracticeAnswers { get; }
        public IHomeworkAssignmentRepository HomeworkAssignments { get; }
        public IHomeworkSubmissionRepository HomeworkSubmissions { get; }
        public IPracticeSubmissionRepository PracticeSubmissions { get; }
        public IGradingResultRepository GradingResults { get; }

        // 7. Spaced-Repetition Review Queue (SM-2) & Smart Learning
        public IReviewCardRepository ReviewCards { get; }
        public IReviewHistoryRepository ReviewHistories { get; }
        public IUserSrsPreferenceRepository UserSrsPreferences { get; }
        public ILearnerHighlightRepository LearnerHighlights { get; }
        public ISrsCardTemplateRepository SrsCardTemplates { get; }
        public ISrsReviewSessionRepository SrsReviewSessions { get; }

        // 8. Subscriptions, Monetization & AI Advisory
        public ISubscriptionPlanRepository SubscriptionPlans { get; }
        public IFeatureRepository Features { get; }
        public IUserSubscriptionRepository UserSubscriptions { get; }
        public IAiCreditTopUpRepository AiCreditTopUps { get; }
        public IRecommendedLearningPathRepository RecommendedLearningPaths { get; }

        // 9. Paid Mentor 1-1 Service
        public IMentorBookingRepository MentorBookings { get; }
        public IMentorReviewRepository MentorReviews { get; }
        public IMentorChatMessageRepository MentorChatMessages { get; }
        public INoteRepository Notes { get; }
        public IMentorAvailabilityRepository MentorAvailabilities { get; }
        public IGenericRepository<MentorTeachingProposal> MentorTeachingProposals { get; }
        public IGenericRepository<MentorTeachingProposalEvent> MentorTeachingProposalEvents { get; }
        public IMentorWeeklyAvailabilityRepository MentorWeeklyAvailabilities { get; }
        public IMentorProfileRepository MentorProfiles { get; }
        public IMentorScheduleRepository MentorSchedules { get; }
        public IMentorCreditLedgerRepository MentorCreditLedger { get; }
        public IGenericRepository<MentorTeachingQualification> MentorTeachingQualifications { get; }
        public IGenericRepository<MentorAttendanceRecord> MentorAttendanceRecords { get; }
        public void AddMentorOutboxEvent(MentorOutboxEvent outboxEvent) => _context.MentorOutboxEvents.Add(outboxEvent);
        public IContentApprovalRequestRepository ContentApprovalRequests { get; }
        public IGenericRepository<ContentBankItem> ContentBankItems { get; }

        public IContentAiReviewRepository ContentAiReviews { get; }
        public IGenericRepository<ContentPassage> ContentPassages { get; }
        public IGenericRepository<MockQuestion> QuestionBankItems { get; }
        public UnitOfWork(AppDbContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            ContentBankItems = new GenericRepository<ContentBankItem>(_context);
            StudyCourses = new StudyCourseRepository(_context);
            StudyCoursePlans = new GenericRepository<StudyCoursePlan>(_context);
            StudyCohorts = new GenericRepository<StudyCohort>(_context);
            StudyCohortPreparationMaterials = new GenericRepository<StudyCohortPreparationMaterial>(_context);
            PreparationMaterialPacks = new GenericRepository<PreparationMaterialPack>(_context);
            ClassQuizzes = new GenericRepository<ClassQuiz>(_context);
            ClassQuizAssignments = new GenericRepository<ClassQuizAssignment>(_context);
            CohortEnrollmentEntitlements = new GenericRepository<CohortEnrollmentEntitlement>(_context);
            CourseScheduleRequests = new GenericRepository<CourseScheduleRequest>(_context);
            CohortTransferRequests = new GenericRepository<CohortTransferRequest>(_context);
            StudyCohortMentorAssignments = new GenericRepository<StudyCohortMentorAssignment>(_context);
            StudyCohortMentorInvitations = new GenericRepository<StudyCohortMentorInvitation>(_context);
            CohortScheduleRequests = new GenericRepository<CohortScheduleRequest>(_context);
            CohortMentorReviews = new GenericRepository<CohortMentorReview>(_context);
            CohortComplaints = new GenericRepository<CohortComplaint>(_context);
            CohortLearningFeedback = new GenericRepository<CohortLearningFeedback>(_context);
            JlptExamSchedules = new GenericRepository<JlptExamSchedule>(_context);
            AdminAuditLogs = new GenericRepository<AdminAuditLog>(_context);

            // Initializing Repositories
            UserAccounts = new UserAccountRepository(_context);
            EmailVerifications = new EmailVerificationRepository(_context);
            Notifications = new NotificationRepository(_context);
            UserDeviceTokens = new UserDeviceTokenRepository(_context);

            CertificateTypes = new CertificateTypeRepository(_context);
            CertificateLevels = new CertificateLevelRepository(_context);
            CertificateSections = new CertificateSectionRepository(_context);
            CertificateGradingRubrics = new GenericRepository<CertificateGradingRubric>(_context);
            CertificateGradingCriteria = new GenericRepository<CertificateGradingCriterion>(_context);
            LanguageSkills = new LanguageSkillRepository(_context);
            PlacementAssessmentConfigs = new GenericRepository<PlacementAssessmentConfig>(_context);
            PlacementAssessmentSkillConfigs = new GenericRepository<PlacementAssessmentSkillConfig>(_context);

            Lessons = new LessonRepository(_context);
            Topics = new TopicRepository(_context);
            LessonProgresses = new LessonProgressRepository(_context);

            Kanjis = new KanjiRepository(_context);
            KanaCharacters = new KanaCharacterRepository(_context);
            KanaWritingPracticeCards = new KanaWritingPracticeCardRepository(_context);
            KanaWritingPracticeHistories = new KanaWritingPracticeHistoryRepository(_context);
            Vocabularies = new VocabularyRepository(_context);
            GrammarPatterns = new GrammarPatternRepository(_context);
            ContentLevelMappings = new ContentLevelMappingRepository(_context);
            LessonKanjis = new LessonKanjiRepository(_context);
            LessonVocabularies = new LessonVocabularyRepository(_context);
            LessonGrammars = new LessonGrammarRepository(_context);

            NotebookFolders = new NotebookFolderRepository(_context);
            LearnerNotes = new LearnerNoteRepository(_context);
            NotebookPages = new NotebookPageRepository(_context);
            LearnerNoteEntries = new LearnerNoteEntryRepository(_context);
            LearnerEssays = new LearnerEssayRepository(_context);

            MockTests = new MockTestRepository(_context);
            MockTestSections = new MockTestSectionRepository(_context);
            MockQuestions = new MockQuestionRepository(_context);
            MockQuestionOptions = new MockQuestionOptionRepository(_context);
            MockTestAttempts = new MockTestAttemptRepository(_context);
            MockTestAnswers = new MockTestAnswerRepository(_context);
            MockTestSectionResults = new MockTestSectionResultRepository(_context);
            PracticeExercises = new PracticeExerciseRepository(_context);
            PracticeExerciseAttempts = new PracticeExerciseAttemptRepository(_context);
            PracticeQuestions = new PracticeQuestionRepository(_context);
            PracticeQuestionOptions = new PracticeQuestionOptionRepository(_context);
            LearnerPracticeAnswers = new LearnerPracticeAnswerRepository(_context);
            HomeworkAssignments = new HomeworkAssignmentRepository(_context);
            HomeworkSubmissions = new HomeworkSubmissionRepository(_context);
            PracticeSubmissions = new PracticeSubmissionRepository(_context);
            GradingResults = new GradingResultRepository(_context);

            ReviewCards = new ReviewCardRepository(_context);
            ReviewHistories = new ReviewHistoryRepository(_context);
            UserSrsPreferences = new UserSrsPreferenceRepository(_context);
            LearnerHighlights = new LearnerHighlightRepository(_context);
            SrsCardTemplates = new SrsCardTemplateRepository(_context);
            SrsReviewSessions = new SrsReviewSessionRepository(_context);

            SubscriptionPlans = new SubscriptionPlanRepository(_context);
            Features = new FeatureRepository(_context);
            UserSubscriptions = new UserSubscriptionRepository(_context);
            AiCreditTopUps = new AiCreditTopUpRepository(_context);
            RecommendedLearningPaths = new RecommendedLearningPathRepository(_context);

            MentorBookings = new MentorBookingRepository(_context);
            MentorReviews = new MentorReviewRepository(_context);
            MentorChatMessages = new MentorChatMessageRepository(_context);
            Notes = new NoteRepository(_context);
            MentorAvailabilities = new MentorAvailabilityRepository(_context);
            MentorTeachingProposals = new GenericRepository<MentorTeachingProposal>(_context);
            MentorTeachingProposalEvents = new GenericRepository<MentorTeachingProposalEvent>(_context);
            MentorWeeklyAvailabilities = new MentorWeeklyAvailabilityRepository(_context);
            MentorProfiles = new MentorProfileRepository(_context);
            MentorSchedules = new MentorScheduleRepository(_context);
            MentorCreditLedger = new MentorCreditLedgerRepository(_context);
            MentorTeachingQualifications = new GenericRepository<MentorTeachingQualification>(_context);
            MentorAttendanceRecords = new GenericRepository<MentorAttendanceRecord>(_context);
            ContentApprovalRequests = new ContentApprovalRequestRepository(_context);

            ContentAiReviews = new ContentAiReviewRepository(_context);
            ContentPassages = new GenericRepository<ContentPassage>(_context);
            QuestionBankItems = new GenericRepository<MockQuestion>(_context);
        }

        public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            return await _context.SaveChangesAsync(cancellationToken);
        }

        public void ClearTrackedEntities() => _context.ChangeTracker.Clear();

        public async Task ExecuteInTransactionAsync(
            Func<CancellationToken, Task> operation,
            CancellationToken cancellationToken = default)
        {
            if (_context.Database.ProviderName == "Microsoft.EntityFrameworkCore.InMemory")
            {
                await operation(cancellationToken);
                return;
            }

            var strategy = _context.Database.CreateExecutionStrategy();
            var isRetry = false;
            await strategy.ExecuteAsync(async () =>
            {
                if (isRetry)
                    _context.ChangeTracker.Clear();
                isRetry = true;

                await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
                try
                {
                    await operation(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                }
                catch
                {
                    // Cleanup must still run when the request token has been cancelled.
                    // Keep it bounded so a broken connection cannot delay the original error indefinitely.
                    using var rollbackTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    try
                    {
                        await transaction.RollbackAsync(rollbackTimeout.Token);
                    }
                    catch
                    {
                        // Preserve the operation failure; disposing the transaction closes cleanup.
                    }
                    _context.ChangeTracker.Clear();
                    throw;
                }
            });
        }

        public Task ExecuteContentAuthorWriteAsync(int authorId, Func<CancellationToken, Task> operation, CancellationToken cancellationToken)
        {
            if (!_context.Database.IsNpgsql())
                return operation(cancellationToken);

            return ExecuteInTransactionAsync(async token =>
            {
                await UserAccounts.GetByIdForUpdateAsync(authorId, token);
                await operation(token);
            }, cancellationToken);
        }

        public Task ExecuteLessonTopicApprovalAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken)
        {
            if (!_context.Database.IsNpgsql())
                return operation(cancellationToken);

            async Task ExecuteWithTopicLockAsync(CancellationToken token)
            {
                try
                {
                    // Keep finding or creating a topic serialized until the lesson and approval are committed.
                    await _context.Database.ExecuteSqlRawAsync("""LOCK TABLE "Topics" IN SHARE ROW EXCLUSIVE MODE""", token);
                    await operation(token);
                }
                catch
                {
                    _context.ChangeTracker.Clear();
                    throw;
                }
            }

            // Review endpoints already own a transaction; reuse it to avoid nested transactions.
            return _context.Database.CurrentTransaction is not null
                ? ExecuteWithTopicLockAsync(cancellationToken)
                : ExecuteInTransactionAsync(ExecuteWithTopicLockAsync, cancellationToken);
        }
    }
}
