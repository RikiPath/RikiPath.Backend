using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RepairCohortInvitationRevision : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF to_regclass('public."StudyCohortMentorInvitations"') IS NULL THEN
                        RAISE EXCEPTION 'StudyCohortMentorInvitations is missing; review migration history before repair';
                    END IF;

                    LOCK TABLE public."StudyCohortMentorInvitations" IN ACCESS EXCLUSIVE MODE;

                    IF NOT EXISTS (
                        SELECT 1 FROM information_schema.columns
                        WHERE table_schema = 'public'
                          AND table_name = 'StudyCohortMentorInvitations'
                          AND column_name = 'CohortRevisionAtInvite'
                    ) THEN
                        IF EXISTS (SELECT 1 FROM public."StudyCohortMentorInvitations") THEN
                            RAISE EXCEPTION 'Cannot reconstruct CohortRevisionAtInvite for existing invitations; repair manually';
                        END IF;

                        ALTER TABLE public."StudyCohortMentorInvitations"
                            ADD COLUMN "CohortRevisionAtInvite" integer NOT NULL;
                    END IF;

                    IF NOT EXISTS (
                        SELECT 1 FROM information_schema.columns
                        WHERE table_schema = 'public'
                          AND table_name = 'StudyCohortMentorInvitations'
                          AND column_name = 'CohortRevisionAtInvite'
                          AND data_type = 'integer'
                          AND is_nullable = 'NO'
                    ) THEN
                        RAISE EXCEPTION 'CohortRevisionAtInvite has an incompatible definition; review schema before repair';
                    END IF;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The original invitation migration owns this column; reverting the repair must not remove it.
        }
    }
}
