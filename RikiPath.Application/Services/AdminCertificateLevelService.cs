using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.CertificateCatalog;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.CertificateCatalog;
using RikiPath.Domain.Entities;

namespace RikiPath.Application.Services;

public sealed class AdminCertificateLevelService(
    IUnitOfWork uow,
    ILogger<AdminCertificateLevelService> logger) : IAdminCertificateLevelService
{
    public async Task<ApiResponse<List<CertificateLevelAdminResponse>>> GetAllAsync(int? certificateTypeId, bool includeArchived, CancellationToken ct)
    {
        if (certificateTypeId is <= 0) return ApiResponse<List<CertificateLevelAdminResponse>>.Fail("CertificateTypeId phải là số nguyên dương.");
        try
        {
            IQueryable<CertificateLevel> query = uow.CertificateLevels.Query().AsNoTracking().Include(level => level.CertificateType);
            if (!includeArchived) query = query.Where(level => !level.IsDeleted);
            if (certificateTypeId.HasValue) query = query.Where(level => level.CertificateTypeId == certificateTypeId.Value);
            var rows = await query.OrderBy(level => level.CertificateType.SortOrder).ThenBy(level => level.SortOrder).ThenBy(level => level.Id).ToListAsync(ct);
            return ApiResponse<List<CertificateLevelAdminResponse>>.Success(rows.Select(Map).ToList());
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            logger.LogError(ex, "Không thể tải danh mục CertificateLevel cho Admin.");
            return ApiResponse<List<CertificateLevelAdminResponse>>.Fail("Không thể tải danh mục CertificateLevel.", HttpStatusCode.InternalServerError);
        }
    }

    public async Task<ApiResponse<CertificateLevelAdminResponse>> GetByIdAsync(int id, CancellationToken ct)
    {
        if (id <= 0) return Invalid("Id CertificateLevel phải là số nguyên dương.");
        try
        {
            var row = await uow.CertificateLevels.Query().AsNoTracking().Include(level => level.CertificateType)
                .FirstOrDefaultAsync(level => level.Id == id, ct);
            return row is null ? ApiResponse<CertificateLevelAdminResponse>.NotFound("Không tìm thấy CertificateLevel.")
                : ApiResponse<CertificateLevelAdminResponse>.Success(Map(row));
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            logger.LogError(ex, "Không thể tải CertificateLevel {Id}.", id);
            return ApiResponse<CertificateLevelAdminResponse>.Fail("Không thể tải CertificateLevel.", HttpStatusCode.InternalServerError);
        }
    }

    public async Task<ApiResponse<CertificateLevelAdminResponse>> CreateAsync(CreateCertificateLevelRequest request, int adminId, CancellationToken ct)
    {
        var error = Validate(request.CertificateTypeId, request.Code, request.Description, request.SortOrder);
        if (error is not null) return Invalid(error);
        var parent = await GetActiveTypeAsync(request.CertificateTypeId, ct);
        if (parent is null) return Invalid("CertificateType không tồn tại hoặc chưa hoạt động.");
        var code = request.Code.Trim();
        if (await uow.CertificateLevels.AnyAsync(level => level.CertificateTypeId == request.CertificateTypeId && level.Code.ToUpper() == code.ToUpper(), ct))
            return Duplicate("Code đã tồn tại trong CertificateType này, kể cả cấp độ đã lưu trữ.");

        return await SaveMutationAsync(async token =>
        {
            var entity = new CertificateLevel
            {
                CertificateTypeId = request.CertificateTypeId,
                Code = code,
                Description = Normalize(request.Description),
                SortOrder = request.SortOrder,
                Revision = 1,
                CreatedDate = DateTime.UtcNow,
                IsDeleted = false,
            };
            await uow.CertificateLevels.AddAsync(entity, token);
            await uow.SaveChangesAsync(token);
            await AdminCertificateCatalogAudit.WriteAsync(uow, adminId, "CertificateLevel", entity.Id, "Created", null, AuditView(entity), token);
            await uow.SaveChangesAsync(token);
            entity.CertificateType = parent;
            return ApiResponse<CertificateLevelAdminResponse>.Created(Map(entity));
        }, "Không thể tạo CertificateLevel.", ct);
    }

    public async Task<ApiResponse<CertificateLevelAdminResponse>> UpdateAsync(int id, UpdateCertificateLevelRequest request, int adminId, CancellationToken ct)
    {
        var error = Validate(request.CertificateTypeId, request.Code, request.Description, request.SortOrder);
        if (error is not null) return Invalid(error);
        if (request.ExpectedRevision <= 0) return Invalid("ExpectedRevision phải là số nguyên dương.");
        try
        {
            ApiResponse<CertificateLevelAdminResponse>? result = null;
            await uow.ExecuteInTransactionAsync(async token =>
            {
                var entity = await uow.CertificateLevels.GetByIdAsync(id, token);
                if (entity is null) { result = ApiResponse<CertificateLevelAdminResponse>.NotFound("Không tìm thấy CertificateLevel."); return; }
                if (entity.Revision != request.ExpectedRevision) { result = RevisionConflict(); return; }
                var parent = await GetActiveTypeAsync(request.CertificateTypeId, token);
                if (parent is null) { result = Invalid("CertificateType không tồn tại hoặc chưa hoạt động."); return; }
                var code = request.Code.Trim();
                if (await uow.CertificateLevels.AnyAsync(level => level.Id != id && level.CertificateTypeId == request.CertificateTypeId
                    && level.Code.ToUpper() == code.ToUpper(), token))
                { result = Duplicate("Code đã tồn tại trong CertificateType này, kể cả cấp độ đã lưu trữ."); return; }

                var before = AuditView(entity);
                entity.CertificateTypeId = request.CertificateTypeId;
                entity.Code = code;
                entity.Description = Normalize(request.Description);
                entity.SortOrder = request.SortOrder;
                entity.Revision++;
                entity.ModifiedDate = DateTime.UtcNow;
                uow.CertificateLevels.Update(entity);
                await uow.SaveChangesAsync(token);
                await AdminCertificateCatalogAudit.WriteAsync(uow, adminId, "CertificateLevel", entity.Id, "Updated", before, AuditView(entity), token);
                await uow.SaveChangesAsync(token);
                entity.CertificateType = parent;
                result = ApiResponse<CertificateLevelAdminResponse>.Success(Map(entity));
            }, ct);
            return result ?? ApiResponse<CertificateLevelAdminResponse>.Fail("Không thể cập nhật CertificateLevel.", HttpStatusCode.InternalServerError);
        }
        catch (OperationCanceledException) { throw; }
        catch (DbUpdateConcurrencyException) { return RevisionConflict(); }
        catch (DbUpdateException) { return Duplicate("Code hoặc dữ liệu CertificateLevel đang xung đột với dữ liệu khác."); }
        catch (Exception ex)
        {
            logger.LogError(ex, "Không thể cập nhật CertificateLevel {Id}.", id);
            return ApiResponse<CertificateLevelAdminResponse>.Fail("Không thể cập nhật CertificateLevel.", HttpStatusCode.InternalServerError);
        }
    }

    public Task<ApiResponse<CertificateLevelAdminResponse>> ArchiveAsync(int id, int expectedRevision, int adminId, CancellationToken ct)
        => ChangeArchiveStateAsync(id, expectedRevision, adminId, archived: true, ct);

    public Task<ApiResponse<CertificateLevelAdminResponse>> RestoreAsync(int id, int expectedRevision, int adminId, CancellationToken ct)
        => ChangeArchiveStateAsync(id, expectedRevision, adminId, archived: false, ct);

    public async Task<ApiResponse<object>> DeletePermanentlyAsync(int id, int adminId, CancellationToken ct)
    {
        if (id <= 0) return ApiResponse<object>.Fail("Id CertificateLevel phải là số nguyên dương.", HttpStatusCode.BadRequest);
        try
        {
            ApiResponse<object>? result = null;
            await uow.ExecuteInTransactionAsync(async token =>
            {
                var entity = await uow.CertificateLevels.GetByIdAsync(id, token);
                if (entity is null) { result = ApiResponse<object>.NotFound("Không tìm thấy CertificateLevel."); return; }
                var before = AuditView(entity);
                uow.CertificateLevels.Remove(entity);
                await uow.SaveChangesAsync(token);
                await AdminCertificateCatalogAudit.WriteAsync(uow, adminId, "CertificateLevel", id, "Deleted", before, null, token);
                await uow.SaveChangesAsync(token);
                result = ApiResponse<object>.Success(new { id, deleted = true });
            }, ct);
            return result ?? ApiResponse<object>.Fail("Không thể xóa CertificateLevel.", HttpStatusCode.InternalServerError);
        }
        catch (OperationCanceledException) { throw; }
        catch (DbUpdateException)
        {
            return ApiResponse<object>.Fail(
                "Không thể xóa cấp độ vì đang được sử dụng bởi bài học, đề thi, phần thi hoặc lộ trình học. Bạn có thể chọn Lưu trữ thay thế.",
                HttpStatusCode.Conflict, "CERTIFICATE_LEVEL_IN_USE");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Không thể xóa CertificateLevel {Id}.", id);
            return ApiResponse<object>.Fail("Không thể xóa CertificateLevel.", HttpStatusCode.InternalServerError);
        }
    }

    private async Task<ApiResponse<CertificateLevelAdminResponse>> ChangeArchiveStateAsync(int id, int expectedRevision, int adminId, bool archived, CancellationToken ct)
    {
        if (id <= 0 || expectedRevision <= 0) return Invalid("Id và ExpectedRevision phải là số nguyên dương.");
        try
        {
            ApiResponse<CertificateLevelAdminResponse>? result = null;
            await uow.ExecuteInTransactionAsync(async token =>
            {
                var entity = await uow.CertificateLevels.GetByIdAsync(id, token);
                if (entity is null) { result = ApiResponse<CertificateLevelAdminResponse>.NotFound("Không tìm thấy CertificateLevel."); return; }
                if (entity.Revision != expectedRevision) { result = RevisionConflict(); return; }
                if (entity.IsDeleted == archived)
                {
                    var current = await LoadForResponseAsync(id, token);
                    result = ApiResponse<CertificateLevelAdminResponse>.Success(Map(current ?? entity));
                    return;
                }
                var parent = await GetActiveTypeAsync(entity.CertificateTypeId, token);
                if (!archived && parent is null) { result = Invalid("Hãy kích hoạt lại CertificateType trước khi khôi phục level."); return; }
                var before = AuditView(entity);
                entity.IsDeleted = archived;
                entity.Revision++;
                entity.ModifiedDate = DateTime.UtcNow;
                uow.CertificateLevels.Update(entity);
                await uow.SaveChangesAsync(token);
                await AdminCertificateCatalogAudit.WriteAsync(uow, adminId, "CertificateLevel", entity.Id,
                    archived ? "Archived" : "Restored", before, AuditView(entity), token);
                await uow.SaveChangesAsync(token);
                entity.CertificateType = parent ?? await GetTypeAsync(entity.CertificateTypeId, token) ?? new CertificateType { Name = string.Empty };
                result = ApiResponse<CertificateLevelAdminResponse>.Success(Map(entity));
            }, ct);
            return result ?? ApiResponse<CertificateLevelAdminResponse>.Fail("Không thể lưu trạng thái CertificateLevel.", HttpStatusCode.InternalServerError);
        }
        catch (OperationCanceledException) { throw; }
        catch (DbUpdateConcurrencyException) { return RevisionConflict(); }
        catch (DbUpdateException) { return Duplicate("Không thể khôi phục CertificateLevel do Code hoặc dữ liệu đang xung đột."); }
        catch (Exception ex)
        {
            logger.LogError(ex, "Không thể thay đổi trạng thái CertificateLevel {Id}.", id);
            return ApiResponse<CertificateLevelAdminResponse>.Fail("Không thể thay đổi trạng thái CertificateLevel.", HttpStatusCode.InternalServerError);
        }
    }

    private async Task<ApiResponse<CertificateLevelAdminResponse>> SaveMutationAsync(
        Func<CancellationToken, Task<ApiResponse<CertificateLevelAdminResponse>>> operation, string message, CancellationToken ct)
    {
        try
        {
            ApiResponse<CertificateLevelAdminResponse>? result = null;
            await uow.ExecuteInTransactionAsync(async token => result = await operation(token), ct);
            return result ?? ApiResponse<CertificateLevelAdminResponse>.Fail(message, HttpStatusCode.InternalServerError);
        }
        catch (OperationCanceledException) { throw; }
        catch (DbUpdateConcurrencyException) { return RevisionConflict(); }
        catch (DbUpdateException) { return Duplicate("Code hoặc dữ liệu CertificateLevel đang xung đột với dữ liệu khác."); }
        catch (Exception ex)
        {
            logger.LogError(ex, "{FailureMessage}", message);
            return ApiResponse<CertificateLevelAdminResponse>.Fail(message, HttpStatusCode.InternalServerError);
        }
    }

    private Task<CertificateType?> GetActiveTypeAsync(int id, CancellationToken ct)
        => uow.CertificateTypes.FirstOrDefaultAsync(type => type.Id == id && type.IsActive && !type.IsDeleted, ct);

    private Task<CertificateType?> GetTypeAsync(int id, CancellationToken ct)
        => uow.CertificateTypes.GetByIdAsync(id, ct);

    private Task<CertificateLevel?> LoadForResponseAsync(int id, CancellationToken ct)
        => uow.CertificateLevels.Query().AsNoTracking().Include(level => level.CertificateType).FirstOrDefaultAsync(level => level.Id == id, ct);

    private static string? Validate(int typeId, string? code, string? description, int sortOrder)
    {
        if (typeId <= 0) return "CertificateTypeId phải là số nguyên dương.";
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 50 || code.Any(char.IsControl)) return "Code là bắt buộc, tối đa 50 ký tự và không chứa ký tự điều khiển.";
        if (description?.Trim().Length > 500) return "Description không được vượt quá 500 ký tự.";
        if (sortOrder <= 0) return "SortOrder phải lớn hơn 0.";
        return null;
    }

    private static CertificateLevelAdminResponse Map(CertificateLevel entity) => new()
    {
        Id = entity.Id, CertificateTypeId = entity.CertificateTypeId, CertificateTypeName = entity.CertificateType?.Name ?? string.Empty,
        Code = entity.Code, Description = entity.Description, IsArchived = entity.IsDeleted, SortOrder = entity.SortOrder,
        Revision = entity.Revision, CreatedDate = entity.CreatedDate, ModifiedDate = entity.ModifiedDate,
    };

    private static object AuditView(CertificateLevel entity) => new
    {
        entity.Id, entity.CertificateTypeId, entity.Code, entity.Description, entity.IsDeleted, entity.SortOrder, entity.Revision,
    };

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static ApiResponse<CertificateLevelAdminResponse> Invalid(string message) => ApiResponse<CertificateLevelAdminResponse>.Fail(message, HttpStatusCode.BadRequest);
    private static ApiResponse<CertificateLevelAdminResponse> Duplicate(string message) => ApiResponse<CertificateLevelAdminResponse>.Fail(message, HttpStatusCode.Conflict, "CERTIFICATE_LEVEL_CONFLICT");
    private static ApiResponse<CertificateLevelAdminResponse> RevisionConflict() => ApiResponse<CertificateLevelAdminResponse>.Fail("CertificateLevel đã được cập nhật. Hãy tải lại và thử lại.", HttpStatusCode.Conflict, "CERTIFICATE_LEVEL_REVISION_CONFLICT");
}
