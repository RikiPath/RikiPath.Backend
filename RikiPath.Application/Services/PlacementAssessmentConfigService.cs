using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.AdminConfig;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.AdminConfig;
using RikiPath.Application.Responses.PlacementTests;
using RikiPath.Domain.Entities;

namespace RikiPath.Application.Services
{
    public sealed class PlacementAssessmentConfigService(
        IUnitOfWork unitOfWork,
        ILogger<PlacementAssessmentConfigService> logger) : IPlacementAssessmentConfigService
    {
        private const int DefaultTimeLimitMinutes = 30;
        private const int DefaultMinSkillsForRadarChart = 3;
        private const int MaxTimeLimitMinutes = 240;
        private const int MaxQuestionsPerSkill = 100;
        private const int MaxPassagesPerSkill = 20;
        private const int MaxQuestionsPerPassage = 20;

        public async Task<ApiResponse<PlacementAssessmentWorkspaceResponse>> GetWorkspaceAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                var levels = await unitOfWork.CertificateLevels.Query().AsNoTracking()
                    .Include(l => l.CertificateType)
                    .Where(l => !l.IsDeleted && l.CertificateType != null && !l.CertificateType.IsDeleted && l.CertificateType.IsActive)
                    .OrderBy(l => l.CertificateType!.SortOrder)
                    .ThenBy(l => l.SortOrder)
                    .ThenBy(l => l.Id)
                    .ToListAsync(cancellationToken);

                var supportedLevels = levels
                    .Select(l => new PlacementConfigLevelOptionResponse
                    {
                        Id = l.Id,
                        Code = l.Code.Trim().ToUpperInvariant(),
                        CertificateTypeName = l.CertificateType?.Name,
                        Description = l.Description,
                        SortOrder = l.SortOrder,
                    })
                    .ToList();

                var activeSkills = await unitOfWork.LanguageSkills.Query().AsNoTracking()
                    .Where(s => !s.IsDeleted)
                    .OrderBy(s => s.Id)
                    .ToListAsync(cancellationToken);

                var availableSkills = activeSkills
                    .Select(s => new PlacementConfigSkillOptionResponse
                    {
                        Id = s.Id,
                        Name = s.Name,
                        Code = s.Code,
                        NormalizedSkillCode = NormalizeSkillCode(s),
                        DisplayLabel = ResolveDisplayLabel(s),
                        IsPassageBased = IsReadingSkill(s),
                    })
                    .ToList();

                var configs = await LoadActiveConfigsQuery()
                    .OrderBy(c => c.CertificateLevelId.HasValue ? 1 : 0)
                    .ThenBy(c => c.CertificateLevel != null ? c.CertificateLevel.SortOrder : 0)
                    .ThenBy(c => c.Id)
                    .ToListAsync(cancellationToken);

                return ApiResponse<PlacementAssessmentWorkspaceResponse>.Success(new PlacementAssessmentWorkspaceResponse
                {
                    Configs = configs.Select(MapResponse).ToList(),
                    AvailableLevels = supportedLevels,
                    AvailableSkills = availableSkills,
                });
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Không thể tải workspace cấu hình bài đánh giá năng lực.");
                return ApiResponse<PlacementAssessmentWorkspaceResponse>.Fail(
                    "Không thể tải cấu hình bài đánh giá năng lực.",
                    HttpStatusCode.InternalServerError);
            }
        }

        public async Task<ApiResponse<PlacementAssessmentConfigResponse>> GetByIdAsync(int id, CancellationToken cancellationToken = default)
        {
            if (id <= 0)
                return ApiResponse<PlacementAssessmentConfigResponse>.Fail("Id cấu hình phải là số nguyên dương.");

            try
            {
                var config = await LoadActiveConfigsQuery()
                    .FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
                return config is null
                    ? ApiResponse<PlacementAssessmentConfigResponse>.NotFound("Không tìm thấy cấu hình đánh giá năng lực.")
                    : ApiResponse<PlacementAssessmentConfigResponse>.Success(MapResponse(config));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Không thể tải cấu hình đánh giá năng lực {ConfigId}.", id);
                return ApiResponse<PlacementAssessmentConfigResponse>.Fail(
                    "Không thể tải cấu hình đánh giá năng lực.",
                    HttpStatusCode.InternalServerError);
            }
        }

        public async Task<ApiResponse<PlacementAssessmentConfigResponse>> CreateAsync(
            SavePlacementAssessmentConfigRequest request,
            int adminId,
            CancellationToken cancellationToken = default)
        {
            if (request is null)
                return ApiResponse<PlacementAssessmentConfigResponse>.Fail("Dữ liệu cấu hình không hợp lệ.");

            try
            {
                var skillCatalog = await LoadActiveSkillMapAsync(cancellationToken);
                var validation = await ValidateRequestAsync(request, existingId: null, skillCatalog, cancellationToken);
                if (validation.Error is not null)
                    return ApiResponse<PlacementAssessmentConfigResponse>.Fail(validation.Error, validation.StatusCode, validation.ErrorCode);

                PlacementAssessmentConfig created = null!;
                await unitOfWork.ExecuteInTransactionAsync(async ct =>
                {
                    var now = DateTime.UtcNow;
                    created = new PlacementAssessmentConfig
                    {
                        CertificateLevelId = request.CertificateLevelId,
                        TimeLimitMinutes = request.TimeLimitMinutes,
                        MinSkillsForRadarChart = request.MinSkillsForRadarChart,
                        IsActive = request.CertificateLevelId is null || request.IsActive,
                        CreatedDate = now,
                        ModifiedDate = now,
                        IsDeleted = false,
                        Skills = BuildSkillEntities(request.Skills, skillCatalog, now),
                    };

                    await unitOfWork.PlacementAssessmentConfigs.AddAsync(created, ct);
                    await unitOfWork.SaveChangesAsync(ct);

                    await WriteAuditAsync(adminId, created.Id, "Created", null, BuildAuditSnapshot(created), ct);
                    await unitOfWork.SaveChangesAsync(ct);
                }, cancellationToken);

                var reloaded = await LoadActiveConfigsQuery().FirstOrDefaultAsync(c => c.Id == created.Id, cancellationToken);
                return ApiResponse<PlacementAssessmentConfigResponse>.Created(MapResponse(reloaded ?? created));
            }
            catch (OperationCanceledException) { throw; }
            catch (DbUpdateException)
            {
                return ApiResponse<PlacementAssessmentConfigResponse>.Fail(
                    "Đã tồn tại cấu hình cho phạm vi cấp độ này hoặc kỹ năng bị trùng lặp.",
                    HttpStatusCode.Conflict,
                    "PLACEMENT_CONFIG_CONFLICT");
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Không thể tạo cấu hình đánh giá năng lực.");
                return ApiResponse<PlacementAssessmentConfigResponse>.Fail(
                    "Không thể tạo cấu hình đánh giá năng lực.",
                    HttpStatusCode.InternalServerError);
            }
        }

        public async Task<ApiResponse<PlacementAssessmentConfigResponse>> UpdateAsync(
            int id,
            SavePlacementAssessmentConfigRequest request,
            int adminId,
            CancellationToken cancellationToken = default)
        {
            if (id <= 0)
                return ApiResponse<PlacementAssessmentConfigResponse>.Fail("Id cấu hình phải là số nguyên dương.");
            if (request is null)
                return ApiResponse<PlacementAssessmentConfigResponse>.Fail("Dữ liệu cấu hình không hợp lệ.");

            try
            {
                var existing = await unitOfWork.PlacementAssessmentConfigs.Query()
                    .Include(c => c.Skills.Where(s => !s.IsDeleted))
                    .FirstOrDefaultAsync(c => c.Id == id && !c.IsDeleted, cancellationToken);

                if (existing is null)
                    return ApiResponse<PlacementAssessmentConfigResponse>.NotFound("Không tìm thấy cấu hình đánh giá năng lực.");

                if (existing.CertificateLevelId is null && request.CertificateLevelId.HasValue)
                    return ApiResponse<PlacementAssessmentConfigResponse>.Fail(
                        "Không thể đổi cấu hình mặc định chung sang cấu hình riêng theo cấp độ.",
                        HttpStatusCode.BadRequest,
                        "PLACEMENT_DEFAULT_SCOPE_LOCKED");

                if (existing.CertificateLevelId is null && !request.IsActive)
                    return ApiResponse<PlacementAssessmentConfigResponse>.Fail(
                        "Cấu hình mặc định toàn hệ thống phải luôn ở trạng thái hoạt động.",
                        HttpStatusCode.BadRequest,
                        "PLACEMENT_DEFAULT_MUST_BE_ACTIVE");

                var skillCatalog = await LoadActiveSkillMapAsync(cancellationToken);
                var validation = await ValidateRequestAsync(request, existingId: id, skillCatalog, cancellationToken);
                if (validation.Error is not null)
                    return ApiResponse<PlacementAssessmentConfigResponse>.Fail(validation.Error, validation.StatusCode, validation.ErrorCode);

                await unitOfWork.ExecuteInTransactionAsync(async ct =>
                {
                    var before = BuildAuditSnapshot(existing);
                    var now = DateTime.UtcNow;

                    existing.CertificateLevelId = request.CertificateLevelId;
                    existing.TimeLimitMinutes = request.TimeLimitMinutes;
                    existing.MinSkillsForRadarChart = request.MinSkillsForRadarChart;
                    existing.IsActive = existing.CertificateLevelId is null || request.IsActive;
                    existing.ModifiedDate = now;

                    var incomingBySkillId = request.Skills.ToDictionary(s => s.LanguageSkillId);
                    var existingBySkillId = existing.Skills.Where(s => !s.IsDeleted).ToDictionary(s => s.LanguageSkillId);

                    foreach (var oldSkill in existingBySkillId.Values)
                    {
                        if (!incomingBySkillId.ContainsKey(oldSkill.LanguageSkillId))
                        {
                            oldSkill.IsDeleted = true;
                            oldSkill.ModifiedDate = now;
                        }
                    }

                    foreach (var incoming in request.Skills)
                    {
                        var normalized = NormalizeSkillPayload(incoming, skillCatalog[incoming.LanguageSkillId]);
                        if (existingBySkillId.TryGetValue(incoming.LanguageSkillId, out var current))
                        {
                            current.IncludeInAssessment = normalized.IncludeInAssessment;
                            current.QuestionCount = normalized.QuestionCount;
                            current.PassageCount = normalized.PassageCount;
                            current.QuestionsPerPassage = normalized.QuestionsPerPassage;
                            current.IsOptional = normalized.IsOptional;
                            current.MinimumQuestionsRequired = normalized.MinimumQuestionsRequired;
                            current.MinimumScorePercent = normalized.MinimumScorePercent;
                            current.AssessmentOrder = normalized.AssessmentOrder;
                            current.ShowOnResultChart = normalized.ShowOnResultChart;
                            current.ShowAsZeroWhenMissing = normalized.ShowAsZeroWhenMissing;
                            current.ChartDisplayOrder = normalized.ChartDisplayOrder;
                            current.ModifiedDate = now;
                        }
                        else
                        {
                            existing.Skills.Add(new PlacementAssessmentSkillConfig
                            {
                                PlacementAssessmentConfigId = existing.Id,
                                LanguageSkillId = incoming.LanguageSkillId,
                                IncludeInAssessment = normalized.IncludeInAssessment,
                                QuestionCount = normalized.QuestionCount,
                                PassageCount = normalized.PassageCount,
                                QuestionsPerPassage = normalized.QuestionsPerPassage,
                                IsOptional = normalized.IsOptional,
                                MinimumQuestionsRequired = normalized.MinimumQuestionsRequired,
                                MinimumScorePercent = normalized.MinimumScorePercent,
                                AssessmentOrder = normalized.AssessmentOrder,
                                ShowOnResultChart = normalized.ShowOnResultChart,
                                ShowAsZeroWhenMissing = normalized.ShowAsZeroWhenMissing,
                                ChartDisplayOrder = normalized.ChartDisplayOrder,
                                CreatedDate = now,
                                ModifiedDate = now,
                                IsDeleted = false,
                            });
                        }
                    }

                    unitOfWork.PlacementAssessmentConfigs.Update(existing);
                    await unitOfWork.SaveChangesAsync(ct);

                    await WriteAuditAsync(adminId, existing.Id, "Updated", before, BuildAuditSnapshot(existing), ct);
                    await unitOfWork.SaveChangesAsync(ct);
                }, cancellationToken);

                var reloaded = await LoadActiveConfigsQuery().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
                return ApiResponse<PlacementAssessmentConfigResponse>.Success(MapResponse(reloaded ?? existing));
            }
            catch (OperationCanceledException) { throw; }
            catch (DbUpdateException)
            {
                return ApiResponse<PlacementAssessmentConfigResponse>.Fail(
                    "Cấu hình trùng phạm vi cấp độ hoặc trùng kỹ năng.",
                    HttpStatusCode.Conflict,
                    "PLACEMENT_CONFIG_CONFLICT");
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Không thể cập nhật cấu hình đánh giá năng lực {ConfigId}.", id);
                return ApiResponse<PlacementAssessmentConfigResponse>.Fail(
                    "Không thể cập nhật cấu hình đánh giá năng lực.",
                    HttpStatusCode.InternalServerError);
            }
        }

        public async Task<ApiResponse<object>> DeleteAsync(int id, int adminId, CancellationToken cancellationToken = default)
        {
            if (id <= 0)
                return ApiResponse<object>.Fail("Id cấu hình phải là số nguyên dương.");

            try
            {
                var existing = await unitOfWork.PlacementAssessmentConfigs.Query()
                    .Include(c => c.Skills.Where(s => !s.IsDeleted))
                    .FirstOrDefaultAsync(c => c.Id == id && !c.IsDeleted, cancellationToken);

                if (existing is null)
                    return ApiResponse<object>.NotFound("Không tìm thấy cấu hình đánh giá năng lực.");

                if (existing.CertificateLevelId is null)
                    return ApiResponse<object>.Fail(
                        "Không thể xóa cấu hình mặc định toàn hệ thống.",
                        HttpStatusCode.BadRequest,
                        "PLACEMENT_DEFAULT_DELETE_FORBIDDEN");

                await unitOfWork.ExecuteInTransactionAsync(async ct =>
                {
                    var before = BuildAuditSnapshot(existing);
                    var now = DateTime.UtcNow;
                    existing.IsDeleted = true;
                    existing.IsActive = false;
                    existing.ModifiedDate = now;
                    foreach (var skill in existing.Skills)
                    {
                        skill.IsDeleted = true;
                        skill.ModifiedDate = now;
                    }

                    unitOfWork.PlacementAssessmentConfigs.Update(existing);
                    await WriteAuditAsync(adminId, existing.Id, "Deleted", before, null, ct);
                    await unitOfWork.SaveChangesAsync(ct);
                }, cancellationToken);

                return ApiResponse<object>.Success(new { id, deleted = true });
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Không thể xóa cấu hình đánh giá năng lực {ConfigId}.", id);
                return ApiResponse<object>.Fail(
                    "Không thể xóa cấu hình đánh giá năng lực.",
                    HttpStatusCode.InternalServerError);
            }
        }

        public async Task<EffectivePlacementAssessmentConfig> ResolveEffectiveConfigAsync(
            int? certificateLevelId,
            CancellationToken cancellationToken = default)
        {
            PlacementAssessmentConfig? resolved = null;

            if (unitOfWork.PlacementAssessmentConfigs is not null)
            {
                if (certificateLevelId is > 0)
                {
                    resolved = await LoadActiveConfigsQuery()
                        .FirstOrDefaultAsync(
                            c => c.CertificateLevelId == certificateLevelId && c.IsActive,
                            cancellationToken);
                }

                resolved ??= await LoadActiveConfigsQuery()
                    .FirstOrDefaultAsync(
                        c => c.CertificateLevelId == null && c.IsActive,
                        cancellationToken);
            }

            if (resolved is not null)
            {
                var activeSkills = resolved.Skills
                    .Where(s => !s.IsDeleted && s.LanguageSkill is not null && !s.LanguageSkill.IsDeleted)
                    .OrderBy(s => s.AssessmentOrder)
                    .ThenBy(s => s.Id)
                    .Select(s => new EffectivePlacementSkillRule
                    {
                        LanguageSkillId = s.LanguageSkillId,
                        LanguageSkillName = s.LanguageSkill.Name,
                        LanguageSkillCode = s.LanguageSkill.Code,
                        NormalizedSkillCode = NormalizeSkillCode(s.LanguageSkill),
                        DisplayLabel = ResolveDisplayLabel(s.LanguageSkill),
                        IsPassageBased = IsReadingSkill(s.LanguageSkill) || (s.PassageCount.HasValue && s.QuestionsPerPassage.HasValue),
                        IncludeInAssessment = s.IncludeInAssessment,
                        QuestionCount = s.QuestionCount,
                        PassageCount = s.PassageCount,
                        QuestionsPerPassage = s.QuestionsPerPassage,
                        IsOptional = s.IsOptional,
                        MinimumQuestionsRequired = s.MinimumQuestionsRequired,
                        MinimumScorePercent = s.MinimumScorePercent,
                        AssessmentOrder = s.AssessmentOrder,
                        ShowOnResultChart = s.ShowOnResultChart,
                        ShowAsZeroWhenMissing = s.ShowAsZeroWhenMissing,
                        ChartDisplayOrder = s.ChartDisplayOrder,
                    })
                    .ToList();

                if (activeSkills.Count > 0)
                {
                    return new EffectivePlacementAssessmentConfig
                    {
                        ConfigId = resolved.Id,
                        CertificateLevelId = resolved.CertificateLevelId,
                        TimeLimitMinutes = resolved.TimeLimitMinutes > 0 ? resolved.TimeLimitMinutes : DefaultTimeLimitMinutes,
                        MinSkillsForRadarChart = resolved.MinSkillsForRadarChart >= 3 ? resolved.MinSkillsForRadarChart : DefaultMinSkillsForRadarChart,
                        Skills = activeSkills,
                    };
                }
            }

            return BuildFallbackEffectiveConfig();
        }

        public PlacementResultChartConfigResponse BuildChartConfigResponse(EffectivePlacementAssessmentConfig config)
        {
            var skills = (config?.Skills ?? [])
                .Where(s => s.ShowOnResultChart)
                .OrderBy(s => s.ChartDisplayOrder)
                .ThenBy(s => s.AssessmentOrder)
                .ThenBy(s => s.LanguageSkillId)
                .Select(s => new PlacementResultChartSkillItemResponse
                {
                    LanguageSkillId = s.LanguageSkillId,
                    SkillCode = s.NormalizedSkillCode,
                    Label = s.DisplayLabel,
                    DisplayOrder = s.ChartDisplayOrder,
                    ShowAsZeroWhenMissing = s.ShowAsZeroWhenMissing,
                })
                .ToList();

            return new PlacementResultChartConfigResponse
            {
                AppliedConfigId = config?.ConfigId,
                MinSkillsForRadarChart = config?.MinSkillsForRadarChart >= 3
                    ? config.MinSkillsForRadarChart
                    : DefaultMinSkillsForRadarChart,
                Skills = skills,
            };
        }

        private IQueryable<PlacementAssessmentConfig> LoadActiveConfigsQuery()
            => unitOfWork.PlacementAssessmentConfigs.Query()
                .AsNoTracking()
                .Where(c => !c.IsDeleted)
                .Include(c => c.CertificateLevel)
                .Include(c => c.Skills.Where(s => !s.IsDeleted))
                    .ThenInclude(s => s.LanguageSkill);

        private async Task<Dictionary<int, LanguageSkill>> LoadActiveSkillMapAsync(CancellationToken cancellationToken)
        {
            var list = await unitOfWork.LanguageSkills.Query().AsNoTracking()
                .Where(s => !s.IsDeleted)
                .ToListAsync(cancellationToken);
            return list.ToDictionary(s => s.Id);
        }

        private async Task<(string? Error, HttpStatusCode StatusCode, string? ErrorCode)> ValidateRequestAsync(
            SavePlacementAssessmentConfigRequest request,
            int? existingId,
            Dictionary<int, LanguageSkill> skillCatalog,
            CancellationToken cancellationToken)
        {
            if (request.TimeLimitMinutes < 1 || request.TimeLimitMinutes > MaxTimeLimitMinutes)
                return ($"Thời gian làm bài phải từ 1 đến {MaxTimeLimitMinutes} phút.", HttpStatusCode.BadRequest, "PLACEMENT_TIME_LIMIT_INVALID");

            if (request.MinSkillsForRadarChart < 3 || request.MinSkillsForRadarChart > 20)
                return ("Số kỹ năng tối thiểu để hiển thị biểu đồ Radar phải từ 3 đến 20.", HttpStatusCode.BadRequest, "PLACEMENT_RADAR_MIN_INVALID");

            if (request.CertificateLevelId.HasValue)
            {
                if (request.CertificateLevelId.Value <= 0)
                    return ("Cấp độ JLPT không hợp lệ.", HttpStatusCode.BadRequest, "PLACEMENT_LEVEL_INVALID");

                var level = await unitOfWork.CertificateLevels.GetActiveByIdAsync(request.CertificateLevelId.Value, cancellationToken);
                if (level is null)
                    return ("Cấp độ không tồn tại hoặc đang ngừng hoạt động.", HttpStatusCode.BadRequest, "PLACEMENT_LEVEL_UNSUPPORTED");

                var duplicateLevel = await unitOfWork.PlacementAssessmentConfigs.AnyAsync(
                    c => !c.IsDeleted
                        && c.CertificateLevelId == request.CertificateLevelId.Value
                        && (!existingId.HasValue || c.Id != existingId.Value),
                    cancellationToken);
                if (duplicateLevel)
                    return ($"Cấp độ {level.Code} đã có cấu hình riêng. Hãy chỉnh sửa cấu hình hiện có.", HttpStatusCode.Conflict, "PLACEMENT_LEVEL_CONFIG_EXISTS");
            }
            else
            {
                var duplicateDefault = await unitOfWork.PlacementAssessmentConfigs.AnyAsync(
                    c => !c.IsDeleted
                        && c.CertificateLevelId == null
                        && (!existingId.HasValue || c.Id != existingId.Value),
                    cancellationToken);
                if (duplicateDefault)
                    return ("Đã tồn tại cấu hình mặc định toàn hệ thống.", HttpStatusCode.Conflict, "PLACEMENT_DEFAULT_CONFIG_EXISTS");
            }

            if (request.Skills is null || request.Skills.Count == 0)
                return ("Cần cấu hình ít nhất một kỹ năng.", HttpStatusCode.BadRequest, "PLACEMENT_SKILLS_REQUIRED");

            var seenSkillIds = new HashSet<int>();
            var includedCount = 0;
            var chartCount = 0;

            foreach (var item in request.Skills)
            {
                if (item is null || item.LanguageSkillId <= 0 || !skillCatalog.TryGetValue(item.LanguageSkillId, out var masterSkill))
                    return ("Danh sách chứa kỹ năng không tồn tại hoặc đã bị lưu trữ.", HttpStatusCode.BadRequest, "PLACEMENT_SKILL_NOT_FOUND");

                if (!seenSkillIds.Add(item.LanguageSkillId))
                    return ($"Kỹ năng '{masterSkill.Name}' bị lặp trong cấu hình.", HttpStatusCode.BadRequest, "PLACEMENT_SKILL_DUPLICATE");

                if (item.AssessmentOrder < 1 || item.ChartDisplayOrder < 1)
                    return ($"Thứ tự hiển thị của kỹ năng '{masterSkill.Name}' phải lớn hơn hoặc bằng 1.", HttpStatusCode.BadRequest, "PLACEMENT_SKILL_ORDER_INVALID");

                if (!double.IsFinite(item.MinimumScorePercent) || item.MinimumScorePercent is < 0 or > 100)
                    return ($"Điểm tối thiểu của kỹ năng '{masterSkill.Name}' phải từ 0 đến 100%.", HttpStatusCode.BadRequest, "PLACEMENT_MIN_SCORE_INVALID");

                if (item.ShowOnResultChart)
                    chartCount++;

                if (!item.IncludeInAssessment)
                {
                    if (item.QuestionCount < 0)
                        return ($"Số câu hỏi của kỹ năng '{masterSkill.Name}' không được âm.", HttpStatusCode.BadRequest, "PLACEMENT_QUESTION_COUNT_INVALID");
                    continue;
                }

                includedCount++;
                var isPassageSkill = IsReadingSkill(masterSkill) || item.PassageCount.HasValue || item.QuestionsPerPassage.HasValue;
                int effectiveCount;
                if (isPassageSkill)
                {
                    if (!item.PassageCount.HasValue || !item.QuestionsPerPassage.HasValue)
                        return ($"Kỹ năng đọc theo đoạn văn '{masterSkill.Name}' cần nhập đầy đủ số đoạn đọc và số câu mỗi đoạn.", HttpStatusCode.BadRequest, "PLACEMENT_PASSAGE_CONFIG_REQUIRED");
                    if (item.PassageCount.Value < 1 || item.PassageCount.Value > MaxPassagesPerSkill)
                        return ($"Số đoạn đọc của kỹ năng '{masterSkill.Name}' phải từ 1 đến {MaxPassagesPerSkill}.", HttpStatusCode.BadRequest, "PLACEMENT_PASSAGE_COUNT_INVALID");
                    if (item.QuestionsPerPassage.Value < 1 || item.QuestionsPerPassage.Value > MaxQuestionsPerPassage)
                        return ($"Số câu mỗi đoạn đọc của kỹ năng '{masterSkill.Name}' phải từ 1 đến {MaxQuestionsPerPassage}.", HttpStatusCode.BadRequest, "PLACEMENT_QUESTIONS_PER_PASSAGE_INVALID");
                    effectiveCount = item.PassageCount.Value * item.QuestionsPerPassage.Value;
                }
                else
                {
                    if (item.QuestionCount < 1 || item.QuestionCount > MaxQuestionsPerSkill)
                        return ($"Số câu hỏi của kỹ năng '{masterSkill.Name}' phải từ 1 đến {MaxQuestionsPerSkill}.", HttpStatusCode.BadRequest, "PLACEMENT_QUESTION_COUNT_INVALID");
                    effectiveCount = item.QuestionCount;
                }

                if (item.MinimumQuestionsRequired < 0 || item.MinimumQuestionsRequired > effectiveCount)
                    return ($"Số câu tối thiểu của kỹ năng '{masterSkill.Name}' phải nằm trong khoảng 0 đến {effectiveCount}.", HttpStatusCode.BadRequest, "PLACEMENT_MIN_QUESTIONS_INVALID");

                if (item.IsOptional && item.MinimumQuestionsRequired < 1)
                    return ($"Kỹ năng tùy chọn '{masterSkill.Name}' cần số câu tối thiểu từ 1 trở lên.", HttpStatusCode.BadRequest, "PLACEMENT_OPTIONAL_MIN_INVALID");
            }

            if (includedCount == 0)
                return ("Bài đánh giá năng lực phải có ít nhất 1 kỹ năng được bật.", HttpStatusCode.BadRequest, "PLACEMENT_NO_ASSESSMENT_SKILL");

            if (chartCount == 0)
                return ("Biểu đồ kết quả phải hiển thị ít nhất 1 kỹ năng.", HttpStatusCode.BadRequest, "PLACEMENT_NO_CHART_SKILL");

            return (null, HttpStatusCode.OK, null);
        }

        private static List<PlacementAssessmentSkillConfig> BuildSkillEntities(
            List<SavePlacementAssessmentSkillConfigRequest> items,
            Dictionary<int, LanguageSkill> skillCatalog,
            DateTime now)
            => items.Select(item =>
            {
                var normalized = NormalizeSkillPayload(item, skillCatalog[item.LanguageSkillId]);
                return new PlacementAssessmentSkillConfig
                {
                    LanguageSkillId = item.LanguageSkillId,
                    IncludeInAssessment = normalized.IncludeInAssessment,
                    QuestionCount = normalized.QuestionCount,
                    PassageCount = normalized.PassageCount,
                    QuestionsPerPassage = normalized.QuestionsPerPassage,
                    IsOptional = normalized.IsOptional,
                    MinimumQuestionsRequired = normalized.MinimumQuestionsRequired,
                    MinimumScorePercent = normalized.MinimumScorePercent,
                    AssessmentOrder = normalized.AssessmentOrder,
                    ShowOnResultChart = normalized.ShowOnResultChart,
                    ShowAsZeroWhenMissing = normalized.ShowAsZeroWhenMissing,
                    ChartDisplayOrder = normalized.ChartDisplayOrder,
                    CreatedDate = now,
                    ModifiedDate = now,
                    IsDeleted = false,
                };
            }).ToList();

        private static SavePlacementAssessmentSkillConfigRequest NormalizeSkillPayload(
            SavePlacementAssessmentSkillConfigRequest item,
            LanguageSkill masterSkill)
        {
            if (!item.IncludeInAssessment)
            {
                return new SavePlacementAssessmentSkillConfigRequest
                {
                    LanguageSkillId = item.LanguageSkillId,
                    IncludeInAssessment = false,
                    QuestionCount = 0,
                    PassageCount = null,
                    QuestionsPerPassage = null,
                    IsOptional = item.IsOptional,
                    MinimumQuestionsRequired = Math.Max(0, item.MinimumQuestionsRequired),
                    MinimumScorePercent = item.MinimumScorePercent,
                    AssessmentOrder = item.AssessmentOrder,
                    ShowOnResultChart = item.ShowOnResultChart,
                    ShowAsZeroWhenMissing = item.ShowOnResultChart && item.ShowAsZeroWhenMissing,
                    ChartDisplayOrder = item.ChartDisplayOrder,
                };
            }

            var isPassage = IsReadingSkill(masterSkill) || (item.PassageCount.HasValue && item.QuestionsPerPassage.HasValue);
            var passageCount = isPassage ? item.PassageCount : null;
            var questionsPerPassage = isPassage ? item.QuestionsPerPassage : null;
            var questionCount = isPassage && passageCount.HasValue && questionsPerPassage.HasValue
                ? passageCount.Value * questionsPerPassage.Value
                : item.QuestionCount;

            return new SavePlacementAssessmentSkillConfigRequest
            {
                LanguageSkillId = item.LanguageSkillId,
                IncludeInAssessment = true,
                QuestionCount = questionCount,
                PassageCount = passageCount,
                QuestionsPerPassage = questionsPerPassage,
                IsOptional = item.IsOptional,
                MinimumQuestionsRequired = item.MinimumQuestionsRequired,
                MinimumScorePercent = item.MinimumScorePercent,
                AssessmentOrder = item.AssessmentOrder,
                ShowOnResultChart = item.ShowOnResultChart,
                ShowAsZeroWhenMissing = item.ShowOnResultChart && item.ShowAsZeroWhenMissing,
                ChartDisplayOrder = item.ChartDisplayOrder,
            };
        }

        private async Task WriteAuditAsync(
            int adminId,
            int entityId,
            string action,
            object? before,
            object? after,
            CancellationToken ct)
        {
            if (adminId <= 0 || unitOfWork.AdminAuditLogs is null) return;
            await unitOfWork.AdminAuditLogs.AddAsync(new AdminAuditLog
            {
                ActorUserId = adminId,
                EntityType = "PlacementAssessmentConfig",
                EntityId = entityId,
                Action = action,
                BeforeJson = before is null ? null : JsonSerializer.Serialize(before),
                AfterJson = after is null ? null : JsonSerializer.Serialize(after),
                CreatedAtUtc = DateTime.UtcNow,
            }, ct);
        }

        private static object BuildAuditSnapshot(PlacementAssessmentConfig config) => new
        {
            config.Id,
            config.CertificateLevelId,
            config.TimeLimitMinutes,
            config.MinSkillsForRadarChart,
            config.IsActive,
            Skills = config.Skills
                .Where(s => !s.IsDeleted)
                .OrderBy(s => s.AssessmentOrder)
                .Select(s => new
                {
                    s.LanguageSkillId,
                    s.IncludeInAssessment,
                    s.QuestionCount,
                    s.PassageCount,
                    s.QuestionsPerPassage,
                    s.IsOptional,
                    s.MinimumQuestionsRequired,
                    s.MinimumScorePercent,
                    s.AssessmentOrder,
                    s.ShowOnResultChart,
                    s.ShowAsZeroWhenMissing,
                    s.ChartDisplayOrder,
                })
                .ToList(),
        };

        private static PlacementAssessmentConfigResponse MapResponse(PlacementAssessmentConfig config)
        {
            var skills = config.Skills
                .Where(s => !s.IsDeleted && s.LanguageSkill is not null)
                .OrderBy(s => s.AssessmentOrder)
                .ThenBy(s => s.Id)
                .Select(s => new PlacementAssessmentSkillConfigResponse
                {
                    Id = s.Id,
                    LanguageSkillId = s.LanguageSkillId,
                    LanguageSkillName = s.LanguageSkill.Name,
                    LanguageSkillCode = s.LanguageSkill.Code,
                    NormalizedSkillCode = NormalizeSkillCode(s.LanguageSkill),
                    DisplayLabel = ResolveDisplayLabel(s.LanguageSkill),
                    IsPassageBased = IsReadingSkill(s.LanguageSkill) || (s.PassageCount.HasValue && s.QuestionsPerPassage.HasValue),
                    IncludeInAssessment = s.IncludeInAssessment,
                    QuestionCount = s.QuestionCount,
                    PassageCount = s.PassageCount,
                    QuestionsPerPassage = s.QuestionsPerPassage,
                    IsOptional = s.IsOptional,
                    MinimumQuestionsRequired = s.MinimumQuestionsRequired,
                    MinimumScorePercent = s.MinimumScorePercent,
                    AssessmentOrder = s.AssessmentOrder,
                    ShowOnResultChart = s.ShowOnResultChart,
                    ShowAsZeroWhenMissing = s.ShowAsZeroWhenMissing,
                    ChartDisplayOrder = s.ChartDisplayOrder,
                })
                .ToList();

            var includedSkills = skills.Where(s => s.IncludeInAssessment).ToList();

            return new PlacementAssessmentConfigResponse
            {
                Id = config.Id,
                CertificateLevelId = config.CertificateLevelId,
                CertificateLevelCode = config.CertificateLevel?.Code?.Trim().ToUpperInvariant(),
                TimeLimitMinutes = config.TimeLimitMinutes,
                MinSkillsForRadarChart = config.MinSkillsForRadarChart,
                IsActive = config.IsActive,
                AssessmentSkillCount = includedSkills.Count,
                TotalAssessmentQuestions = includedSkills.Sum(s => s.QuestionCount),
                RequiredAssessmentQuestions = includedSkills.Where(s => !s.IsOptional).Sum(s => s.QuestionCount),
                ChartSkillCount = skills.Count(s => s.ShowOnResultChart),
                CreatedDate = config.CreatedDate,
                ModifiedDate = config.ModifiedDate,
                Skills = skills,
            };
        }

        internal static string NormalizeSkillCode(LanguageSkill skill)
        {
            var classified = JlptSkillAssessmentPolicy.Classify(skill.Name, skill.Code);
            if (classified.HasValue)
                return classified.Value.ToString().ToLowerInvariant();
            return (!string.IsNullOrWhiteSpace(skill.Code) ? skill.Code : skill.Name).Trim().ToLowerInvariant();
        }

        internal static string ResolveDisplayLabel(LanguageSkill skill)
        {
            var classified = JlptSkillAssessmentPolicy.Classify(skill.Name, skill.Code);
            if (classified.HasValue)
            {
                return classified.Value switch
                {
                    JlptStudySkill.Vocabulary => "Từ vựng",
                    JlptStudySkill.Kanji => "Kanji (Hán tự)",
                    JlptStudySkill.Grammar => "Ngữ pháp",
                    JlptStudySkill.Reading => "Đọc hiểu",
                    JlptStudySkill.Listening => "Nghe hiểu",
                    _ => skill.Name,
                };
            }

            var code = (skill.Code ?? skill.Name ?? string.Empty).Trim().ToUpperInvariant();
            if (code.Contains("WRITING", StringComparison.Ordinal) || code.Contains("VIẾT", StringComparison.Ordinal))
                return "Luyện viết (Kanji)";
            if (code.Contains("SPEAKING", StringComparison.Ordinal) || code.Contains("NÓI", StringComparison.Ordinal))
                return "Nói (Speaking)";
            return skill.Name;
        }

        private static bool IsReadingSkill(LanguageSkill skill)
            => JlptSkillAssessmentPolicy.Classify(skill.Name, skill.Code) == JlptStudySkill.Reading;

        private static EffectivePlacementAssessmentConfig BuildFallbackEffectiveConfig() => new()
        {
            ConfigId = null,
            CertificateLevelId = null,
            TimeLimitMinutes = DefaultTimeLimitMinutes,
            MinSkillsForRadarChart = DefaultMinSkillsForRadarChart,
            Skills =
            [
                new EffectivePlacementSkillRule
                {
                    LanguageSkillId = 1, LanguageSkillName = "Vocabulary", LanguageSkillCode = "VOCABULARY",
                    NormalizedSkillCode = "vocabulary", DisplayLabel = "Từ vựng",
                    IncludeInAssessment = true, QuestionCount = 10, IsOptional = false, MinimumQuestionsRequired = 3,
                    AssessmentOrder = 1, ShowOnResultChart = true, ShowAsZeroWhenMissing = false, ChartDisplayOrder = 1,
                },
                new EffectivePlacementSkillRule
                {
                    LanguageSkillId = 2, LanguageSkillName = "Kanji", LanguageSkillCode = "KANJI",
                    NormalizedSkillCode = "kanji", DisplayLabel = "Kanji (Hán tự)",
                    IncludeInAssessment = true, QuestionCount = 6, IsOptional = true, MinimumQuestionsRequired = 3,
                    AssessmentOrder = 2, ShowOnResultChart = true, ShowAsZeroWhenMissing = true, ChartDisplayOrder = 2,
                },
                new EffectivePlacementSkillRule
                {
                    LanguageSkillId = 3, LanguageSkillName = "Grammar", LanguageSkillCode = "GRAMMAR",
                    NormalizedSkillCode = "grammar", DisplayLabel = "Ngữ pháp",
                    IncludeInAssessment = true, QuestionCount = 10, IsOptional = false, MinimumQuestionsRequired = 3,
                    AssessmentOrder = 3, ShowOnResultChart = true, ShowAsZeroWhenMissing = false, ChartDisplayOrder = 3,
                },
                new EffectivePlacementSkillRule
                {
                    LanguageSkillId = 5, LanguageSkillName = "Reading", LanguageSkillCode = "READING",
                    NormalizedSkillCode = "reading", DisplayLabel = "Đọc hiểu", IsPassageBased = true,
                    IncludeInAssessment = true, QuestionCount = 6, PassageCount = 2, QuestionsPerPassage = 3,
                    IsOptional = false, MinimumQuestionsRequired = 3,
                    AssessmentOrder = 4, ShowOnResultChart = true, ShowAsZeroWhenMissing = false, ChartDisplayOrder = 4,
                },
                new EffectivePlacementSkillRule
                {
                    LanguageSkillId = 4, LanguageSkillName = "Listening", LanguageSkillCode = "LISTENING",
                    NormalizedSkillCode = "listening", DisplayLabel = "Nghe hiểu",
                    IncludeInAssessment = true, QuestionCount = 6, IsOptional = false, MinimumQuestionsRequired = 3,
                    AssessmentOrder = 5, ShowOnResultChart = true, ShowAsZeroWhenMissing = false, ChartDisplayOrder = 5,
                },
            ],
        };
    }
}
