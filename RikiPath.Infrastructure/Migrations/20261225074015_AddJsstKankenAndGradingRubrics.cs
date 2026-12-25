using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddJsstKankenAndGradingRubrics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RubricId",
                table: "GradingResults",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CertificateGradingRubrics",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CertificateTypeId = table.Column<int>(type: "integer", nullable: false),
                    CertificateLevelId = table.Column<int>(type: "integer", nullable: true),
                    LanguageSkillId = table.Column<int>(type: "integer", nullable: true),
                    EvaluationScope = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ReferenceStandard = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    MaxTotalScore = table.Column<double>(type: "double precision", nullable: false),
                    PassingScore = table.Column<double>(type: "double precision", nullable: true),
                    SystemPromptOverride = table.Column<string>(type: "text", nullable: true),
                    ScoringBandsJson = table.Column<string>(type: "jsonb", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    CreatedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ModifiedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ModifiedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CertificateGradingRubrics", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CertificateGradingRubrics_CertificateLevels_CertificateLeve~",
                        column: x => x.CertificateLevelId,
                        principalTable: "CertificateLevels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CertificateGradingRubrics_CertificateTypes_CertificateTypeId",
                        column: x => x.CertificateTypeId,
                        principalTable: "CertificateTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CertificateGradingRubrics_LanguageSkills_LanguageSkillId",
                        column: x => x.LanguageSkillId,
                        principalTable: "LanguageSkills",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CertificateGradingCriteria",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RubricId = table.Column<int>(type: "integer", nullable: false),
                    CertificateSectionId = table.Column<int>(type: "integer", nullable: true),
                    Code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    MaxScore = table.Column<double>(type: "double precision", nullable: false),
                    PassingScore = table.Column<double>(type: "double precision", nullable: true),
                    WeightPercent = table.Column<int>(type: "integer", nullable: false),
                    EvaluationSource = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    IsRequired = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    CreatedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ModifiedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ModifiedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CertificateGradingCriteria", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CertificateGradingCriteria_CertificateGradingRubrics_Rubric~",
                        column: x => x.RubricId,
                        principalTable: "CertificateGradingRubrics",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CertificateGradingCriteria_CertificateSections_CertificateS~",
                        column: x => x.CertificateSectionId,
                        principalTable: "CertificateSections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.InsertData(
                table: "CertificateGradingRubrics",
                columns: new[] { "Id", "CertificateLevelId", "CertificateTypeId", "CreatedBy", "CreatedDate", "Description", "EvaluationScope", "IsActive", "IsDeleted", "LanguageSkillId", "MaxTotalScore", "ModifiedBy", "ModifiedDate", "Name", "PassingScore", "ReferenceStandard", "ScoringBandsJson", "SortOrder", "SystemPromptOverride" },
                values: new object[,]
                {
                    { 1, 1, 1, null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Tổng 180 điểm, đạt từ 80 điểm; điểm liệt Kiến thức ngôn ngữ & Đọc hiểu ≥ 38/120, Nghe hiểu ≥ 19/60.", "MockTest", true, false, null, 180.0, null, null, "Chuẩn chấm thi thử JLPT N5 (Thang 180)", 80.0, "JLPT N5 (180 điểm)", null, 1, null },
                    { 2, 2, 1, null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Tổng 180 điểm, đạt từ 90 điểm; điểm liệt Kiến thức ngôn ngữ & Đọc hiểu ≥ 38/120, Nghe hiểu ≥ 19/60.", "MockTest", true, false, null, 180.0, null, null, "Chuẩn chấm thi thử JLPT N4 (Thang 180)", 90.0, "JLPT N4 (180 điểm)", null, 2, null },
                    { 3, 3, 1, null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Tổng 180 điểm, đạt từ 95 điểm; mỗi phần Kiến thức ngôn ngữ, Đọc hiểu, Nghe hiểu ≥ 19/60.", "MockTest", true, false, null, 180.0, null, null, "Chuẩn chấm thi thử JLPT N3 (Thang 180)", 95.0, "JLPT N3 (180 điểm)", null, 3, null },
                    { 4, 4, 1, null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Tổng 180 điểm, đạt từ 90 điểm; mỗi phần Kiến thức ngôn ngữ, Đọc hiểu, Nghe hiểu ≥ 19/60.", "MockTest", true, false, null, 180.0, null, null, "Chuẩn chấm thi thử JLPT N2 (Thang 180)", 90.0, "JLPT N2 (180 điểm)", null, 4, null }
                });

            migrationBuilder.InsertData(
                table: "CertificateTypes",
                columns: new[] { "Id", "CreatedBy", "CreatedDate", "Description", "IsActive", "IsDeleted", "ModifiedBy", "ModifiedDate", "Name", "Revision", "SortOrder" },
                values: new object[,]
                {
                    { 10, null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Japanese Standard Speaking Test — Kỳ thi đánh giá năng lực nói tiếng Nhật chuẩn thực tế (Level 1–10)", true, false, null, null, "JSST", 1, 2 },
                    { 11, null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "日本漢字能力検定 (Nihon Kanji Noryoku Kentei) — Kỳ thi năng lực Hán tự & Viết tiếng Nhật", true, false, null, null, "Kanken", 1, 3 }
                });

            migrationBuilder.InsertData(
                table: "CertificateGradingCriteria",
                columns: new[] { "Id", "CertificateSectionId", "Code", "CreatedBy", "CreatedDate", "Description", "EvaluationSource", "IsDeleted", "IsRequired", "MaxScore", "ModifiedBy", "ModifiedDate", "Name", "PassingScore", "RubricId", "SortOrder", "WeightPercent" },
                values: new object[,]
                {
                    { 1, null, "KNOWLEDGE_READING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Gộp điểm Từ vựng, Kanji, Ngữ pháp và Đọc hiểu theo chuẩn JLPT N5.", "Objective", false, true, 120.0, null, null, "Kiến thức ngôn ngữ & Đọc hiểu", 38.0, 1, 1, 0 },
                    { 2, 3, "LISTENING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Phần thi Nghe hiểu JLPT N5.", "Objective", false, true, 60.0, null, null, "Nghe hiểu", 19.0, 1, 2, 0 },
                    { 3, null, "KNOWLEDGE_READING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Gộp điểm Từ vựng, Kanji, Ngữ pháp và Đọc hiểu theo chuẩn JLPT N4.", "Objective", false, true, 120.0, null, null, "Kiến thức ngôn ngữ & Đọc hiểu", 38.0, 2, 1, 0 },
                    { 4, 7, "LISTENING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Phần thi Nghe hiểu JLPT N4.", "Objective", false, true, 60.0, null, null, "Nghe hiểu", 19.0, 2, 2, 0 },
                    { 5, null, "LANGUAGE_KNOWLEDGE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Gộp Từ vựng, Kanji và Ngữ pháp JLPT N3.", "Objective", false, true, 60.0, null, null, "Kiến thức ngôn ngữ", 19.0, 3, 1, 0 },
                    { 6, 10, "READING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Phần thi Đọc hiểu JLPT N3.", "Objective", false, true, 60.0, null, null, "Đọc hiểu", 19.0, 3, 2, 0 },
                    { 7, 11, "LISTENING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Phần thi Nghe hiểu JLPT N3.", "Objective", false, true, 60.0, null, null, "Nghe hiểu", 19.0, 3, 3, 0 },
                    { 8, null, "LANGUAGE_KNOWLEDGE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Gộp Từ vựng, Kanji và Ngữ pháp JLPT N2.", "Objective", false, true, 60.0, null, null, "Kiến thức ngôn ngữ", 19.0, 4, 1, 0 },
                    { 9, 14, "READING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Phần thi Đọc hiểu JLPT N2.", "Objective", false, true, 60.0, null, null, "Đọc hiểu", 19.0, 4, 2, 0 },
                    { 10, 15, "LISTENING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Phần thi Nghe hiểu JLPT N2.", "Objective", false, true, 60.0, null, null, "Nghe hiểu", 19.0, 4, 3, 0 }
                });

            migrationBuilder.InsertData(
                table: "CertificateGradingRubrics",
                columns: new[] { "Id", "CertificateLevelId", "CertificateTypeId", "CreatedBy", "CreatedDate", "Description", "EvaluationScope", "IsActive", "IsDeleted", "LanguageSkillId", "MaxTotalScore", "ModifiedBy", "ModifiedDate", "Name", "PassingScore", "ReferenceStandard", "ScoringBandsJson", "SortOrder", "SystemPromptOverride" },
                values: new object[,]
                {
                    { 5, null, 10, null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Đánh giá Speaking theo 5 tiêu chí JSST (3 tiêu chí từ Bản chép lời + 2 tiêu chí từ Âm thanh gốc), quy đổi thang 0–100 và xếp hạng Level 1–10.", "PracticeSpeaking", true, false, 7, 100.0, null, null, "Tiêu chí AI chấm Luyện nói chuẩn JSST", null, "JSST (Japanese Standard Speaking Test)", "[{\"code\":\"LV1\",\"label\":\"Level 1 (Novice Low)\",\"minScore\":0,\"maxScore\":9.9,\"descriptor\":\"Chỉ nói được vài từ đơn lẻ hoặc cụm chào hỏi thuộc lòng.\"},{\"code\":\"LV2\",\"label\":\"Level 2 (Novice Mid)\",\"minScore\":10,\"maxScore\":19.9,\"descriptor\":\"Ghép được cụm từ/câu rất ngắn về chủ đề quen thuộc, thường ngập ngừng.\"},{\"code\":\"LV3\",\"label\":\"Level 3 (Novice High)\",\"minScore\":20,\"maxScore\":29.9,\"descriptor\":\"Trả lời câu hỏi đơn giản hằng ngày bằng câu ngắn nhưng còn nhiều lỗi trợ từ.\"},{\"code\":\"LV4\",\"label\":\"Level 4 (Intermediate Low)\",\"minScore\":30,\"maxScore\":39.9,\"descriptor\":\"Xử lý tình huống giao tiếp cơ bản (mua sắm, hỏi đường, giới thiệu) bằng câu đơn liên tiếp.\"},{\"code\":\"LV5\",\"label\":\"Level 5 (Intermediate Mid)\",\"minScore\":40,\"maxScore\":49.9,\"descriptor\":\"Hội thoại về chủ đề đời sống quen thuộc, giải thích lý do đơn giản.\"},{\"code\":\"LV6\",\"label\":\"Level 6 (Intermediate High)\",\"minScore\":50,\"maxScore\":61.9,\"descriptor\":\"Diễn đạt mạch lạc kinh nghiệm, kế hoạch bằng đoạn ngắn; phát âm tương đối dễ nghe.\"},{\"code\":\"LV7\",\"label\":\"Level 7 (Advanced Low)\",\"minScore\":62,\"maxScore\":73.9,\"descriptor\":\"Trình bày rõ ràng quan điểm và xử lý tình huống công việc/đời sống phát sinh.\"},{\"code\":\"LV8\",\"label\":\"Level 8 (Advanced Mid)\",\"minScore\":74,\"maxScore\":83.9,\"descriptor\":\"Giao tiếp tự tin, giải thích chi tiết vấn đề phức tạp với ngữ điệu tự nhiên.\"},{\"code\":\"LV9\",\"label\":\"Level 9 (Advanced High)\",\"minScore\":84,\"maxScore\":92.9,\"descriptor\":\"Trình bày lập luận sắc bén, linh hoạt kính ngữ trong môi trường công sở.\"},{\"code\":\"LV10\",\"label\":\"Level 10 (Superior)\",\"minScore\":93,\"maxScore\":100,\"descriptor\":\"Nói trôi chảy, chuẩn xác và tinh tế bậc cao trong mọi tình huống chuyên môn.\"}]", 5, null },
                    { 6, null, 10, null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Đánh giá 5 phần thi chuẩn JSST (Khởi động, Miêu tả tranh, Nhập vai, Quan điểm, Tình huống công việc), tổng 100 điểm và quy đổi JSST Level 1–10.", "MockTest", true, false, 7, 100.0, null, null, "Chuẩn chấm bài kiểm tra thử JSST (Thang 100)", 50.0, "JSST Mock Test (Level 1–10)", "[{\"code\":\"LV1\",\"label\":\"Level 1 (Novice Low)\",\"minScore\":0,\"maxScore\":9.9,\"descriptor\":\"Chỉ nói được vài từ đơn lẻ hoặc cụm chào hỏi thuộc lòng.\"},{\"code\":\"LV2\",\"label\":\"Level 2 (Novice Mid)\",\"minScore\":10,\"maxScore\":19.9,\"descriptor\":\"Ghép được cụm từ/câu rất ngắn về chủ đề quen thuộc, thường ngập ngừng.\"},{\"code\":\"LV3\",\"label\":\"Level 3 (Novice High)\",\"minScore\":20,\"maxScore\":29.9,\"descriptor\":\"Trả lời câu hỏi đơn giản hằng ngày bằng câu ngắn nhưng còn nhiều lỗi trợ từ.\"},{\"code\":\"LV4\",\"label\":\"Level 4 (Intermediate Low)\",\"minScore\":30,\"maxScore\":39.9,\"descriptor\":\"Xử lý tình huống giao tiếp cơ bản (mua sắm, hỏi đường, giới thiệu) bằng câu đơn liên tiếp.\"},{\"code\":\"LV5\",\"label\":\"Level 5 (Intermediate Mid)\",\"minScore\":40,\"maxScore\":49.9,\"descriptor\":\"Hội thoại về chủ đề đời sống quen thuộc, giải thích lý do đơn giản.\"},{\"code\":\"LV6\",\"label\":\"Level 6 (Intermediate High)\",\"minScore\":50,\"maxScore\":61.9,\"descriptor\":\"Diễn đạt mạch lạc kinh nghiệm, kế hoạch bằng đoạn ngắn; phát âm tương đối dễ nghe.\"},{\"code\":\"LV7\",\"label\":\"Level 7 (Advanced Low)\",\"minScore\":62,\"maxScore\":73.9,\"descriptor\":\"Trình bày rõ ràng quan điểm và xử lý tình huống công việc/đời sống phát sinh.\"},{\"code\":\"LV8\",\"label\":\"Level 8 (Advanced Mid)\",\"minScore\":74,\"maxScore\":83.9,\"descriptor\":\"Giao tiếp tự tin, giải thích chi tiết vấn đề phức tạp với ngữ điệu tự nhiên.\"},{\"code\":\"LV9\",\"label\":\"Level 9 (Advanced High)\",\"minScore\":84,\"maxScore\":92.9,\"descriptor\":\"Trình bày lập luận sắc bén, linh hoạt kính ngữ trong môi trường công sở.\"},{\"code\":\"LV10\",\"label\":\"Level 10 (Superior)\",\"minScore\":93,\"maxScore\":100,\"descriptor\":\"Nói trôi chảy, chuẩn xác và tinh tế bậc cao trong mọi tình huống chuyên môn.\"}]", 6, null },
                    { 7, null, 11, null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Đánh giá bài viết tiếng Nhật chú trọng độ chính xác Kanji/Okurigana (30%), Ngữ pháp & trợ từ (25%), Từ vựng & ngữ cảnh (25%), Bố cục & hoàn thành yêu cầu (20%).", "PracticeWriting", true, false, 6, 100.0, null, null, "Tiêu chí AI chấm Luyện viết & Hán tự chuẩn Kanken", 70.0, "Kanken (日本漢字能力検定 — Writing & Kanji)", "[{\"code\":\"FAIL\",\"label\":\"Chưa đạt chuẩn Kanken\",\"minScore\":0,\"maxScore\":54.9,\"descriptor\":\"Còn nhiều lỗi chọn sai Kanji, okurigana và cấu trúc câu cơ bản.\"},{\"code\":\"NEAR_PASS\",\"label\":\"Cận chuẩn (Cần củng cố)\",\"minScore\":55,\"maxScore\":69.9,\"descriptor\":\"Hiểu ý chính và dùng được một số Kanji quen thuộc nhưng chưa đạt độ chính xác 70%.\"},{\"code\":\"PASS_70\",\"label\":\"Đạt chuẩn Kanken (70%+)\",\"minScore\":70,\"maxScore\":79.9,\"descriptor\":\"Đạt ngưỡng chuẩn Kanken cấp trung (7–5 kyu); dùng đúng phần lớn Kanji và ngữ pháp.\"},{\"code\":\"PASS_80\",\"label\":\"Đạt chuẩn cao (80%+)\",\"minScore\":80,\"maxScore\":89.9,\"descriptor\":\"Đạt ngưỡng chuẩn Kanken sơ cấp (10–8 kyu); viết rõ ràng, đúng Kanji và okurigana.\"},{\"code\":\"EXCELLENT\",\"label\":\"Xuất sắc (90%+)\",\"minScore\":90,\"maxScore\":100,\"descriptor\":\"Sử dụng Kanji, từ ghép và diễn đạt văn viết tiếng Nhật rất chuẩn xác và tự nhiên.\"}]", 7, null }
                });

            migrationBuilder.InsertData(
                table: "CertificateLevels",
                columns: new[] { "Id", "CertificationId", "Code", "CreatedBy", "CreatedDate", "Description", "IsDeleted", "ModifiedBy", "ModifiedDate", "Revision", "SortOrder" },
                values: new object[,]
                {
                    { 101, 10, "LV1-3", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "JSST Level 1–3 · Sơ cấp (Novice — Giao tiếp cơ bản hằng ngày)", false, null, null, 1, 1 },
                    { 102, 10, "LV4-6", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "JSST Level 4–6 · Trung cấp (Intermediate — Giao tiếp đời sống & xã hội)", false, null, null, 1, 2 },
                    { 103, 10, "LV7-8", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "JSST Level 7–8 · Trung cao cấp (Advanced — Giao tiếp công việc & phỏng vấn)", false, null, null, 1, 3 },
                    { 104, 10, "LV9-10", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "JSST Level 9–10 · Cao cấp (Superior — Kính ngữ công sở, họp hành & đàm phán)", false, null, null, 1, 4 },
                    { 201, 11, "10-kyu", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Kanken Cấp 10 (10級) · 80 Kanji nền tảng (tương đương N5 · đạt 80%)", false, null, null, 1, 1 },
                    { 202, 11, "9-kyu", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Kanken Cấp 9 (9級) · 240 Kanji cơ bản (tương đương N5–N4 · đạt 80%)", false, null, null, 1, 2 },
                    { 203, 11, "8-kyu", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Kanken Cấp 8 (8級) · 440 Kanji (tương đương N4 · đạt 80%)", false, null, null, 1, 3 },
                    { 204, 11, "7-kyu", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Kanken Cấp 7 (7級) · 642 Kanji (tương đương N4–N3 · đạt 70%)", false, null, null, 1, 4 },
                    { 205, 11, "6-kyu", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Kanken Cấp 6 (6級) · 835 Kanji (tương đương N3 · đạt 70%)", false, null, null, 1, 5 },
                    { 206, 11, "5-kyu", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Kanken Cấp 5 (5級) · 1.026 Kanji giáo dục (tương đương N3–N2 · đạt 70%)", false, null, null, 1, 6 }
                });

            migrationBuilder.InsertData(
                table: "CertificateGradingCriteria",
                columns: new[] { "Id", "CertificateSectionId", "Code", "CreatedBy", "CreatedDate", "Description", "EvaluationSource", "IsDeleted", "IsRequired", "MaxScore", "ModifiedBy", "ModifiedDate", "Name", "PassingScore", "RubricId", "SortOrder", "WeightPercent" },
                values: new object[,]
                {
                    { 11, null, "JSST_TASK", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Trả lời đúng trọng tâm chủ đề/tình huống giao tiếp theo chuẩn JSST; nội dung rõ ràng, mạch lạc và đủ thông tin.", "Transcript", false, true, 10.0, null, null, "Hoàn thành nhiệm vụ & nội dung", null, 5, 1, 25 },
                    { 12, null, "JSST_GRAMMAR", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Sử dụng đúng trợ từ, chia động từ/tính từ, thể lịch sự/thông thường và cấu trúc câu phù hợp ngữ cảnh nói.", "Transcript", false, true, 10.0, null, null, "Ngữ pháp & độ chính xác", null, 5, 2, 20 },
                    { 13, null, "JSST_VOCAB", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chọn từ vựng chính xác, phong phú, sắc thái phù hợp (bạn bè/lịch sự/kính ngữ) trong hội thoại thực tế.", "Transcript", false, true, 10.0, null, null, "Từ vựng & cách diễn đạt tự nhiên", null, 5, 3, 20 },
                    { 14, null, "JSST_PRONUNCIATION", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Phát âm rõ nguyên âm, phụ âm, trường âm (長音), âm ngắt (促音) và âm đục trực tiếp qua bản thu âm.", "Audio", false, true, 10.0, null, null, "Phát âm & trường âm / âm ngắt", null, 5, 4, 20 },
                    { 15, null, "JSST_FLUENCY", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Tốc độ nói ổn định, ngắt nghỉ hợp lý, ngữ điệu tự nhiên và hạn chế ngập ngừng kéo dài.", "Audio", false, true, 10.0, null, null, "Độ trôi chảy & ngữ điệu", null, 5, 5, 15 },
                    { 16, null, "WARMUP", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chào hỏi, giới thiệu bản thân và trả lời câu hỏi ngắn khởi động.", "Objective", false, true, 20.0, null, null, "Khởi động & Giới thiệu (Warm-up)", 10.0, 6, 1, 0 },
                    { 17, null, "PICTURE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Quan sát và miêu tả rõ ràng sự vật, hành động và bối cảnh.", "Objective", false, true, 20.0, null, null, "Miêu tả tranh & tình huống", 10.0, 6, 2, 0 },
                    { 18, null, "ROLEPLAY", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Xử lý hội thoại đóng vai trong tình huống đời sống hoặc công việc.", "Objective", false, true, 20.0, null, null, "Nhập vai giao tiếp (Role-play)", 10.0, 6, 3, 0 },
                    { 19, null, "OPINION", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Nêu quan điểm, so sánh và đưa ra lý do thuyết phục.", "Objective", false, true, 20.0, null, null, "Trình bày quan điểm & Giải thích", 10.0, 6, 4, 0 },
                    { 20, null, "WORKPLACE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Ứng biến tình huống phát sinh nơi công sở và sử dụng kính ngữ phù hợp.", "Objective", false, true, 20.0, null, null, "Xử lý tình huống nâng cao & Công việc", 10.0, 6, 5, 0 },
                    { 21, null, "KANKEN_KANJI_ACCURACY", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chọn đúng chữ Hán theo nghĩa/âm đọc/ngữ cảnh, viết chuẩn okurigana và từ ghép Kanji đúng chuẩn Kanken.", "Text", false, true, 10.0, null, null, "Độ chính xác Kanji & Okurigana", null, 7, 1, 30 },
                    { 22, null, "KANKEN_GRAMMAR", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Sử dụng chính xác trợ từ, chia động từ/tính từ và cấu trúc câu hoàn chỉnh trong văn viết tiếng Nhật.", "Text", false, true, 10.0, null, null, "Ngữ pháp, trợ từ & chia thể", null, 7, 2, 25 },
                    { 23, null, "KANKEN_VOCAB_USAGE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chọn từ vựng, cụm từ cố định (熟語) và văn phong (lịch sự/thông thường/trang trọng) phù hợp mục đích viết.", "Text", false, true, 10.0, null, null, "Từ vựng, từ ghép & ngữ cảnh sử dụng", null, 7, 3, 25 },
                    { 24, null, "KANKEN_COHERENCE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Đáp ứng đúng đề bài, câu văn rõ ý, liên kết mạch lạc giữa các câu/đoạn.", "Text", false, true, 10.0, null, null, "Hoàn thành yêu cầu & bố cục văn bản", null, 7, 4, 20 }
                });

            migrationBuilder.InsertData(
                table: "CertificateGradingRubrics",
                columns: new[] { "Id", "CertificateLevelId", "CertificateTypeId", "CreatedBy", "CreatedDate", "Description", "EvaluationScope", "IsActive", "IsDeleted", "LanguageSkillId", "MaxTotalScore", "ModifiedBy", "ModifiedDate", "Name", "PassingScore", "ReferenceStandard", "ScoringBandsJson", "SortOrder", "SystemPromptOverride" },
                values: new object[,]
                {
                    { 8, 201, 11, null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Tổng 150 điểm, đạt từ 120 điểm (80%) với phạm vi 80 chữ Hán nền tảng.", "MockTest", true, false, null, 150.0, null, null, "Chuẩn chấm thi thử Kanken Cấp 10 (10級 · 150 điểm)", 120.0, "Kanken 10-kyu (150 điểm, đạt 80%)", "[{\"code\":\"FAIL\",\"label\":\"Chưa đạt (Dưới 80%)\",\"minScore\":0,\"maxScore\":79.9,\"descriptor\":\"Chưa đạt ngưỡng 80% của Kanken cấp 10–8.\"},{\"code\":\"PASS\",\"label\":\"Đạt chuẩn Kanken (≥ 80%)\",\"minScore\":80,\"maxScore\":100,\"descriptor\":\"Đạt ngưỡng chuẩn Kanken cấp 10–8.\"}]", 8, null },
                    { 9, 202, 11, null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Tổng 150 điểm, đạt từ 120 điểm (80%) với phạm vi 240 chữ Hán.", "MockTest", true, false, null, 150.0, null, null, "Chuẩn chấm thi thử Kanken Cấp 9 (9級 · 150 điểm)", 120.0, "Kanken 9-kyu (150 điểm, đạt 80%)", "[{\"code\":\"FAIL\",\"label\":\"Chưa đạt (Dưới 80%)\",\"minScore\":0,\"maxScore\":79.9,\"descriptor\":\"Chưa đạt ngưỡng 80% của Kanken cấp 10–8.\"},{\"code\":\"PASS\",\"label\":\"Đạt chuẩn Kanken (≥ 80%)\",\"minScore\":80,\"maxScore\":100,\"descriptor\":\"Đạt ngưỡng chuẩn Kanken cấp 10–8.\"}]", 9, null },
                    { 10, 203, 11, null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Tổng 200 điểm, đạt từ 160 điểm (80%) với phạm vi 440 chữ Hán.", "MockTest", true, false, null, 200.0, null, null, "Chuẩn chấm thi thử Kanken Cấp 8 (8級 · 200 điểm)", 160.0, "Kanken 8-kyu (200 điểm, đạt 80%)", "[{\"code\":\"FAIL\",\"label\":\"Chưa đạt (Dưới 80%)\",\"minScore\":0,\"maxScore\":79.9,\"descriptor\":\"Chưa đạt ngưỡng 80% của Kanken cấp 10–8.\"},{\"code\":\"PASS\",\"label\":\"Đạt chuẩn Kanken (≥ 80%)\",\"minScore\":80,\"maxScore\":100,\"descriptor\":\"Đạt ngưỡng chuẩn Kanken cấp 10–8.\"}]", 10, null },
                    { 11, 204, 11, null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Tổng 200 điểm, đạt từ 140 điểm (70%) với phạm vi 642 chữ Hán.", "MockTest", true, false, null, 200.0, null, null, "Chuẩn chấm thi thử Kanken Cấp 7 (7級 · 200 điểm)", 140.0, "Kanken 7-kyu (200 điểm, đạt 70%)", "[{\"code\":\"FAIL\",\"label\":\"Chưa đạt (Dưới 70%)\",\"minScore\":0,\"maxScore\":69.9,\"descriptor\":\"Chưa đạt ngưỡng 70% của Kanken cấp 7–5.\"},{\"code\":\"PASS\",\"label\":\"Đạt chuẩn Kanken (≥ 70%)\",\"minScore\":70,\"maxScore\":100,\"descriptor\":\"Đạt ngưỡng chuẩn Kanken cấp 7–5.\"}]", 11, null },
                    { 12, 205, 11, null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Tổng 200 điểm, đạt từ 140 điểm (70%) với phạm vi 835 chữ Hán.", "MockTest", true, false, null, 200.0, null, null, "Chuẩn chấm thi thử Kanken Cấp 6 (6級 · 200 điểm)", 140.0, "Kanken 6-kyu (200 điểm, đạt 70%)", "[{\"code\":\"FAIL\",\"label\":\"Chưa đạt (Dưới 70%)\",\"minScore\":0,\"maxScore\":69.9,\"descriptor\":\"Chưa đạt ngưỡng 70% của Kanken cấp 7–5.\"},{\"code\":\"PASS\",\"label\":\"Đạt chuẩn Kanken (≥ 70%)\",\"minScore\":70,\"maxScore\":100,\"descriptor\":\"Đạt ngưỡng chuẩn Kanken cấp 7–5.\"}]", 12, null },
                    { 13, 206, 11, null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Tổng 200 điểm, đạt từ 140 điểm (70%) với phạm vi 1.026 chữ Hán.", "MockTest", true, false, null, 200.0, null, null, "Chuẩn chấm thi thử Kanken Cấp 5 (5級 · 200 điểm)", 140.0, "Kanken 5-kyu (200 điểm, đạt 70%)", "[{\"code\":\"FAIL\",\"label\":\"Chưa đạt (Dưới 70%)\",\"minScore\":0,\"maxScore\":69.9,\"descriptor\":\"Chưa đạt ngưỡng 70% của Kanken cấp 7–5.\"},{\"code\":\"PASS\",\"label\":\"Đạt chuẩn Kanken (≥ 70%)\",\"minScore\":70,\"maxScore\":100,\"descriptor\":\"Đạt ngưỡng chuẩn Kanken cấp 7–5.\"}]", 13, null }
                });

            migrationBuilder.InsertData(
                table: "CertificateSections",
                columns: new[] { "Id", "CertificationLevelId", "Code", "CreatedBy", "CreatedDate", "Description", "DurationMinutes", "IsDeleted", "MaxScore", "ModifiedBy", "ModifiedDate", "Name", "PassingScore", "SortOrder" },
                values: new object[,]
                {
                    { 1001, 101, "JSST_LV1_3_WARMUP", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chào hỏi, giới thiệu bản thân và trả lời câu hỏi ngắn khởi động.", 3, false, 20, null, null, "Khởi động & Giới thiệu (Warm-up)", 8, 1 },
                    { 1002, 101, "JSST_LV1_3_PICTURE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Quan sát và miêu tả rõ ràng sự vật, hành động và bối cảnh.", 3, false, 20, null, null, "Miêu tả tranh & tình huống", 8, 2 },
                    { 1003, 101, "JSST_LV1_3_ROLEPLAY", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Xử lý hội thoại đóng vai trong tình huống đời sống hoặc công việc.", 3, false, 20, null, null, "Nhập vai giao tiếp (Role-play)", 8, 3 },
                    { 1004, 101, "JSST_LV1_3_OPINION", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Nêu quan điểm, so sánh và đưa ra lý do thuyết phục.", 3, false, 20, null, null, "Trình bày quan điểm & Giải thích", 8, 4 },
                    { 1005, 101, "JSST_LV1_3_WORKPLACE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Ứng biến tình huống phát sinh nơi công sở và sử dụng kính ngữ phù hợp.", 3, false, 20, null, null, "Xử lý tình huống nâng cao & Công việc", 8, 5 },
                    { 1006, 102, "JSST_LV4_6_WARMUP", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chào hỏi, giới thiệu bản thân và trả lời câu hỏi ngắn khởi động.", 3, false, 20, null, null, "Khởi động & Giới thiệu (Warm-up)", 10, 1 },
                    { 1007, 102, "JSST_LV4_6_PICTURE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Quan sát và miêu tả rõ ràng sự vật, hành động và bối cảnh.", 3, false, 20, null, null, "Miêu tả tranh & tình huống", 10, 2 },
                    { 1008, 102, "JSST_LV4_6_ROLEPLAY", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Xử lý hội thoại đóng vai trong tình huống đời sống hoặc công việc.", 3, false, 20, null, null, "Nhập vai giao tiếp (Role-play)", 10, 3 },
                    { 1009, 102, "JSST_LV4_6_OPINION", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Nêu quan điểm, so sánh và đưa ra lý do thuyết phục.", 3, false, 20, null, null, "Trình bày quan điểm & Giải thích", 10, 4 },
                    { 1010, 102, "JSST_LV4_6_WORKPLACE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Ứng biến tình huống phát sinh nơi công sở và sử dụng kính ngữ phù hợp.", 3, false, 20, null, null, "Xử lý tình huống nâng cao & Công việc", 10, 5 },
                    { 1011, 103, "JSST_LV7_8_WARMUP", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chào hỏi, giới thiệu bản thân và trả lời câu hỏi ngắn khởi động.", 3, false, 20, null, null, "Khởi động & Giới thiệu (Warm-up)", 12, 1 },
                    { 1012, 103, "JSST_LV7_8_PICTURE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Quan sát và miêu tả rõ ràng sự vật, hành động và bối cảnh.", 3, false, 20, null, null, "Miêu tả tranh & tình huống", 12, 2 },
                    { 1013, 103, "JSST_LV7_8_ROLEPLAY", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Xử lý hội thoại đóng vai trong tình huống đời sống hoặc công việc.", 3, false, 20, null, null, "Nhập vai giao tiếp (Role-play)", 12, 3 },
                    { 1014, 103, "JSST_LV7_8_OPINION", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Nêu quan điểm, so sánh và đưa ra lý do thuyết phục.", 3, false, 20, null, null, "Trình bày quan điểm & Giải thích", 12, 4 },
                    { 1015, 103, "JSST_LV7_8_WORKPLACE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Ứng biến tình huống phát sinh nơi công sở và sử dụng kính ngữ phù hợp.", 3, false, 20, null, null, "Xử lý tình huống nâng cao & Công việc", 12, 5 },
                    { 1016, 104, "JSST_LV9_10_WARMUP", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chào hỏi, giới thiệu bản thân và trả lời câu hỏi ngắn khởi động.", 3, false, 20, null, null, "Khởi động & Giới thiệu (Warm-up)", 14, 1 },
                    { 1017, 104, "JSST_LV9_10_PICTURE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Quan sát và miêu tả rõ ràng sự vật, hành động và bối cảnh.", 3, false, 20, null, null, "Miêu tả tranh & tình huống", 14, 2 },
                    { 1018, 104, "JSST_LV9_10_ROLEPLAY", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Xử lý hội thoại đóng vai trong tình huống đời sống hoặc công việc.", 3, false, 20, null, null, "Nhập vai giao tiếp (Role-play)", 14, 3 },
                    { 1019, 104, "JSST_LV9_10_OPINION", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Nêu quan điểm, so sánh và đưa ra lý do thuyết phục.", 3, false, 20, null, null, "Trình bày quan điểm & Giải thích", 14, 4 },
                    { 1020, 104, "JSST_LV9_10_WORKPLACE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Ứng biến tình huống phát sinh nơi công sở và sử dụng kính ngữ phù hợp.", 3, false, 20, null, null, "Xử lý tình huống nâng cao & Công việc", 14, 5 },
                    { 2001, 201, "KANKEN_10KYU_READING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Đọc chính xác âm On/Kun của chữ Hán trong câu.", 8, false, 30, null, null, "Đọc chữ Hán (読み)", 0, 1 },
                    { 2002, 201, "KANKEN_10KYU_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chuyển hiragana sang chữ Hán và điền đúng okurigana.", 10, false, 40, null, null, "Viết chữ Hán & Okurigana (書き取り・送り仮名)", 0, 2 },
                    { 2003, 201, "KANKEN_10KYU_RADICAL_STROKE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Nhận diện bộ thủ, số nét và thứ tự nét chuẩn của Kanji.", 8, false, 30, null, null, "Bộ thủ & Thứ tự nét (部首・筆順)", 0, 3 },
                    { 2004, 201, "KANKEN_10KYU_COMPOUND", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Hoàn thành từ ghép Kanji, phân biệt đồng âm và trái nghĩa.", 7, false, 25, null, null, "Từ ghép, Đồng âm & Trái nghĩa (熟語・対義語)", 0, 4 },
                    { 2005, 201, "KANKEN_10KYU_SENTENCE_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Vận dụng chữ Hán đúng nghĩa và ngữ cảnh trong câu hoàn chỉnh.", 7, false, 25, null, null, "Viết câu ứng dụng chữ Hán (文章作成)", 0, 5 },
                    { 2006, 202, "KANKEN_9KYU_READING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Đọc chính xác âm On/Kun của chữ Hán trong câu.", 8, false, 30, null, null, "Đọc chữ Hán (読み)", 0, 1 },
                    { 2007, 202, "KANKEN_9KYU_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chuyển hiragana sang chữ Hán và điền đúng okurigana.", 10, false, 40, null, null, "Viết chữ Hán & Okurigana (書き取り・送り仮名)", 0, 2 },
                    { 2008, 202, "KANKEN_9KYU_RADICAL_STROKE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Nhận diện bộ thủ, số nét và thứ tự nét chuẩn của Kanji.", 8, false, 30, null, null, "Bộ thủ & Thứ tự nét (部首・筆順)", 0, 3 },
                    { 2009, 202, "KANKEN_9KYU_COMPOUND", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Hoàn thành từ ghép Kanji, phân biệt đồng âm và trái nghĩa.", 7, false, 25, null, null, "Từ ghép, Đồng âm & Trái nghĩa (熟語・対義語)", 0, 4 },
                    { 2010, 202, "KANKEN_9KYU_SENTENCE_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Vận dụng chữ Hán đúng nghĩa và ngữ cảnh trong câu hoàn chỉnh.", 7, false, 25, null, null, "Viết câu ứng dụng chữ Hán (文章作成)", 0, 5 },
                    { 2011, 203, "KANKEN_8KYU_READING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Đọc chính xác âm On/Kun của chữ Hán trong câu.", 12, false, 40, null, null, "Đọc chữ Hán (読み)", 0, 1 },
                    { 2012, 203, "KANKEN_8KYU_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chuyển hiragana sang chữ Hán và điền đúng okurigana.", 15, false, 50, null, null, "Viết chữ Hán & Okurigana (書き取り・送り仮名)", 0, 2 },
                    { 2013, 203, "KANKEN_8KYU_RADICAL_STROKE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Nhận diện bộ thủ, số nét và thứ tự nét chuẩn của Kanji.", 11, false, 35, null, null, "Bộ thủ & Thứ tự nét (部首・筆順)", 0, 3 },
                    { 2014, 203, "KANKEN_8KYU_COMPOUND", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Hoàn thành từ ghép Kanji, phân biệt đồng âm và trái nghĩa.", 12, false, 40, null, null, "Từ ghép, Đồng âm & Trái nghĩa (熟語・対義語)", 0, 4 },
                    { 2015, 203, "KANKEN_8KYU_SENTENCE_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Vận dụng chữ Hán đúng nghĩa và ngữ cảnh trong câu hoàn chỉnh.", 10, false, 35, null, null, "Viết câu ứng dụng chữ Hán (文章作成)", 0, 5 },
                    { 2016, 204, "KANKEN_7KYU_READING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Đọc chính xác âm On/Kun của chữ Hán trong câu.", 12, false, 40, null, null, "Đọc chữ Hán (読み)", 0, 1 },
                    { 2017, 204, "KANKEN_7KYU_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chuyển hiragana sang chữ Hán và điền đúng okurigana.", 15, false, 50, null, null, "Viết chữ Hán & Okurigana (書き取り・送り仮名)", 0, 2 },
                    { 2018, 204, "KANKEN_7KYU_RADICAL_STROKE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Nhận diện bộ thủ, số nét và thứ tự nét chuẩn của Kanji.", 11, false, 35, null, null, "Bộ thủ & Thứ tự nét (部首・筆順)", 0, 3 },
                    { 2019, 204, "KANKEN_7KYU_COMPOUND", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Hoàn thành từ ghép Kanji, phân biệt đồng âm và trái nghĩa.", 12, false, 40, null, null, "Từ ghép, Đồng âm & Trái nghĩa (熟語・対義語)", 0, 4 },
                    { 2020, 204, "KANKEN_7KYU_SENTENCE_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Vận dụng chữ Hán đúng nghĩa và ngữ cảnh trong câu hoàn chỉnh.", 10, false, 35, null, null, "Viết câu ứng dụng chữ Hán (文章作成)", 0, 5 },
                    { 2021, 205, "KANKEN_6KYU_READING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Đọc chính xác âm On/Kun của chữ Hán trong câu.", 12, false, 40, null, null, "Đọc chữ Hán (読み)", 0, 1 },
                    { 2022, 205, "KANKEN_6KYU_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chuyển hiragana sang chữ Hán và điền đúng okurigana.", 15, false, 50, null, null, "Viết chữ Hán & Okurigana (書き取り・送り仮名)", 0, 2 },
                    { 2023, 205, "KANKEN_6KYU_RADICAL_STROKE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Nhận diện bộ thủ, số nét và thứ tự nét chuẩn của Kanji.", 11, false, 35, null, null, "Bộ thủ & Thứ tự nét (部首・筆順)", 0, 3 },
                    { 2024, 205, "KANKEN_6KYU_COMPOUND", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Hoàn thành từ ghép Kanji, phân biệt đồng âm và trái nghĩa.", 12, false, 40, null, null, "Từ ghép, Đồng âm & Trái nghĩa (熟語・対義語)", 0, 4 },
                    { 2025, 205, "KANKEN_6KYU_SENTENCE_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Vận dụng chữ Hán đúng nghĩa và ngữ cảnh trong câu hoàn chỉnh.", 10, false, 35, null, null, "Viết câu ứng dụng chữ Hán (文章作成)", 0, 5 },
                    { 2026, 206, "KANKEN_5KYU_READING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Đọc chính xác âm On/Kun của chữ Hán trong câu.", 12, false, 40, null, null, "Đọc chữ Hán (読み)", 0, 1 },
                    { 2027, 206, "KANKEN_5KYU_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chuyển hiragana sang chữ Hán và điền đúng okurigana.", 15, false, 50, null, null, "Viết chữ Hán & Okurigana (書き取り・送り仮名)", 0, 2 },
                    { 2028, 206, "KANKEN_5KYU_RADICAL_STROKE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Nhận diện bộ thủ, số nét và thứ tự nét chuẩn của Kanji.", 11, false, 35, null, null, "Bộ thủ & Thứ tự nét (部首・筆順)", 0, 3 },
                    { 2029, 206, "KANKEN_5KYU_COMPOUND", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Hoàn thành từ ghép Kanji, phân biệt đồng âm và trái nghĩa.", 12, false, 40, null, null, "Từ ghép, Đồng âm & Trái nghĩa (熟語・対義語)", 0, 4 },
                    { 2030, 206, "KANKEN_5KYU_SENTENCE_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Vận dụng chữ Hán đúng nghĩa và ngữ cảnh trong câu hoàn chỉnh.", 10, false, 35, null, null, "Viết câu ứng dụng chữ Hán (文章作成)", 0, 5 }
                });

            migrationBuilder.InsertData(
                table: "CertificateGradingCriteria",
                columns: new[] { "Id", "CertificateSectionId", "Code", "CreatedBy", "CreatedDate", "Description", "EvaluationSource", "IsDeleted", "IsRequired", "MaxScore", "ModifiedBy", "ModifiedDate", "Name", "PassingScore", "RubricId", "SortOrder", "WeightPercent" },
                values: new object[,]
                {
                    { 25, 2001, "KANKEN_10KYU_READING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Đọc chính xác âm On/Kun của chữ Hán trong câu.", "Objective", false, true, 30.0, null, null, "Đọc chữ Hán (読み)", null, 8, 1, 0 },
                    { 26, 2002, "KANKEN_10KYU_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chuyển hiragana sang Kanji chuẩn và điền đúng okurigana.", "Objective", false, true, 40.0, null, null, "Viết chữ Hán & Okurigana (書き取り・送り仮名)", null, 8, 2, 0 },
                    { 27, 2003, "KANKEN_10KYU_RADICAL_STROKE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Nhận diện bộ thủ, số nét và thứ tự nét chuẩn.", "Objective", false, true, 30.0, null, null, "Bộ thủ & Thứ tự nét (部首・筆順)", null, 8, 3, 0 },
                    { 28, 2004, "KANKEN_10KYU_COMPOUND", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Hoàn thành từ ghép Kanji, phân biệt từ đồng âm và từ trái nghĩa.", "Objective", false, true, 25.0, null, null, "Từ ghép, Đồng âm & Trái nghĩa (熟語・対義語)", null, 8, 4, 0 },
                    { 29, 2005, "KANKEN_10KYU_SENTENCE_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Vận dụng chữ Hán đúng nghĩa và ngữ cảnh trong câu hoàn chỉnh.", "Text", false, true, 25.0, null, null, "Viết câu ứng dụng chữ Hán (文章作成)", null, 8, 5, 0 },
                    { 30, 2006, "KANKEN_9KYU_READING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Đọc chính xác âm On/Kun của chữ Hán trong câu.", "Objective", false, true, 30.0, null, null, "Đọc chữ Hán (読み)", null, 9, 1, 0 },
                    { 31, 2007, "KANKEN_9KYU_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chuyển hiragana sang Kanji chuẩn và điền đúng okurigana.", "Objective", false, true, 40.0, null, null, "Viết chữ Hán & Okurigana (書き取り・送り仮名)", null, 9, 2, 0 },
                    { 32, 2008, "KANKEN_9KYU_RADICAL_STROKE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Nhận diện bộ thủ, số nét và thứ tự nét chuẩn.", "Objective", false, true, 30.0, null, null, "Bộ thủ & Thứ tự nét (部首・筆順)", null, 9, 3, 0 },
                    { 33, 2009, "KANKEN_9KYU_COMPOUND", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Hoàn thành từ ghép Kanji, phân biệt từ đồng âm và từ trái nghĩa.", "Objective", false, true, 25.0, null, null, "Từ ghép, Đồng âm & Trái nghĩa (熟語・対義語)", null, 9, 4, 0 },
                    { 34, 2010, "KANKEN_9KYU_SENTENCE_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Vận dụng chữ Hán đúng nghĩa và ngữ cảnh trong câu hoàn chỉnh.", "Text", false, true, 25.0, null, null, "Viết câu ứng dụng chữ Hán (文章作成)", null, 9, 5, 0 },
                    { 35, 2011, "KANKEN_8KYU_READING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Đọc chính xác âm On/Kun của chữ Hán trong câu.", "Objective", false, true, 40.0, null, null, "Đọc chữ Hán (読み)", null, 10, 1, 0 },
                    { 36, 2012, "KANKEN_8KYU_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chuyển hiragana sang Kanji chuẩn và điền đúng okurigana.", "Objective", false, true, 50.0, null, null, "Viết chữ Hán & Okurigana (書き取り・送り仮名)", null, 10, 2, 0 },
                    { 37, 2013, "KANKEN_8KYU_RADICAL_STROKE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Nhận diện bộ thủ, số nét và thứ tự nét chuẩn.", "Objective", false, true, 35.0, null, null, "Bộ thủ & Thứ tự nét (部首・筆順)", null, 10, 3, 0 },
                    { 38, 2014, "KANKEN_8KYU_COMPOUND", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Hoàn thành từ ghép Kanji, phân biệt từ đồng âm và từ trái nghĩa.", "Objective", false, true, 40.0, null, null, "Từ ghép, Đồng âm & Trái nghĩa (熟語・対義語)", null, 10, 4, 0 },
                    { 39, 2015, "KANKEN_8KYU_SENTENCE_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Vận dụng chữ Hán đúng nghĩa và ngữ cảnh trong câu hoàn chỉnh.", "Text", false, true, 35.0, null, null, "Viết câu ứng dụng chữ Hán (文章作成)", null, 10, 5, 0 },
                    { 40, 2016, "KANKEN_7KYU_READING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Đọc chính xác âm On/Kun của chữ Hán trong câu.", "Objective", false, true, 40.0, null, null, "Đọc chữ Hán (読み)", null, 11, 1, 0 },
                    { 41, 2017, "KANKEN_7KYU_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chuyển hiragana sang Kanji chuẩn và điền đúng okurigana.", "Objective", false, true, 50.0, null, null, "Viết chữ Hán & Okurigana (書き取り・送り仮名)", null, 11, 2, 0 },
                    { 42, 2018, "KANKEN_7KYU_RADICAL_STROKE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Nhận diện bộ thủ, số nét và thứ tự nét chuẩn.", "Objective", false, true, 35.0, null, null, "Bộ thủ & Thứ tự nét (部首・筆順)", null, 11, 3, 0 },
                    { 43, 2019, "KANKEN_7KYU_COMPOUND", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Hoàn thành từ ghép Kanji, phân biệt từ đồng âm và từ trái nghĩa.", "Objective", false, true, 40.0, null, null, "Từ ghép, Đồng âm & Trái nghĩa (熟語・対義語)", null, 11, 4, 0 },
                    { 44, 2020, "KANKEN_7KYU_SENTENCE_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Vận dụng chữ Hán đúng nghĩa và ngữ cảnh trong câu hoàn chỉnh.", "Text", false, true, 35.0, null, null, "Viết câu ứng dụng chữ Hán (文章作成)", null, 11, 5, 0 },
                    { 45, 2021, "KANKEN_6KYU_READING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Đọc chính xác âm On/Kun của chữ Hán trong câu.", "Objective", false, true, 40.0, null, null, "Đọc chữ Hán (読み)", null, 12, 1, 0 },
                    { 46, 2022, "KANKEN_6KYU_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chuyển hiragana sang Kanji chuẩn và điền đúng okurigana.", "Objective", false, true, 50.0, null, null, "Viết chữ Hán & Okurigana (書き取り・送り仮名)", null, 12, 2, 0 },
                    { 47, 2023, "KANKEN_6KYU_RADICAL_STROKE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Nhận diện bộ thủ, số nét và thứ tự nét chuẩn.", "Objective", false, true, 35.0, null, null, "Bộ thủ & Thứ tự nét (部首・筆順)", null, 12, 3, 0 },
                    { 48, 2024, "KANKEN_6KYU_COMPOUND", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Hoàn thành từ ghép Kanji, phân biệt từ đồng âm và từ trái nghĩa.", "Objective", false, true, 40.0, null, null, "Từ ghép, Đồng âm & Trái nghĩa (熟語・対義語)", null, 12, 4, 0 },
                    { 49, 2025, "KANKEN_6KYU_SENTENCE_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Vận dụng chữ Hán đúng nghĩa và ngữ cảnh trong câu hoàn chỉnh.", "Text", false, true, 35.0, null, null, "Viết câu ứng dụng chữ Hán (文章作成)", null, 12, 5, 0 },
                    { 50, 2026, "KANKEN_5KYU_READING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Đọc chính xác âm On/Kun của chữ Hán trong câu.", "Objective", false, true, 40.0, null, null, "Đọc chữ Hán (読み)", null, 13, 1, 0 },
                    { 51, 2027, "KANKEN_5KYU_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Chuyển hiragana sang Kanji chuẩn và điền đúng okurigana.", "Objective", false, true, 50.0, null, null, "Viết chữ Hán & Okurigana (書き取り・送り仮名)", null, 13, 2, 0 },
                    { 52, 2028, "KANKEN_5KYU_RADICAL_STROKE", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Nhận diện bộ thủ, số nét và thứ tự nét chuẩn.", "Objective", false, true, 35.0, null, null, "Bộ thủ & Thứ tự nét (部首・筆順)", null, 13, 3, 0 },
                    { 53, 2029, "KANKEN_5KYU_COMPOUND", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Hoàn thành từ ghép Kanji, phân biệt từ đồng âm và từ trái nghĩa.", "Objective", false, true, 40.0, null, null, "Từ ghép, Đồng âm & Trái nghĩa (熟語・対義語)", null, 13, 4, 0 },
                    { 54, 2030, "KANKEN_5KYU_SENTENCE_WRITING", null, new DateTime(2026, 12, 25, 0, 0, 0, 0, DateTimeKind.Utc), "Vận dụng chữ Hán đúng nghĩa và ngữ cảnh trong câu hoàn chỉnh.", "Text", false, true, 35.0, null, null, "Viết câu ứng dụng chữ Hán (文章作成)", null, 13, 5, 0 }
                });

            migrationBuilder.CreateIndex(
                name: "IX_GradingResults_RubricId",
                table: "GradingResults",
                column: "RubricId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificateGradingCriteria_CertificateSectionId",
                table: "CertificateGradingCriteria",
                column: "CertificateSectionId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificateGradingCriteria_RubricId_Code",
                table: "CertificateGradingCriteria",
                columns: new[] { "RubricId", "Code" },
                unique: true,
                filter: "\"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_CertificateGradingRubrics_CertificateLevelId",
                table: "CertificateGradingRubrics",
                column: "CertificateLevelId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificateGradingRubrics_CertificateTypeId_CertificateLeve~",
                table: "CertificateGradingRubrics",
                columns: new[] { "CertificateTypeId", "CertificateLevelId", "EvaluationScope", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_CertificateGradingRubrics_LanguageSkillId",
                table: "CertificateGradingRubrics",
                column: "LanguageSkillId");

            migrationBuilder.AddForeignKey(
                name: "FK_GradingResults_CertificateGradingRubrics_RubricId",
                table: "GradingResults",
                column: "RubricId",
                principalTable: "CertificateGradingRubrics",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_GradingResults_CertificateGradingRubrics_RubricId",
                table: "GradingResults");

            migrationBuilder.DropTable(
                name: "CertificateGradingCriteria");

            migrationBuilder.DropTable(
                name: "CertificateGradingRubrics");

            migrationBuilder.DropIndex(
                name: "IX_GradingResults_RubricId",
                table: "GradingResults");

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1001);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1002);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1003);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1004);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1005);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1006);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1007);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1008);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1009);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1010);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1011);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1012);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1013);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1014);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1015);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1016);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1017);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1018);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1019);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 1020);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2001);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2002);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2003);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2004);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2005);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2006);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2007);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2008);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2009);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2010);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2011);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2012);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2013);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2014);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2015);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2016);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2017);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2018);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2019);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2020);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2021);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2022);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2023);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2024);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2025);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2026);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2027);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2028);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2029);

            migrationBuilder.DeleteData(
                table: "CertificateSections",
                keyColumn: "Id",
                keyValue: 2030);

            migrationBuilder.DeleteData(
                table: "CertificateLevels",
                keyColumn: "Id",
                keyValue: 101);

            migrationBuilder.DeleteData(
                table: "CertificateLevels",
                keyColumn: "Id",
                keyValue: 102);

            migrationBuilder.DeleteData(
                table: "CertificateLevels",
                keyColumn: "Id",
                keyValue: 103);

            migrationBuilder.DeleteData(
                table: "CertificateLevels",
                keyColumn: "Id",
                keyValue: 104);

            migrationBuilder.DeleteData(
                table: "CertificateLevels",
                keyColumn: "Id",
                keyValue: 201);

            migrationBuilder.DeleteData(
                table: "CertificateLevels",
                keyColumn: "Id",
                keyValue: 202);

            migrationBuilder.DeleteData(
                table: "CertificateLevels",
                keyColumn: "Id",
                keyValue: 203);

            migrationBuilder.DeleteData(
                table: "CertificateLevels",
                keyColumn: "Id",
                keyValue: 204);

            migrationBuilder.DeleteData(
                table: "CertificateLevels",
                keyColumn: "Id",
                keyValue: 205);

            migrationBuilder.DeleteData(
                table: "CertificateLevels",
                keyColumn: "Id",
                keyValue: 206);

            migrationBuilder.DeleteData(
                table: "CertificateTypes",
                keyColumn: "Id",
                keyValue: 10);

            migrationBuilder.DeleteData(
                table: "CertificateTypes",
                keyColumn: "Id",
                keyValue: 11);

            migrationBuilder.DropColumn(
                name: "RubricId",
                table: "GradingResults");
        }
    }
}
