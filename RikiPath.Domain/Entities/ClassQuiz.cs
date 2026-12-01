namespace RikiPath.Domain.Entities;

/// <summary>
/// In-class skill quiz a Mentor gives to a class (Stage 5). Auto-graded, reported on 0–100% per skill.
/// The question set is frozen in <see cref="QuestionSnapshotJson"/> when the quiz is published, so later
/// question-bank edits never change attempts already started or submitted. Separate from Homework and
/// from the end-of-course assessment.
/// </summary>
public sealed class ClassQuiz
{
    public int Id { get; set; }
    public int CohortId { get; set; }
    public StudyCohort Cohort { get; set; } = null!;
    public int MentorId { get; set; }
    public UserAccount Mentor { get; set; } = null!;
    public int CertificateLevelId { get; set; }
    public CertificateLevel CertificateLevel { get; set; } = null!;
    public string Title { get; set; } = string.Empty;
    public int TimeLimitMinutes { get; set; }
    public DateTime DueAtUtc { get; set; }
    /// <summary>Comma-separated assessed skill codes in canonical order (vocabulary,grammar,reading,listening).</summary>
    public string SkillCodes { get; set; } = string.Empty;
    public int QuestionCount { get; set; }
    /// <summary>Frozen question version incl. answer key (never sent to learners before results are released).</summary>
    public string QuestionSnapshotJson { get; set; } = string.Empty;
    /// <summary>Questions per skill, e.g. "grammar:10,listening:4,reading:10,vocabulary:10"; quizzes with the same level
    /// and structure are treated as comparable for in-course skill tracking.</summary>
    public string StructureKey { get; set; } = string.Empty;
    public string Status { get; set; } = "Published";
    public DateTime PublishedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public bool IsDeleted { get; set; }
    public int Revision { get; set; } = 1;
    public List<ClassQuizAssignment> Assignments { get; set; } = [];
}

/// <summary>One learner (class enrollment) who must take a <see cref="ClassQuiz"/>; one attempt per assignment.</summary>
public sealed class ClassQuizAssignment
{
    public int Id { get; set; }
    public int QuizId { get; set; }
    public ClassQuiz Quiz { get; set; } = null!;
    public int LearnerId { get; set; }
    public UserAccount Learner { get; set; } = null!;
    public int EnrollmentId { get; set; }
    public StudyCourse Enrollment { get; set; } = null!;
    public int? AttemptId { get; set; }
    public MockTestAttempt? Attempt { get; set; }
    public DateTime AssignedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
}
