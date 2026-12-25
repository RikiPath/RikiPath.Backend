using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.CertificateCatalog;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.CertificateCatalog;
using RikiPath.Domain.Entities;

namespace RikiPath.Application.Services;

public sealed class AdminCertificateTypeService(
    IUnitOfWork uow,
    ILogger<AdminCertificateTypeService> logger) : IAdminCertificateTypeService
{
    public async Task<ApiResponse<List<CertificateTypeAdminResponse>>> GetAllAsync(bool includeArchived, CancellationToken ct)
    {
        try
        {
            var query = uow.CertificateTypes.Query().AsNoTracking();
            if (!includeArchived) query = query.Where(item => !item.IsDeleted);
            var rows = await query.OrderBy(item => item.SortOrder).ThenBy(item => item.Id).ToListAsync(ct);
            return ApiResponse<List<CertificateTypeAdminResponse>>.Success(rows.Select(Map).ToList());
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            logger.LogError(ex, "Không thể tải danh mục CertificateType cho Admin.");
            return ApiResponse<List<CertificateTypeAdminResponse>>.Fail("Không thể tải danh mục CertificateType.", HttpStatusCode.InternalServerError);
        }
    }

    public async Task<ApiResponse<CertificateTypeAdminResponse>> GetByIdAsync(int id, CancellationToken ct)
    {
        if (id <= 0) return Invalid("Id CertificateType phải là số nguyên dương.");
        try
        {
            var row = await uow.CertificateTypes.GetByIdAsync(id, ct);
            return row is null ? ApiResponse<CertificateTypeAdminResponse>.NotFound("Không tìm thấy CertificateType.")
                : ApiResponse<CertificateTypeAdminResponse>.Success(Map(row));
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            logger.LogError(ex, "Không thể tải CertificateType {Id}.", id);
            return ApiResponse<CertificateTypeAdminResponse>.Fail("Không thể tải CertificateType.", HttpStatusCode.InternalServerError);
        }
    }

    public async Task<ApiResponse<CertificateTypeAdminResponse>> CreateAsync(CreateCertificateTypeRequest request, int adminId, CancellationToken ct)
    {
        var error = Validate(request.Name, request.Description, request.SortOrder);
        if (error is not null) return Invalid(error);
        var name = request.Name.Trim();
        if (await uow.CertificateTypes.AnyAsync(item => item.Name.ToLower() == name.ToLower(), ct))
            return Duplicate("Tên CertificateType đã tồn tại, kể cả bản ghi đã lưu trữ.");

        return await SaveMutationAsync(async token =>
        {
            var entity = new CertificateType
            {
                Name = name,
                Description = Normalize(request.Description),
                IsActive = request.IsActive,
                SortOrder = request.SortOrder,
                Revision = 1,
                CreatedDate = DateTime.UtcNow,
                IsDeleted = false,
            };
            await uow.CertificateTypes.AddAsync(entity, token);
            await uow.SaveChangesAsync(token);
            await AdminCertificateCatalogAudit.WriteAsync(uow, adminId, "CertificateType", entity.Id, "Created", null, AuditView(entity), token);
            await uow.SaveChangesAsync(token);
            return ApiResponse<CertificateTypeAdminResponse>.Created(Map(entity));
        }, "Không thể tạo CertificateType.", ct);
    }

    public async Task<ApiResponse<CertificateTypeAdminResponse>> UpdateAsync(int id, UpdateCertificateTypeRequest request, int adminId, CancellationToken ct)
    {
        var error = Validate(request.Name, request.Description, request.SortOrder);
        if (error is not null) return Invalid(error);
        if (request.ExpectedRevision <= 0) return Invalid("ExpectedRevision phải là số nguyên dương.");
        try
        {
            ApiResponse<CertificateTypeAdminResponse>? result = null;
            await uow.ExecuteInTransactionAsync(async token =>
            {
                var entity = await uow.CertificateTypes.GetByIdAsync(id, token);
                if (entity is null) { result = ApiResponse<CertificateTypeAdminResponse>.NotFound("Không tìm thấy CertificateType."); return; }
                if (entity.Revision != request.ExpectedRevision) { result = RevisionConflict(); return; }
                var name = request.Name.Trim();
                if (await uow.CertificateTypes.AnyAsync(item => item.Id != id && item.Name.ToLower() == name.ToLower(), token))
                { result = Duplicate("Tên CertificateType đã tồn tại, kể cả bản ghi đã lưu trữ."); return; }

                var before = AuditView(entity);
                entity.Name = name;
                entity.Description = Normalize(request.Description);
                entity.IsActive = request.IsActive;
                entity.SortOrder = request.SortOrder;
                entity.Revision++;
                entity.ModifiedDate = DateTime.UtcNow;
                uow.CertificateTypes.Update(entity);
                await uow.SaveChangesAsync(token);
                await AdminCertificateCatalogAudit.WriteAsync(uow, adminId, "CertificateType", entity.Id, "Updated", before, AuditView(entity), token);
                await uow.SaveChangesAsync(token);
                result = ApiResponse<CertificateTypeAdminResponse>.Success(Map(entity));
            }, ct);
            return result ?? ApiResponse<CertificateTypeAdminResponse>.Fail("Không thể cập nhật CertificateType.", HttpStatusCode.InternalServerError);
        }
        catch (OperationCanceledException) { throw; }
        catch (DbUpdateConcurrencyException) { return RevisionConflict(); }
        catch (DbUpdateException) { return Duplicate("Tên hoặc dữ liệu CertificateType đang xung đột với dữ liệu khác."); }
        catch (Exception ex)
        {
            logger.LogError(ex, "Không thể cập nhật CertificateType {Id}.", id);
            return ApiResponse<CertificateTypeAdminResponse>.Fail("Không thể cập nhật CertificateType.", HttpStatusCode.InternalServerError);
        }
    }

    public Task<ApiResponse<CertificateTypeAdminResponse>> ArchiveAsync(int id, int expectedRevision, int adminId, CancellationToken ct)
        => ChangeArchiveStateAsync(id, expectedRevision, adminId, archived: true, ct);

    public Task<ApiResponse<CertificateTypeAdminResponse>> RestoreAsync(int id, int expectedRevision, int adminId, CancellationToken ct)
        => ChangeArchiveStateAsync(id, expectedRevision, adminId, archived: false, ct);

    public async Task<ApiResponse<object>> DeletePermanentlyAsync(int id, int adminId, CancellationToken ct)
    {
        if (id <= 0) return ApiResponse<object>.Fail("Id CertificateType phải là số nguyên dương.", HttpStatusCode.BadRequest);
        try
        {
            ApiResponse<object>? result = null;
            await uow.ExecuteInTransactionAsync(async token =>
            {
                var entity = await uow.CertificateTypes.GetByIdAsync(id, token);
                if (entity is null) { result = ApiResponse<object>.NotFound("Không tìm thấy CertificateType."); return; }
                var hasLevels = await uow.CertificateLevels.Query().AsNoTracking()
                    .AnyAsync(l => l.CertificateTypeId == id, token);
                if (hasLevels)
                {
                    result = ApiResponse<object>.Fail(
                        "Không thể xóa chứng chỉ vì vẫn còn cấp độ trực thuộc. Hãy xóa các cấp độ trước hoặc chọn Lưu trữ.",
                        HttpStatusCode.Conflict, "CERTIFICATE_TYPE_IN_USE");
                    return;
                }
                var before = AuditView(entity);
                uow.CertificateTypes.Remove(entity);
                await uow.SaveChangesAsync(token);
                await AdminCertificateCatalogAudit.WriteAsync(uow, adminId, "CertificateType", id, "Deleted", before, null, token);
                await uow.SaveChangesAsync(token);
                result = ApiResponse<object>.Success(new { id, deleted = true });
            }, ct);
            return result ?? ApiResponse<object>.Fail("Không thể xóa CertificateType.", HttpStatusCode.InternalServerError);
        }
        catch (OperationCanceledException) { throw; }
        catch (DbUpdateException)
        {
            return ApiResponse<object>.Fail(
                "Không thể xóa chứng chỉ vì đang được sử dụng bởi dữ liệu khác. Bạn có thể chọn Lưu trữ thay thế.",
                HttpStatusCode.Conflict, "CERTIFICATE_TYPE_IN_USE");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Không thể xóa CertificateType {Id}.", id);
            return ApiResponse<object>.Fail("Không thể xóa CertificateType.", HttpStatusCode.InternalServerError);
        }
    }

    private async Task<ApiResponse<CertificateTypeAdminResponse>> ChangeArchiveStateAsync(int id, int expectedRevision, int adminId, bool archived, CancellationToken ct)
    {
        if (id <= 0 || expectedRevision <= 0) return Invalid("Id và ExpectedRevision phải là số nguyên dương.");
        try
        {
            ApiResponse<CertificateTypeAdminResponse>? result = null;
            await uow.ExecuteInTransactionAsync(async token =>
            {
                var entity = await uow.CertificateTypes.GetByIdAsync(id, token);
                if (entity is null) { result = ApiResponse<CertificateTypeAdminResponse>.NotFound("Không tìm thấy CertificateType."); return; }
                if (entity.Revision != expectedRevision) { result = RevisionConflict(); return; }
                if (entity.IsDeleted == archived) { result = ApiResponse<CertificateTypeAdminResponse>.Success(Map(entity)); return; }
                var before = AuditView(entity);
                entity.IsDeleted = archived;
                if (archived) entity.IsActive = false;
                entity.Revision++;
                entity.ModifiedDate = DateTime.UtcNow;
                uow.CertificateTypes.Update(entity);
                await uow.SaveChangesAsync(token);
                await AdminCertificateCatalogAudit.WriteAsync(uow, adminId, "CertificateType", entity.Id,
                    archived ? "Archived" : "Restored", before, AuditView(entity), token);
                await uow.SaveChangesAsync(token);
                result = ApiResponse<CertificateTypeAdminResponse>.Success(Map(entity));
            }, ct);
            return result ?? ApiResponse<CertificateTypeAdminResponse>.Fail("Không thể lưu trạng thái CertificateType.", HttpStatusCode.InternalServerError);
        }
        catch (OperationCanceledException) { throw; }
        catch (DbUpdateConcurrencyException) { return RevisionConflict(); }
        catch (DbUpdateException) { return Duplicate("Không thể phục hồi CertificateType do tên hoặc dữ liệu đang xung đột."); }
        catch (Exception ex)
        {
            logger.LogError(ex, "Không thể thay đổi trạng thái CertificateType {Id}.", id);
            return ApiResponse<CertificateTypeAdminResponse>.Fail("Không thể thay đổi trạng thái CertificateType.", HttpStatusCode.InternalServerError);
        }
    }

    private async Task<ApiResponse<CertificateTypeAdminResponse>> SaveMutationAsync(
        Func<CancellationToken, Task<ApiResponse<CertificateTypeAdminResponse>>> operation,
        string failureMessage,
        CancellationToken ct)
    {
        try
        {
            ApiResponse<CertificateTypeAdminResponse>? result = null;
            await uow.ExecuteInTransactionAsync(async token => result = await operation(token), ct);
            return result ?? ApiResponse<CertificateTypeAdminResponse>.Fail(failureMessage, HttpStatusCode.InternalServerError);
        }
        catch (OperationCanceledException) { throw; }
        catch (DbUpdateConcurrencyException) { return RevisionConflict(); }
        catch (DbUpdateException) { return Duplicate("Tên hoặc dữ liệu CertificateType đang xung đột với dữ liệu khác."); }
        catch (Exception ex)
        {
            logger.LogError(ex, "{FailureMessage}", failureMessage);
            return ApiResponse<CertificateTypeAdminResponse>.Fail(failureMessage, HttpStatusCode.InternalServerError);
        }
    }

    private static string? Validate(string? name, string? description, int sortOrder)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100 || name.Any(char.IsControl)) return "Name là bắt buộc, tối đa 100 ký tự và không chứa ký tự điều khiển.";
        if (description?.Trim().Length > 1000) return "Description không được vượt quá 1000 ký tự.";
        if (sortOrder <= 0) return "SortOrder phải lớn hơn 0.";
        return null;
    }

    private static CertificateTypeAdminResponse Map(CertificateType entity) => new()
    {
        Id = entity.Id, Name = entity.Name, Description = entity.Description, IsActive = entity.IsActive,
        IsArchived = entity.IsDeleted, SortOrder = entity.SortOrder, Revision = entity.Revision,
        CreatedDate = entity.CreatedDate, ModifiedDate = entity.ModifiedDate,
    };

    private static object AuditView(CertificateType entity) => new
    {
        entity.Id, entity.Name, entity.Description, entity.IsActive, entity.IsDeleted, entity.SortOrder, entity.Revision,
    };

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static ApiResponse<CertificateTypeAdminResponse> Invalid(string message) => ApiResponse<CertificateTypeAdminResponse>.Fail(message, HttpStatusCode.BadRequest);
    private static ApiResponse<CertificateTypeAdminResponse> Duplicate(string message) => ApiResponse<CertificateTypeAdminResponse>.Fail(message, HttpStatusCode.Conflict, "CERTIFICATE_TYPE_CONFLICT");
    private static ApiResponse<CertificateTypeAdminResponse> RevisionConflict() => ApiResponse<CertificateTypeAdminResponse>.Fail("CertificateType đã được cập nhật. Hãy tải lại và thử lại.", HttpStatusCode.Conflict, "CERTIFICATE_TYPE_REVISION_CONFLICT");
}
