using RikiPath.Application.IRepositories;
using RikiPath.Domain.Entities;

namespace RikiPath.Application
{
    public interface IUnitOfWork
    {
        // 1. Users & Core Auth
        IUserAccountRepository UserAccounts { get; }
        IEmailVerificationRepository EmailVerifications { get; }
        INotificationRepository Notifications { get; }
        IUserDeviceTokenRepository UserDeviceTokens { get; }

        // 2. Master Data / CertificateTypes & LanguageSkills
        ICertificateTypeRepository CertificateTypes { get; }
        ICertificateLevelRepository CertificateLevels { get; }
        ICertificateSectionRepository CertificateSections { get; }
        IGenericRepository<CertificateGradingRubric> CertificateGradingRubrics { get; }
        IGenericRepository<CertificateGradingCriterion> CertificateGradingCriteria { get; }
        ILanguageSkillRepository LanguageSkills { get; }
        IGenericRepository<PlacementAssessmentConfig> PlacementAssessmentConfigs { get; }
        IGenericRepository<PlacementAssessmentSkillConfig> PlacementAssessmentSkillConfigs { get; }

        // 3. Lessons & Learning Progress
        ILessonRepository Lessons { get; }
        ITopicRepository Topics { get; }
        ILessonProgressRepository LessonProgresses { get; }

        // 4. Content Banks
        IKanjiRepository Kanjis { get; }
        IKanaCharacterRepository KanaCharacters { get; }
        IKanaWritingPracticeCardRepository KanaWritingPracticeCards { get; }
        IKanaWritingPracticeHistoryRepository KanaWritingPracticeHistories { get; }
        IVocabularyRepository Vocabularies { get; }
        IGrammarPatternRepository GrammarPatterns { get; }
        IContentLevelMappingRepository ContentLevelMappings { get; }
        ILessonKanjiRepository LessonKanjis { get; }
        ILessonVocabularyRepository LessonVocabularies { get; }
        ILessonGrammarRepository LessonGrammars { get; }

        // 5. Personal Vocabulary Notebook
        INotebookFolderRepository NotebookFolders { get; }
        ILearnerNoteRepository LearnerNotes { get; }
        INotebookPageRepository NotebookPages { get; }
        ILearnerNoteEntryRepository LearnerNoteEntries { get; }
        ILearnerEssayRepository LearnerEssays { get; }

        // 6. JLPT Practice Tests & Submissions
        IMockTestRepository MockTests { get; }
        IMockTestSectionRepository MockTestSections { get; }
        IMockQuestionRepository MockQuestions { get; }
        IMockQuestionOptionRepository MockQuestionOptions { get; }
        IMockTestAttemptRepository MockTestAttempts { get; }
        IMockTestAnswerRepository MockTestAnswers { get; }
        IMockTestSectionResultRepository MockTestSectionResults { get; }
        IPracticeExerciseRepository PracticeExercises { get; }
        IPracticeExerciseAttemptRepository PracticeExerciseAttempts { get; }
        IPracticeQuestionRepository PracticeQuestions { get; }
        IPracticeQuestionOptionRepository PracticeQuestionOptions { get; }
        ILearnerPracticeAnswerRepository LearnerPracticeAnswers { get; }
        IHomeworkAssignmentRepository HomeworkAssignments { get; }
        IHomeworkSubmissionRepository HomeworkSubmissions { get; }
        IPracticeSubmissionRepository PracticeSubmissions { get; }
        IGradingResultRepository GradingResults { get; }

        // 7. Spaced-Repetition Review Queue (SM-2) & Smart Learning
        IReviewCardRepository ReviewCards { get; }
        IReviewHistoryRepository ReviewHistories { get; }
        IUserSrsPreferenceRepository UserSrsPreferences { get; }
        ILearnerHighlightRepository LearnerHighlights { get; }
        ISrsCardTemplateRepository SrsCardTemplates { get; }
        ISrsReviewSessionRepository SrsReviewSessions { get; }

        // 8. Subscriptions, Monetization & AI Advisory
        ISubscriptionPlanRepository SubscriptionPlans { get; }
        IFeatureRepository Features { get; }
        IUserSubscriptionRepository UserSubscriptions { get; }
        IAiCreditTopUpRepository AiCreditTopUps { get; }
        IRecommendedLearningPathRepository RecommendedLearningPaths { get; }

        // 9. Paid Mentor 1-1 Service
        IMentorBookingRepository MentorBookings { get; }
        IMentorReviewRepository MentorReviews { get; }
        IMentorChatMessageRepository MentorChatMessages { get; }
        INoteRepository Notes { get; }
        IMentorAvailabilityRepository MentorAvailabilities { get; }
        IGenericRepository<MentorTeachingProposal> MentorTeachingProposals { get; }
        IGenericRepository<MentorTeachingProposalEvent> MentorTeachingProposalEvents { get; }
        IMentorWeeklyAvailabilityRepository MentorWeeklyAvailabilities { get; }
        IMentorProfileRepository MentorProfiles { get; }
        IMentorScheduleRepository MentorSchedules { get; }
        IMentorCreditLedgerRepository MentorCreditLedger { get; }
        IGenericRepository<MentorTeachingQualification> MentorTeachingQualifications { get; }
        IGenericRepository<MentorAttendanceRecord> MentorAttendanceRecords { get; }
        void AddMentorOutboxEvent(MentorOutboxEvent outboxEvent);

        IContentApprovalRequestRepository ContentApprovalRequests { get; }
        IGenericRepository<ContentBankItem> ContentBankItems { get; }

        IContentAiReviewRepository ContentAiReviews { get; }
        IGenericRepository<ContentPassage> ContentPassages { get; }
        // Compatibility name during the QuestionBankItem -> MockQuestion migration.
        IGenericRepository<MockQuestion> QuestionBankItems { get; }
        IStudyCourseRepository StudyCourses { get; }
        IGenericRepository<StudyCoursePlan> StudyCoursePlans { get; }
        IGenericRepository<StudyCohort> StudyCohorts { get; }
        IGenericRepository<StudyCohortPreparationMaterial> StudyCohortPreparationMaterials { get; }
        IGenericRepository<PreparationMaterialPack> PreparationMaterialPacks { get; }
        IGenericRepository<ClassQuiz> ClassQuizzes { get; }
        IGenericRepository<ClassQuizAssignment> ClassQuizAssignments { get; }
        IGenericRepository<CohortEnrollmentEntitlement> CohortEnrollmentEntitlements { get; }
        IGenericRepository<CourseScheduleRequest> CourseScheduleRequests { get; }
        IGenericRepository<CohortTransferRequest> CohortTransferRequests { get; }
        IGenericRepository<StudyCohortMentorAssignment> StudyCohortMentorAssignments { get; }
        IGenericRepository<StudyCohortMentorInvitation> StudyCohortMentorInvitations { get; }
        IGenericRepository<CohortScheduleRequest> CohortScheduleRequests { get; }
        IGenericRepository<CohortMentorReview> CohortMentorReviews { get; }
        IGenericRepository<CohortComplaint> CohortComplaints { get; }
        IGenericRepository<CohortLearningFeedback> CohortLearningFeedback { get; }
        IGenericRepository<JlptExamSchedule> JlptExamSchedules { get; }
        IGenericRepository<AdminAuditLog> AdminAuditLogs { get; }

        // Db Helpers
        Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
        void ClearTrackedEntities();
        Task ExecuteInTransactionAsync(
            Func<CancellationToken, Task> operation,
            CancellationToken cancellationToken = default);
        Task ExecuteLessonTopicApprovalAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken);
        Task ExecuteContentAuthorWriteAsync(int authorId, Func<CancellationToken, Task> operation, CancellationToken cancellationToken);
    }
}
