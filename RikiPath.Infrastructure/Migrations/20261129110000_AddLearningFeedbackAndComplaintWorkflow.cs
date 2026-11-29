using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace RikiPath.Infrastructure.Migrations;

// Source preparation only. Requires build, drift check and isolated clean/baseline rehearsal before delivery.
public partial class AddLearningFeedbackAndComplaintWorkflow : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("Title", "CohortComplaints", type: "character varying(200)", maxLength: 200, nullable: true);
        migrationBuilder.AddColumn<int>("CourseSessionId", "CohortComplaints", type: "integer", nullable: true);
        migrationBuilder.AddColumn<string>("MentorDisclosure", "CohortComplaints", type: "character varying(2000)", maxLength: 2000, nullable: true);
        migrationBuilder.AddColumn<DateTime>("MentorAccessGrantedAtUtc", "CohortComplaints", type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<bool>("MentorEvidenceAllowed", "CohortComplaints", type: "boolean", nullable: false, defaultValue: false);
        migrationBuilder.AddColumn<string>("EvidenceUrl", "CohortComplaintEvents", type: "character varying(500)", maxLength: 500, nullable: true);
        migrationBuilder.DropCheckConstraint("CK_CohortComplaint_Status", "CohortComplaints");
        migrationBuilder.AddCheckConstraint("CK_CohortComplaint_Status", "CohortComplaints",
            "\"Status\" IN ('Open', 'UnderReview', 'NeedsInformation', 'Resolved', 'Rejected', 'Withdrawn')");
        migrationBuilder.CreateIndex("IX_CohortComplaints_CourseSessionId", "CohortComplaints", "CourseSessionId");
        migrationBuilder.AddForeignKey("FK_CohortComplaints_StudyCourseSessions_CourseSessionId", "CohortComplaints", "CourseSessionId",
            "StudyCourseSessions", principalColumn: "Id", onDelete: ReferentialAction.Restrict);

        migrationBuilder.CreateTable("CohortLearningFeedback", columns: table => new
        {
            Id = table.Column<int>(type: "integer", nullable: false).Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
            CourseId = table.Column<int>(type: "integer", nullable: false),
            CourseSessionId = table.Column<int>(type: "integer", nullable: true),
            LearnerId = table.Column<int>(type: "integer", nullable: false),
            MentorId = table.Column<int>(type: "integer", nullable: false),
            RespondedById = table.Column<int>(type: "integer", nullable: true),
            Topic = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
            Message = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
            EvidenceUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
            Response = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
            CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
            RespondedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
            IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: false),
            Revision = table.Column<int>(type: "integer", nullable: false),
        }, constraints: table =>
        {
            table.PrimaryKey("PK_CohortLearningFeedback", x => x.Id);
            table.ForeignKey("FK_CohortLearningFeedback_StudyCourses_CourseId", x => x.CourseId, "StudyCourses", "Id", onDelete: ReferentialAction.Restrict);
            table.ForeignKey("FK_CohortLearningFeedback_StudyCourseSessions_CourseSessionId", x => x.CourseSessionId, "StudyCourseSessions", "Id", onDelete: ReferentialAction.Restrict);
            table.ForeignKey("FK_CohortLearningFeedback_Users_LearnerId", x => x.LearnerId, "Users", "Id", onDelete: ReferentialAction.Restrict);
            table.ForeignKey("FK_CohortLearningFeedback_Users_MentorId", x => x.MentorId, "Users", "Id", onDelete: ReferentialAction.Restrict);
            table.ForeignKey("FK_CohortLearningFeedback_Users_RespondedById", x => x.RespondedById, "Users", "Id", onDelete: ReferentialAction.Restrict);
        });
        migrationBuilder.CreateIndex("IX_CohortLearningFeedback_CourseId", "CohortLearningFeedback", "CourseId");
        migrationBuilder.CreateIndex("IX_CohortLearningFeedback_CourseSessionId", "CohortLearningFeedback", "CourseSessionId");
        migrationBuilder.CreateIndex("IX_CohortLearningFeedback_MentorId", "CohortLearningFeedback", "MentorId");
        migrationBuilder.CreateIndex("IX_CohortLearningFeedback_RespondedById", "CohortLearningFeedback", "RespondedById");
        migrationBuilder.CreateIndex("IX_CohortLearningFeedback_LearnerId_IdempotencyKey", "CohortLearningFeedback", new[] { "LearnerId", "IdempotencyKey" }, unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Refuse destructive rollback once this workflow has been used. Export and design a reviewed data-preserving rollback.
        migrationBuilder.Sql("""
            DO $$ BEGIN
              IF EXISTS (SELECT 1 FROM "CohortLearningFeedback")
                OR EXISTS (SELECT 1 FROM "CohortComplaints" WHERE "Status" IN ('NeedsInformation', 'Withdrawn')
                    OR "Title" IS NOT NULL OR "CourseSessionId" IS NOT NULL OR "MentorDisclosure" IS NOT NULL
                    OR "MentorAccessGrantedAtUtc" IS NOT NULL OR "MentorEvidenceAllowed")
                OR EXISTS (SELECT 1 FROM "CohortComplaintEvents" WHERE "EvidenceUrl" IS NOT NULL)
              THEN RAISE EXCEPTION 'Workflow data exists; automatic rollback is refused to protect history.'; END IF;
            END $$;
            """);
        migrationBuilder.DropTable("CohortLearningFeedback");
        migrationBuilder.DropForeignKey("FK_CohortComplaints_StudyCourseSessions_CourseSessionId", "CohortComplaints");
        migrationBuilder.DropIndex("IX_CohortComplaints_CourseSessionId", "CohortComplaints");
        migrationBuilder.DropCheckConstraint("CK_CohortComplaint_Status", "CohortComplaints");
        migrationBuilder.AddCheckConstraint("CK_CohortComplaint_Status", "CohortComplaints", "\"Status\" IN ('Open', 'UnderReview', 'Resolved', 'Rejected')");
        foreach (var column in new[] { "Title", "CourseSessionId", "MentorDisclosure", "MentorAccessGrantedAtUtc", "MentorEvidenceAllowed" })
            migrationBuilder.DropColumn(column, "CohortComplaints");
        migrationBuilder.DropColumn("EvidenceUrl", "CohortComplaintEvents");
    }
}
