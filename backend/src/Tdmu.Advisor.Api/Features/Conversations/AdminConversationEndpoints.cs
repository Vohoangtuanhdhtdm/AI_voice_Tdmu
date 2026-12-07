using Tdmu.Advisor.Api.Infrastructure.Http;

namespace Tdmu.Advisor.Api.Features.Conversations;

public static class AdminConversationEndpoints
{
    public const int DefaultDays = 30;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public static void MapAdminConversationEndpoints(this IEndpointRouteBuilder admin)
    {
        admin.MapGet("/conversations", ListAsync);
        admin.MapGet("/conversations/{id:guid}", GetAsync);
    }

    private static async Task<IResult> ListAsync(ConversationQueries queries, TimeProvider clock, CancellationToken ct,
        string? tu = null, string? den = null, string? kenh = null, bool danhGiaXau = false, bool khongTimThay = false,
        int page = 1, int pageSize = DefaultPageSize)
    {
        DateTime? start = null, end = null;
        if (!string.IsNullOrWhiteSpace(tu) || !string.IsNullOrWhiteSpace(den))
        {
            if (!VietnamDateRange.TryParse(tu, den, VietnamDateRange.TodayVn(clock), DefaultDays, out var r))
                return ProblemResults.Problem(StatusCodes.Status400BadRequest, "Khoảng ngày không hợp lệ");
            (start, end) = (r.StartUtc, r.EndUtc);
        }
        var result = await queries.ListAsync(new ConversationFilter(start, end, kenh, danhGiaXau, khongTimThay),
            Math.Max(page, 1), Math.Clamp(pageSize, 1, MaxPageSize), ct);
        return Results.Ok(new { items = result.Items, total = result.Total });
    }

    private static async Task<IResult> GetAsync(Guid id, ConversationQueries queries, CancellationToken ct) =>
        await queries.GetAsync(id, ct) is { } d ? Results.Ok(d) : ProblemResults.NotFound("Không tìm thấy hội thoại");
}
