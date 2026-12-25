using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.CertificateCatalog;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.CertificateCatalog;
using RikiPath.Domain.Entities;

namespace RikiPath.Application.Services;

public sealed class AdminLanguageSkillService(
    IUnitOfWork uow,
    ILogger<AdminLanguageSkillService> logger) : IAdminLanguageSkillService
{
    public async Task<ApiResponse<List<LanguageSkillAdminResponse>>> GetAllAsync(bool includeArchived, CancellationToken ct)
    {
        try
        {
            var query = uow.LanguageSkills.Query().AsNoTracking();
            if (!includeArchived) query = query.Where(skill => !skill.IsDeleted);
            var rows = await query.OrderBy(skill => skill.Name).ThenBy(skill => skill.Id).ToListAsync(ct);
            return ApiResponse<List<LanguageSkillAdminResponse>>.Success(rows.Select(Map).ToList());
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            logger.LogError(ex, "Không thể tải danh mục LanguageSkill cho Admin.");
            return ApiResponse<List<LanguageSkillAdminResponse>>.Fail("Không thể tải danh mục LanguageSkill.", HttpStatusCode.InternalServerError);
        }
    }

    public async Task<ApiResponse<LanguageSkillAdminResponse>> GetByIdAsync(int id, CancellationToken ct)
    {
        if (id <= 0) return Invalid("Id LanguageSkill phải là số nguyên dương.");
        try
        {
            var row = await uow.LanguageSkills.GetByIdAsync(id, ct);
            return row is null ? ApiResponse<LanguageSkillAdminResponse>.NotFound("Không tìm thấy LanguageSkill.")
                : ApiResponse<LanguageSkillAdminResponse>.Success(Map(row));
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            logger.LogError(ex, "Không thể tải LanguageSkill {Id}.", id);
            return ApiResponse<LanguageSkillAdminResponse>.Fail("Không thể tải LanguageSkill.", HttpStatusCode.InternalServerError);
        }
    }

    public async Task<ApiResponse<LanguageSkillAdminResponse>> CreateAsync(CreateLanguageSkillRequest request, int adminId, CancellationToken ct)
    {
        var normalized = Normalize(request.Name, request.Code, request.Description);
        var error = Validate(normalized.Name, normalized.Code, normalized.Description);
        if (error is not null) return Invalid(error);
        if (await uow.LanguageSkills.AnyAsync(skill => skill.Name.ToLower() == normalized.Name.ToLower(), ct))
            return Duplicate("Tên LanguageSkill đã tồn tại, kể cả bản ghi đã lưu trữ.");
        if (normalized.Code is not null && await uow.LanguageSkills.AnyAsync(skill => skill.Code != null && skill.Code.ToUpper() == normalized.Code, ct))
            return Duplicate("Code LanguageSkill đã tồn tại, kể cả bản ghi đã lưu trữ.");

        return await SaveMutationAsync(async token =>
        {
            var entity = new LanguageSkill
            {
                Name = normalized.Name,
                Code = normalized.Code,
                Description = normalized.Description,
                CreatedDate = DateTime.UtcNow,
                IsDeleted = false,
            };
            await uow.LanguageSkills.AddAsync(entity, token);
            await uow.SaveChangesAsync(token);
            await AdminCertificateCatalogAudit.WriteAsync(uow, adminId, "LanguageSkill", entity.Id, "Created", null, AuditView(entity), token);
            await uow.SaveChangesAsync(token);
            return ApiResponse<LanguageSkillAdminResponse>.Created(Map(entity));
        }, "Không thể tạo LanguageSkill.", ct);
    }

    public async Task<ApiResponse<LanguageSkillAdminResponse>> UpdateAsync(int id, UpdateLanguageSkillRequest request, int adminId, CancellationToken ct)
    {
        var normalized = Normalize(request.Name, request.Code, request.Description);
        var error = Validate(normalized.Name, normalized.Code, normalized.Description);
        if (error is not null) return Invalid(error);
        try
        {
            ApiResponse<LanguageSkillAdminResponse>? result = null;
            await uow.ExecuteInTransactionAsync(async token =>
            {
                var entity = await uow.LanguageSkills.GetByIdAsync(id, token);
                if (entity is null) { result = ApiResponse<LanguageSkillAdminResponse>.NotFound("Không tìm thấy LanguageSkill."); return; }
                if (await uow.LanguageSkills.AnyAsync(skill => skill.Id != id && skill.Name.ToLower() == normalized.Name.ToLower(), token))
                { result = Duplicate("Tên LanguageSkill đã tồn tại, kể cả bản ghi đã lưu trữ."); return; }
                if (normalized.Code is not null && await uow.LanguageSkills.AnyAsync(skill => skill.Id != id && skill.Code != null && skill.Code.ToUpper() == normalized.Code, token))
                { result = Duplicate("Code LanguageSkill đã tồn tại, kể cả bản ghi đã lưu trữ."); return; }

                var before = AuditView(entity);
                entity.Name = normalized.Name;
                entity.Code = normalized.Code;
                entity.Description = normalized.Description;
                entity.ModifiedDate = DateTime.UtcNow;
                uow.LanguageSkills.Update(entity);
                await uow.SaveChangesAsync(token);
                await AdminCertificateCatalogAudit.WriteAsync(uow, adminId, "LanguageSkill", entity.Id, "Updated", before, AuditView(entity), token);
                await uow.SaveChangesAsync(token);
                result = ApiResponse<LanguageSkillAdminResponse>.Success(Map(entity));
            }, ct);
            return result ?? ApiResponse<LanguageSkillAdminResponse>.Fail("Không thể cập nhật LanguageSkill.", HttpStatusCode.InternalServerError);
        }
        catch (OperationCanceledException) { throw; }
        catch (DbUpdateException) { return Duplicate("Tên, Code hoặc dữ liệu LanguageSkill đang xung đột với dữ liệu khác."); }
        catch (Exception ex)
        {
            logger.LogError(ex, "Không thể cập nhật LanguageSkill {Id}.", id);
            return ApiResponse<LanguageSkillAdminResponse>.Fail("Không thể cập nhật LanguageSkill.", HttpStatusCode.InternalServerError);
        }
    }

    public Task<ApiResponse<LanguageSkillAdminResponse>> ArchiveAsync(int id, int adminId, CancellationToken ct)
        => ChangeArchiveStateAsync(id, adminId, archived: true, ct);

    public Task<ApiResponse<LanguageSkillAdminResponse>> RestoreAsync(int id, int adminId, CancellationToken ct)
        => ChangeArchiveStateAsync(id, adminId, archived: false, ct);

    public async Task<ApiResponse<object>> DeletePermanentlyAsync(int id, int adminId, CancellationToken ct)
    {
        if (id <= 0) return ApiResponse<object>.Fail("Id LanguageSkill phải là số nguyên dương.", HttpStatusCode.BadRequest);
        try
        {
            ApiResponse<object>? result = null;
            await uow.ExecuteInTransactionAsync(async token =>
            {
                var entity = await uow.LanguageSkills.GetByIdAsync(id, token);
                if (entity is null) { result = ApiResponse<object>.NotFound("Không tìm thấy LanguageSkill."); return; }
                var before = AuditView(entity);
                uow.LanguageSkills.Remove(entity);
                await uow.SaveChangesAsync(token);
                await AdminCertificateCatalogAudit.WriteAsync(uow, adminId, "LanguageSkill", id, "Deleted", before, null, token);
                await uow.SaveChangesAsync(token);
                result = ApiResponse<object>.Success(new { id, deleted = true });
            }, ct);
            return result ?? ApiResponse<object>.Fail("Không thể xóa LanguageSkill.", HttpStatusCode.InternalServerError);
        }
        catch (OperationCanceledException) { throw; }
        catch (DbUpdateException)
        {
            return ApiResponse<object>.Fail(
                "Không thể xóa kỹ năng vì đang được sử dụng bởi bài học, câu hỏi hoặc đề thi. Bạn có thể chọn Lưu trữ thay thế.",
                HttpStatusCode.Conflict, "LANGUAGE_SKILL_IN_USE");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Không thể xóa LanguageSkill {Id}.", id);
            return ApiResponse<object>.Fail("Không thể xóa LanguageSkill.", HttpStatusCode.InternalServerError);
        }
    }

    private async Task<ApiResponse<LanguageSkillAdminResponse>> ChangeArchiveStateAsync(int id, int adminId, bool archived, CancellationToken ct)
    {
        if (id <= 0) return Invalid("Id LanguageSkill phải là số nguyên dương.");
        try
        {
            ApiResponse<LanguageSkillAdminResponse>? result = null;
            await uow.ExecuteInTransactionAsync(async token =>
            {
                var entity = await uow.LanguageSkills.GetByIdAsync(id, token);
                if (entity is null) { result = ApiResponse<LanguageSkillAdminResponse>.NotFound("Không tìm thấy LanguageSkill."); return; }
                if (entity.IsDeleted == archived) { result = ApiResponse<LanguageSkillAdminResponse>.Success(Map(entity)); return; }
                var before = AuditView(entity);
                entity.IsDeleted = archived;
                entity.ModifiedDate = DateTime.UtcNow;
                uow.LanguageSkills.Update(entity);
                await uow.SaveChangesAsync(token);
                await AdminCertificateCatalogAudit.WriteAsync(uow, adminId, "LanguageSkill", entity.Id,
                    archived ? "Archived" : "Restored", before, AuditView(entity), token);
                await uow.SaveChangesAsync(token);
                result = ApiResponse<LanguageSkillAdminResponse>.Success(Map(entity));
            }, ct);
            return result ?? ApiResponse<LanguageSkillAdminResponse>.Fail("Không thể lưu trạng thái LanguageSkill.", HttpStatusCode.InternalServerError);
        }
        catch (OperationCanceledException) { throw; }
        catch (DbUpdateException) { return Duplicate("Không thể khôi phục LanguageSkill do Tên hoặc Code đang xung đột."); }
        catch (Exception ex)
        {
            logger.LogError(ex, "Không thể thay đổi trạng thái LanguageSkill {Id}.", id);
            return ApiResponse<LanguageSkillAdminResponse>.Fail("Không thể thay đổi trạng thái LanguageSkill.", HttpStatusCode.InternalServerError);
        }
    }

    private async Task<ApiResponse<LanguageSkillAdminResponse>> SaveMutationAsync(
        Func<CancellationToken, Task<ApiResponse<LanguageSkillAdminResponse>>> operation, string message, CancellationToken ct)
    {
        try
        {
            ApiResponse<LanguageSkillAdminResponse>? result = null;
            await uow.ExecuteInTransactionAsync(async token => result = await operation(token), ct);
            return result ?? ApiResponse<LanguageSkillAdminResponse>.Fail(message, HttpStatusCode.InternalServerError);
        }
        catch (OperationCanceledException) { throw; }
        catch (DbUpdateException) { return Duplicate("Tên, Code hoặc dữ liệu LanguageSkill đang xung đột với dữ liệu khác."); }
        catch (Exception ex)
        {
            logger.LogError(ex, "{FailureMessage}", message);
            return ApiResponse<LanguageSkillAdminResponse>.Fail(message, HttpStatusCode.InternalServerError);
        }
    }

    private static (string Name, string? Code, string? Description) Normalize(string? name, string? code, string? description)
        => (name?.Trim() ?? string.Empty, string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant(),
            string.IsNullOrWhiteSpace(description) ? null : description.Trim());

    private static string? Validate(string name, string? code, string? description)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 50 || name.Any(char.IsControl)) return "Name là bắt buộc, tối đa 50 ký tự và không chứa ký tự điều khiển.";
        if (code is { Length: > 30 } || code is not null && code.Any(ch => !(ch is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_')))
            return "Code tối đa 30 ký tự, chỉ gồm chữ in hoa, số và dấu gạch dưới.";
        if (description?.Length > 500 || description?.Any(char.IsControl) == true) return "Description tối đa 500 ký tự và không chứa ký tự điều khiển.";
        return null;
    }

    private static LanguageSkillAdminResponse Map(LanguageSkill entity) => new()
    {
        Id = entity.Id, Name = entity.Name, Code = entity.Code, Description = entity.Description,
        IsArchived = entity.IsDeleted, CreatedDate = entity.CreatedDate, ModifiedDate = entity.ModifiedDate,
    };

    private static object AuditView(LanguageSkill entity) => new
    {
        entity.Id, entity.Name, entity.Code, entity.Description, entity.IsDeleted,
    };

    private static ApiResponse<LanguageSkillAdminResponse> Invalid(string message) => ApiResponse<LanguageSkillAdminResponse>.Fail(message, HttpStatusCode.BadRequest);
    private static ApiResponse<LanguageSkillAdminResponse> Duplicate(string message) => ApiResponse<LanguageSkillAdminResponse>.Fail(message, HttpStatusCode.Conflict, "LANGUAGE_SKILL_CONFLICT");
}
