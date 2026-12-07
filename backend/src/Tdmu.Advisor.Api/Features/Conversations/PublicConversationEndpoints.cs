using System.Text.RegularExpressions;
using Tdmu.Advisor.Api.Infrastructure.Http;

namespace Tdmu.Advisor.Api.Features.Conversations;

public record TicketRequest(Guid? ConversationId, string? HoTen, string? LienHe, string? LyDo);
public record RatingRequest(int? GiaTri);

/// <summary>API công khai cho widget: để lại thông tin cho cán bộ tư vấn và đánh giá câu trả lời.</summary>
public static partial class PublicConversationEndpoints
{
    public const string TicketRateLimitPolicy = "ticket";
    public const int MaxNameLength = 100;
    public const int MaxReasonLength = 500;
    /// <summary>Độ dài tối đa của SĐT/email (giới hạn địa chỉ email theo RFC 5321).</summary>
    public const int MaxContactLength = 254;
    public const string InvalidContactText = "Vui lòng nhập số điện thoại hoặc email hợp lệ";
    public const string DefaultReason = "Người dùng yêu cầu gặp cán bộ tư vấn";

    [GeneratedRegex(@"^(\+84|0)[0-9]{9,10}$")] private static partial Regex PhoneRegex();
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")] private static partial Regex EmailRegex();

    public static void MapPublicConversationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/tickets", CreateTicketAsync).AllowAnonymous()
            .RequireRateLimiting(TicketRateLimitPolicy).RequireCors(CorsSetup.WidgetPolicy);
        app.MapPost("/api/messages/{id:guid}/danh-gia", RateAsync).AllowAnonymous()
            .RequireRateLimiting(KnowledgeBase.Query.PublicEndpoints.RateLimitPolicy).RequireCors(CorsSetup.WidgetPolicy);
    }

    internal static bool IsValidContact(string lienHe)
    {
        var contact = lienHe.Trim();
        if (EmailRegex().IsMatch(contact)) return true;
        var phone = Regex.Replace(contact, @"[\s.\-]", "");
        return PhoneRegex().IsMatch(phone);
    }

    private static async Task<IResult> CreateTicketAsync(TicketRequest req, ConversationStore store, CancellationToken ct)
    {
        var hoTen = req.HoTen?.Trim() ?? "";
        if (hoTen.Length is 0 or > MaxNameLength)
            return ProblemResults.Problem(StatusCodes.Status400BadRequest, "Họ tên phải có từ 1 đến 100 ký tự");
        var lienHe = req.LienHe?.Trim() ?? "";
        if (lienHe.Length > MaxContactLength || !IsValidContact(lienHe))
            return ProblemResults.Problem(StatusCodes.Status400BadRequest, InvalidContactText);
        var lyDo = req.LyDo?.Trim() ?? "";
        if (lyDo.Length > MaxReasonLength)
            return ProblemResults.Problem(StatusCodes.Status400BadRequest, "Lý do tối đa 500 ký tự");
        if (lyDo.Length == 0) lyDo = DefaultReason;

        Guid? conversationId = req.ConversationId is { } id && await store.ConversationExistsAsync(id, ct) ? id : null;
        var ticket = await store.CreateTicketAsync(conversationId, hoTen, lienHe, lyDo, ct);
        return Results.Created($"/api/tickets/{ticket.Id}", new { id = ticket.Id });
    }

    private static async Task<IResult> RateAsync(Guid id, RatingRequest req, ConversationStore store, CancellationToken ct)
    {
        if (req.GiaTri is not (-1 or 0 or 1))
            return ProblemResults.Problem(StatusCodes.Status400BadRequest, "Giá trị đánh giá phải là -1, 0 hoặc 1");
        return await store.RateAsync(id, (short)req.GiaTri.Value, ct)
            ? Results.NoContent()
            : ProblemResults.NotFound("Không tìm thấy câu trả lời để đánh giá");
    }
}
