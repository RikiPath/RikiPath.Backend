using Microsoft.EntityFrameworkCore;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;
using RikiPath.Infrastructure.Configuration;

namespace RikiPath.Infrastructure
{
    public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
    {

        public DbSet<StudyCourse> StudyCourses { get; set; }
        public DbSet<StudyCoursePlan> StudyCoursePlans { get; set; }
        public DbSet<StudyCohort> StudyCohorts { get; set; }
        public DbSet<ClassQuiz> ClassQuizzes { get; set; }
        public DbSet<ClassQuizAssignment> ClassQuizAssignments { get; set; }
        public DbSet<CohortEnrollmentEntitlement> CohortEnrollmentEntitlements { get; set; }
        public DbSet<CourseScheduleRequest> CourseScheduleRequests { get; set; }
        public DbSet<CohortTransferRequest> CohortTransferRequests { get; set; }
        public DbSet<CohortTransferRequestEvent> CohortTransferRequestEvents { get; set; }
        public DbSet<StudyCohortMentorAssignment> StudyCohortMentorAssignments { get; set; }
        public DbSet<CohortScheduleRequest> CohortScheduleRequests { get; set; }
        public DbSet<CohortScheduleRequestEvent> CohortScheduleRequestEvents { get; set; }
        public DbSet<CohortMentorReview> CohortMentorReviews { get; set; }
        public DbSet<CohortComplaint> CohortComplaints { get; set; }
        public DbSet<CohortComplaintEvent> CohortComplaintEvents { get; set; }
        public DbSet<JlptExamSchedule> JlptExamSchedules { get; set; }

        // Users
        public DbSet<UserAccount> Users { get; set; }
        public DbSet<ContentBankItem> ContentBankItems { get; set; }
        public DbSet<LearnerFeedback> LearnerFeedbacks { get; set; }

        // Catalog / master data
        public DbSet<CertificateType> CertificateTypes { get; set; }
        public DbSet<CertificateLevel> CertificateLevels { get; set; }
        public DbSet<CertificateSection> CertificateSections { get; set; }
        public DbSet<LanguageSkill> LanguageSkills { get; set; }

        // Content
        public DbSet<Topic> Topics { get; set; }
        public DbSet<Lesson> Lessons { get; set; }
        public DbSet<LessonProgress> LessonProgresses { get; set; }

        // Banks
        public DbSet<Kanji> Kanjis { get; set; }
        public DbSet<KanaCharacter> KanaCharacters { get; set; }
        public DbSet<KanaWritingPracticeCard> KanaWritingPracticeCards { get; set; }
        public DbSet<KanaWritingPracticeHistory> KanaWritingPracticeHistories { get; set; }
        public DbSet<Vocabulary> Vocabularies { get; set; }
        public DbSet<GrammarPattern> GrammarPatterns { get; set; }
        public DbSet<ContentLevelMapping> ContentLevelMappings { get; set; }
        public DbSet<LessonKanji> LessonKanjis { get; set; }
        public DbSet<LessonVocabulary> LessonVocabularies { get; set; }
        public DbSet<LessonGrammar> LessonGrammars { get; set; }

        // Personal vocabulary notebook
        public DbSet<NotebookFolder> NotebookFolders { get; set; }
        public DbSet<LearnerNote> LearnerNotes { get; set; }
        public DbSet<NotebookPage> NotebookPages { get; set; }
        public DbSet<LearnerNoteEntry> LearnerNoteEntries { get; set; }
        public DbSet<LearnerEssay> LearnerEssays { get; set; }

        // Mock JLPT-family practice tests
        public DbSet<MockTest> MockTests { get; set; }
        public DbSet<MockTestSection> MockTestSections { get; set; }
        public DbSet<MockQuestion> MockQuestions { get; set; }
        public DbSet<MockQuestionOption> MockQuestionOptions { get; set; }
        public DbSet<MockTestAttempt> MockTestAttempts { get; set; }
        public DbSet<MockTestAnswer> MockTestAnswers { get; set; }
        public DbSet<MockTestSectionResult> MockTestSectionResults { get; set; }
        public DbSet<PracticeExercise> PracticeExercises { get; set; }
        public DbSet<PracticeExerciseAttempt> PracticeExerciseAttempts { get; set; }
        public DbSet<PracticeQuestion> PracticeQuestions { get; set; }
        public DbSet<PracticeQuestionOption> PracticeQuestionOptions { get; set; }
        public DbSet<LearnerPracticeAnswer> LearnerPracticeAnswers { get; set; }
        public DbSet<HomeworkAssignment> HomeworkAssignments { get; set; }
        public DbSet<HomeworkAssignmentLesson> HomeworkAssignmentLessons { get; set; }
        public DbSet<HomeworkSubmission> HomeworkSubmissions { get; set; }
        public DbSet<HomeworkAssignmentAttachment> HomeworkAssignmentAttachments { get; set; }
        public DbSet<HomeworkSubmissionFile> HomeworkSubmissionFiles { get; set; }

        // AI learning path & AI grading
        public DbSet<RecommendedLearningPath> RecommendedLearningPaths { get; set; }
        public DbSet<PracticeSubmission> PracticeSubmissions { get; set; }
        public DbSet<GradingResult> GradingResults { get; set; }

        // Mentor 1-1 service
        public DbSet<MentorBooking> MentorBookings { get; set; }
        public DbSet<MentorSchedule> MentorSchedules { get; set; }
        public DbSet<MentorScheduleRule> MentorScheduleRules { get; set; }
        public DbSet<MentorGroupPolicy> MentorGroupPolicies { get; set; }
        public DbSet<MentorKpiPolicy> MentorKpiPolicies { get; set; }
        public DbSet<MentorTimesheetAdjustment> MentorTimesheetAdjustments { get; set; }
        public DbSet<MentorBookingIntent> MentorBookingIntents { get; set; }
        public DbSet<MentorBookingTerms> MentorBookingTerms { get; set; }
        public DbSet<MentorBookingReservation> MentorBookingReservations { get; set; }
        public DbSet<MentorBookingDayGuard> MentorBookingDayGuards { get; set; }
        public DbSet<MentorOutboxEvent> MentorOutboxEvents { get; set; }
        public DbSet<MentorChatMessage> MentorChatMessages { get; set; }
        public DbSet<Note> Notes { get; set; }
        public DbSet<MentorAvailability> MentorAvailabilities { get; set; }
        public DbSet<MentorTeachingProposal> MentorTeachingProposals { get; set; }
        public DbSet<MentorTeachingProposalEvent> MentorTeachingProposalEvents { get; set; }
        public DbSet<MentorWeeklyAvailability> MentorWeeklyAvailabilities { get; set; }
        public DbSet<MentorProfile> MentorProfiles { get; set; }
        public DbSet<MentorCreditGrant> MentorCreditGrants { get; set; }
        public DbSet<MentorCreditEntry> MentorCreditEntries { get; set; }
        public DbSet<MentorAttendanceRecord> MentorAttendanceRecords { get; set; }
        public DbSet<MentorHourlyRate> MentorHourlyRates { get; set; }
        public DbSet<JlptLevelPayCoefficient> JlptLevelPayCoefficients { get; set; }
        public DbSet<MentorTeachingQualification> MentorTeachingQualifications { get; set; }
        public DbSet<MentorAttendanceApproval> MentorAttendanceApprovals { get; set; }
        public DbSet<MentorEarningEntry> MentorEarningEntries { get; set; }
        public DbSet<MentorPayrollPeriod> MentorPayrollPeriods { get; set; }
        public DbSet<MentorPayrollLine> MentorPayrollLines { get; set; }
        public DbSet<MentorPayrollAdjustment> MentorPayrollAdjustments { get; set; }
        public DbSet<MentorBankAccount> MentorBankAccounts { get; set; }
        public DbSet<OrganizationPayoutAccount> OrganizationPayoutAccounts { get; set; }
        public DbSet<MentorPayoutObligation> MentorPayoutObligations { get; set; }
        public DbSet<MentorPayoutAttempt> MentorPayoutAttempts { get; set; }
        public DbSet<MentorReview> MentorReviews { get; set; }
        public DbSet<MentorDispute> MentorDisputes { get; set; }
        public DbSet<MentorDisputeHistory> MentorDisputeHistories { get; set; }
        public DbSet<MentorAbuseReport> MentorAbuseReports { get; set; }

        // Subscription / payments
        public DbSet<SubscriptionPlan> SubscriptionPlans { get; set; }
        public DbSet<Feature> Features { get; set; }
        public DbSet<UserSubscription> UserSubscriptions { get; set; }
        public DbSet<AiCreditTopUp> AiCreditTopUps { get; set; }
        public DbSet<AdminAuditLog> AdminAuditLogs { get; set; }

        // Spaced-repetition review queue & smart learning
        public DbSet<ReviewCard> ReviewCards { get; set; }
        public DbSet<ReviewHistory> ReviewHistories { get; set; }
        public DbSet<UserSrsPreference> UserSrsPreferences { get; set; }
        public DbSet<LearnerHighlight> LearnerHighlights { get; set; }
        public DbSet<SrsCardTemplate> SrsCardTemplates { get; set; }
        public DbSet<SrsReviewSession> SrsReviewSessions { get; set; }

        // Notifications
        public DbSet<EmailVerification> EmailVerifications { get; set; }
        public DbSet<Notification> Notifications { get; set; }
        public DbSet<UserDeviceToken> UserDeviceTokens { get; set; }
        public DbSet<ContentApprovalRequest> ContentApprovalRequests { get; set; }

        public DbSet<ContentAiReview> ContentAiReviews { get; set; }
        public DbSet<ContentAudioTranscription> ContentAudioTranscriptions { get; set; }
        public DbSet<ContentPassage> ContentPassages { get; set; }
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.ApplyConfiguration(new MentorWeeklyAvailabilityConfig());
            modelBuilder.ApplyConfiguration(new UserConfig());
            modelBuilder.ApplyConfiguration(new ClassQuizConfig());
            modelBuilder.ApplyConfiguration(new MentorKpiPolicyConfig());
            modelBuilder.ApplyConfiguration(new MentorTimesheetAdjustmentConfig());
            modelBuilder.ApplyConfiguration(new ClassQuizAssignmentConfig());
            modelBuilder.ApplyConfiguration(new CertificateTypeConfig());
            modelBuilder.ApplyConfiguration(new CertificateLevelConfig());
            modelBuilder.ApplyConfiguration(new LanguageSkillConfig());

            modelBuilder.ApplyConfiguration(new LessonConfig());
            modelBuilder.ApplyConfiguration(new TopicConfig());
            modelBuilder.ApplyConfiguration(new HomeworkAssignmentLessonConfig());
            modelBuilder.ApplyConfiguration(new HomeworkAssignmentExerciseConfig());
            modelBuilder.ApplyConfiguration(new LessonProgressConfig());

            modelBuilder.ApplyConfiguration(new KanjiConfig());
            modelBuilder.ApplyConfiguration(new ContentApprovalRequestConfig());
            modelBuilder.ApplyConfiguration(new ContentBankItemConfig());
            modelBuilder.ApplyConfiguration(new KanaCharacterConfig());
            modelBuilder.ApplyConfiguration(new KanaWritingPracticeCardConfig());
            modelBuilder.ApplyConfiguration(new KanaWritingPracticeHistoryConfig());
            modelBuilder.ApplyConfiguration(new VocabularyConfig());
            modelBuilder.ApplyConfiguration(new GrammarPatternConfig());
            modelBuilder.ApplyConfiguration(new ContentLevelMappingConfig());
            modelBuilder.ApplyConfiguration(new LessonKanjiConfig());
            modelBuilder.ApplyConfiguration(new LessonVocabularyConfig());
            modelBuilder.ApplyConfiguration(new LessonGrammarConfig());

            modelBuilder.ApplyConfiguration(new NotebookFolderConfig());
            modelBuilder.ApplyConfiguration(new LearnerNoteConfig());
            modelBuilder.ApplyConfiguration(new NotebookPageConfig());
            modelBuilder.ApplyConfiguration(new LearnerNoteEntryConfig());
            modelBuilder.ApplyConfiguration(new LearnerEssayConfig());

            modelBuilder.ApplyConfiguration(new MockTestConfig());
            modelBuilder.ApplyConfiguration(new MockTestSectionConfig());
            modelBuilder.ApplyConfiguration(new MockQuestionConfig());
            modelBuilder.ApplyConfiguration(new MockQuestionOptionConfig());
            modelBuilder.ApplyConfiguration(new MockTestAttemptConfig());
            modelBuilder.ApplyConfiguration(new MockTestAnswerConfig());
            modelBuilder.ApplyConfiguration(new MockTestSectionResultConfig());
            modelBuilder.ApplyConfiguration(new PracticeExerciseConfig());
            modelBuilder.ApplyConfiguration(new PracticeExerciseAttemptConfig());
            modelBuilder.ApplyConfiguration(new PracticeQuestionConfig());
            modelBuilder.ApplyConfiguration(new PracticeQuestionOptionConfig());
            modelBuilder.ApplyConfiguration(new LearnerPracticeAnswerConfig());
            modelBuilder.ApplyConfiguration(new HomeworkAssignmentConfig());
            modelBuilder.ApplyConfiguration(new HomeworkSubmissionConfig());
            modelBuilder.ApplyConfiguration(new HomeworkAssignmentAttachmentConfig());
            modelBuilder.ApplyConfiguration(new HomeworkSubmissionFileConfig());

            modelBuilder.ApplyConfiguration(new RecommendedLearningPathConfig());
            modelBuilder.ApplyConfiguration(new PracticeSubmissionConfig());
            modelBuilder.ApplyConfiguration(new GradingResultConfig());

            modelBuilder.ApplyConfiguration(new MentorBookingConfig());
            modelBuilder.ApplyConfiguration(new MentorScheduleConfig());
            modelBuilder.ApplyConfiguration(new MentorScheduleRuleConfig());
            modelBuilder.ApplyConfiguration(new MentorGroupPolicyConfig());
            modelBuilder.ApplyConfiguration(new MentorBookingIntentConfig());
            modelBuilder.ApplyConfiguration(new MentorBookingTermsConfig());
            modelBuilder.ApplyConfiguration(new MentorBookingReservationConfig());
            modelBuilder.ApplyConfiguration(new MentorBookingDayGuardConfig());
            modelBuilder.ApplyConfiguration(new MentorOutboxEventConfig());
            modelBuilder.ApplyConfiguration(new MentorChatMessageConfig());
            modelBuilder.ApplyConfiguration(new NoteConfig());
            modelBuilder.ApplyConfiguration(new MentorAvailabilityConfig());
            modelBuilder.ApplyConfiguration(new MentorTeachingProposalConfig());
            modelBuilder.ApplyConfiguration(new MentorTeachingProposalEventConfig());
            modelBuilder.ApplyConfiguration(new MentorProfileConfig());
            modelBuilder.ApplyConfiguration(new MentorCreditGrantConfig());
            modelBuilder.ApplyConfiguration(new MentorCreditEntryConfig());
            modelBuilder.ApplyConfiguration(new MentorAttendanceRecordConfig());
            modelBuilder.ApplyConfiguration(new MentorHourlyRateConfig());
            modelBuilder.ApplyConfiguration(new JlptLevelPayCoefficientConfig());
            modelBuilder.ApplyConfiguration(new MentorTeachingQualificationConfig());
            modelBuilder.ApplyConfiguration(new MentorAttendanceApprovalConfig());
            modelBuilder.ApplyConfiguration(new MentorEarningEntryConfig());
            modelBuilder.ApplyConfiguration(new MentorPayrollPeriodConfig());
            modelBuilder.ApplyConfiguration(new MentorPayrollLineConfig());
            modelBuilder.ApplyConfiguration(new MentorPayrollAdjustmentConfig());
            modelBuilder.ApplyConfiguration(new MentorBankAccountConfig());
            modelBuilder.ApplyConfiguration(new OrganizationPayoutAccountConfig());
            modelBuilder.ApplyConfiguration(new MentorPayoutObligationConfig());
            modelBuilder.ApplyConfiguration(new MentorPayoutAttemptConfig());
            modelBuilder.ApplyConfiguration(new MentorReviewConfig());
            modelBuilder.ApplyConfiguration(new LearnerFeedbackConfig());
            modelBuilder.ApplyConfiguration(new MentorDisputeConfig());
            modelBuilder.ApplyConfiguration(new MentorDisputeHistoryConfig());
            modelBuilder.ApplyConfiguration(new MentorAbuseReportConfig());

            modelBuilder.ApplyConfiguration(new SubscriptionPlanConfig());
            modelBuilder.ApplyConfiguration(new FeatureConfig());
            modelBuilder.ApplyConfiguration(new UserSubscriptionConfig());
            modelBuilder.ApplyConfiguration(new AiCreditTopUpConfig());

            modelBuilder.ApplyConfiguration(new ReviewCardConfig());
            modelBuilder.ApplyConfiguration(new ReviewHistoryConfig());
            modelBuilder.ApplyConfiguration(new UserSrsPreferenceConfig());
            modelBuilder.ApplyConfiguration(new LearnerHighlightConfig());
            modelBuilder.ApplyConfiguration(new SrsCardTemplateConfig());
            modelBuilder.ApplyConfiguration(new SrsReviewSessionConfig());

            modelBuilder.ApplyConfiguration(new NotificationConfig());
            modelBuilder.ApplyConfiguration(new UserDeviceTokenConfig());

            modelBuilder.ApplyConfiguration(new MentorCalendarConnectionConfig());
            modelBuilder.ApplyConfiguration(new StudyCohortConfig());
            modelBuilder.ApplyConfiguration(new CohortEnrollmentEntitlementConfig());
            modelBuilder.ApplyConfiguration(new StudyCohortSessionConfig());
            modelBuilder.ApplyConfiguration(new JlptExamScheduleConfig());
            modelBuilder.ApplyConfiguration(new CourseScheduleRequestConfig());
            modelBuilder.ApplyConfiguration(new CohortTransferRequestConfig());
            modelBuilder.ApplyConfiguration(new CohortTransferRequestEventConfig());
            modelBuilder.ApplyConfiguration(new StudyCohortMentorAssignmentConfig());
            modelBuilder.ApplyConfiguration(new CohortScheduleRequestConfig());
            modelBuilder.ApplyConfiguration(new CohortScheduleRequestEventConfig());
            modelBuilder.ApplyConfiguration(new CohortMentorReviewConfig());
            modelBuilder.ApplyConfiguration(new CohortLearningFeedbackConfig());
            modelBuilder.ApplyConfiguration(new CohortComplaintConfig());
            modelBuilder.ApplyConfiguration(new CohortComplaintEventConfig());
            modelBuilder.ApplyConfiguration(new StudyCourseConfig());
            modelBuilder.ApplyConfiguration(new StudyCoursePlanConfig());
            modelBuilder.ApplyConfiguration(new StudyCourseSessionConfig());
            modelBuilder.ApplyConfiguration(new StudyCourseHomeworkConfig());
            modelBuilder.ApplyConfiguration(new CourseRetakeRequestConfig());
            modelBuilder.ApplyConfiguration(new CourseAuditEntryConfig());

            // Additional configurations for completeness
            modelBuilder.ApplyConfiguration(new CertificateSectionConfig());
            modelBuilder.ApplyConfiguration(new EmailVerificationsConfig());

            modelBuilder.ApplyConfiguration(new ContentAiReviewConfig());
            modelBuilder.ApplyConfiguration(new ContentAudioTranscriptionConfig());
            modelBuilder.ApplyConfiguration(new ContentPassageConfig());
            modelBuilder.ApplyConfiguration(new AdminAuditLogConfig());
            modelBuilder.ApplyConfiguration(new LearnerFeedbackConfig());
        }

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            SyncLegacyMockShadowProperties();
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        public override Task<int> SaveChangesAsync(
            bool acceptAllChangesOnSuccess,
            CancellationToken cancellationToken = default)
        {
            SyncLegacyMockShadowProperties();
            return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        private void SyncLegacyMockShadowProperties()
        {
            ChangeTracker.DetectChanges();

            var nowUnspecified = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified);

            var trackedTests = ChangeTracker.Entries<MockTest>()
                .Select(e => e.Entity)
                .ToList();
            var testsById = trackedTests
                .Where(t => t.Id > 0)
                .ToDictionary(t => t.Id);

            var trackedSections = ChangeTracker.Entries<MockTestSection>()
                .Select(e => e.Entity)
                .ToList();
            var sectionsById = trackedSections
                .Where(s => s.Id > 0)
                .ToDictionary(s => s.Id);

            foreach (var entry in ChangeTracker.Entries<MockTest>())
            {
                if (entry.State is not (EntityState.Added or EntityState.Modified))
                    continue;

                var publishStatusProp = entry.Property<int>("PublishStatus");
                if (publishStatusProp.CurrentValue == 0)
                    publishStatusProp.CurrentValue = (int)ContentStatus.Published;

                var publishedAtProp = entry.Property<DateTime?>("PublishedAt");
                publishedAtProp.CurrentValue ??= nowUnspecified;
            }

            foreach (var entry in ChangeTracker.Entries<ContentPassage>())
            {
                if (entry.State is not (EntityState.Added or EntityState.Modified))
                    continue;

                var publishStatusProp = entry.Property<int>("PublishStatus");
                if (publishStatusProp.CurrentValue == 0)
                    publishStatusProp.CurrentValue = (int)ContentStatus.Published;

                var publishedAtProp = entry.Property<DateTime?>("PublishedAt");
                publishedAtProp.CurrentValue ??= nowUnspecified;
            }

            foreach (var entry in ChangeTracker.Entries<MockQuestion>())
            {
                if (entry.State is not (EntityState.Added or EntityState.Modified))
                    continue;

                var question = entry.Entity;
                var section = question.MockTestSection
                    ?? (question.MockTestSectionId is int secId && sectionsById.TryGetValue(secId, out var secById)
                        ? secById
                        : null)
                    ?? trackedSections.FirstOrDefault(s => s.Questions?.Contains(question) == true);

                var mockTest = section?.MockTest
                    ?? (section is not null && section.MockTestId > 0 && testsById.TryGetValue(section.MockTestId, out var testById)
                        ? testById
                        : null)
                    ?? (section is not null
                        ? trackedTests.FirstOrDefault(t => t.Sections?.Contains(section) == true)
                        : null);

                var skillProp = entry.Property<int>("LanguageSkillId");
                if (skillProp.CurrentValue <= 0 && section is not null && section.LanguageSkillId > 0)
                    skillProp.CurrentValue = section.LanguageSkillId;

                var levelProp = entry.Property<int>("CertificateLevelId");
                if (levelProp.CurrentValue <= 0 && mockTest is not null && mockTest.CertificateLevelId > 0)
                    levelProp.CurrentValue = mockTest.CertificateLevelId;

                var publishStatusProp = entry.Property<int>("PublishStatus");
                if (publishStatusProp.CurrentValue == 0)
                    publishStatusProp.CurrentValue = (int)ContentStatus.Published;

                var publishedAtProp = entry.Property<DateTime?>("PublishedAt");
                publishedAtProp.CurrentValue ??= nowUnspecified;
            }
        }
    }
}
