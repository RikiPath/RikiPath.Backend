using System.Data.Common;
using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Domain;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

/// <summary>Development-only simulator for activating a learner's own study-plan purchase.</summary>
public static class QaStudyPaymentSimulationService
{
    public static async Task<ApiResponse<string>> SimulatePaidAsync(
        IUnitOfWork unitOfWork,
        IClaimService claims,
        AppSettings settings,
        IConfiguration configuration,
        IHostEnvironment environment,
        int purchaseId,
        ILogger logger,
        CancellationToken ct)
    {
        if (!IsEnabled(settings, configuration, environment))
            return ApiResponse<string>.NotFound("Không tìm thấy API giả lập thanh toán.");

        var userId = claims.GetUserClaim().Id;
        ApiResponse<string>? response = null;
        await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            response = null;
            await unitOfWork.UserAccounts.GetByIdForUpdateAsync(userId, token);
            var order = await unitOfWork.UserSubscriptions.GetWithPlanAsync(purchaseId, token);
            if (order is null || order.IsDeleted || order.UserId != userId)
            {
                response = ApiResponse<string>.NotFound("Không tìm thấy đơn mua gói.");
                return;
            }

            if (order.MeetingSessionsIncluded > 0)
            {
                response = ApiResponse<string>.Fail(
                    "API này chỉ hỗ trợ giả lập đơn gói tự học.",
                    HttpStatusCode.Conflict,
                    "QA_SIMULATION_NOT_SUPPORTED");
                return;
            }

            if (order.PaymentStatus == PaymentStatus.Paid)
            {
                response = ApiResponse<string>.Success(
                    PaymentStatus.Paid.ToString(), message: "Đơn đã được kích hoạt trước đó.");
                return;
            }

            if (order.PaymentStatus != PaymentStatus.Pending)
            {
                response = ApiResponse<string>.Fail(
                    "Chỉ có thể giả lập thanh toán cho đơn đang chờ thanh toán.",
                    HttpStatusCode.Conflict,
                    "PURCHASE_NOT_PENDING");
                return;
            }

            var stackFrom = await SubscriptionAccessService.FindActiveCategoryExpiryAsync(
                unitOfWork,
                userId,
                SubscriptionAccessService.OrderCategoryPublic(order),
                order.Id,
                DateTime.UtcNow,
                token);
            var simulatorReference = $"QA_SIMULATED:{Guid.NewGuid():N}";
            SubscriptionAccessService.Activate(order, simulatorReference, stackFrom);
            await unitOfWork.SaveChangesAsync(token);

            logger.LogWarning(
                "Study plan payment simulated for local QA. PurchaseId={PurchaseId} UserId={UserId} PlanId={PlanId}",
                order.Id, userId, order.SubscriptionPlanId);
            response = ApiResponse<string>.Success(
                PaymentStatus.Paid.ToString(), message: "Đã giả lập thanh toán thành công.");
        }, ct);

        return response ?? ApiResponse<string>.Fail(
            "Không thể giả lập thanh toán cho đơn này.", HttpStatusCode.InternalServerError);
    }

    private static bool IsEnabled(AppSettings settings, IConfiguration configuration, IHostEnvironment environment)
    {
        var simulator = settings.QaPaymentSimulator;
        var enabledValue = configuration["QaPaymentSimulator:Enabled"]
            ?? configuration["AppSettings:QaPaymentSimulator:Enabled"];
        var simulatorEnabled = bool.TryParse(enabledValue, out var configuredEnabled)
            ? configuredEnabled
            : simulator?.Enabled == true;
        var allowedDatabaseName = configuration["QaPaymentSimulator:AllowedDatabaseName"]
            ?? configuration["AppSettings:QaPaymentSimulator:AllowedDatabaseName"]
            ?? simulator?.AllowedDatabaseName;
        if (!(environment.IsDevelopment() || environment.IsEnvironment("MentorQA") || environment.IsEnvironment("Testing")) ||
            !simulatorEnabled ||
            string.IsNullOrWhiteSpace(allowedDatabaseName))
            return false;

        try
        {
            var connectionString = configuration["AppSettings:ConnectionStrings:DefaultConnection"];
            if (string.IsNullOrWhiteSpace(connectionString))
                connectionString = configuration.GetConnectionString("DefaultConnection");
            if (string.IsNullOrWhiteSpace(connectionString))
                connectionString = settings.ConnectionStrings?.DefaultConnection;

            var connection = new DbConnectionStringBuilder
            {
                ConnectionString = connectionString ?? string.Empty,
            };
            var host = GetValue(connection, "Host", "Server");
            var database = GetValue(connection, "Database", "Initial Catalog");
            return (string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(host, "::1", StringComparison.OrdinalIgnoreCase)) &&
                   string.Equals(database, allowedDatabaseName, StringComparison.Ordinal);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string? GetValue(DbConnectionStringBuilder connection, string key, string alternate)
        => connection.TryGetValue(key, out var value) ? Convert.ToString(value) :
            connection.TryGetValue(alternate, out value) ? Convert.ToString(value) : null;
}
