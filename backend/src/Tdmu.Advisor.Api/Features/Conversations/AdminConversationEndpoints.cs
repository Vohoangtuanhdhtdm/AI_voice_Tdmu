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
        admin.MapGet("/tickets", ListTicketsAsync);
        admin.MapPatch("/tickets/{id:guid}", SetTicketStatusAsync);
        admin.MapGet("/thong-ke", StatsAsync);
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

    private static async Task<IResult> StatsAsync(StatsService stats, TimeProvider clock, CancellationToken ct,
        string? tu = null, string? den = null)
    {
        if (!VietnamDateRange.TryParse(tu, den, VietnamDateRange.TodayVn(clock), DefaultDays, out var r))
            return ProblemResults.Problem(StatusCodes.Status400BadRequest, "Khoảng ngày không hợp lệ");
        return Results.Ok(await stats.GetAsync(r.StartUtc, r.EndUtc, r.Tu, r.Den, ct));
    }

    private const string InvalidStatus = "Trạng thái không hợp lệ";

    public record TicketStatusRequest(string? TrangThai);

    private static async Task<IResult> ListTicketsAsync(ConversationQueries queries, CancellationToken ct,
        string? trangThai = null, int page = 1, int pageSize = DefaultPageSize)
    {
        if (!string.IsNullOrWhiteSpace(trangThai) && !TicketStatuses.All.Contains(trangThai))
            return ProblemResults.Problem(StatusCodes.Status400BadRequest, InvalidStatus);
        var result = await queries.ListTicketsAsync(trangThai, Math.Max(page, 1), Math.Clamp(pageSize, 1, MaxPageSize), ct);
        return Results.Ok(new { items = result.Items, total = result.Total });
    }

    private static async Task<IResult> SetTicketStatusAsync(Guid id, TicketStatusRequest? body, ConversationQueries queries, CancellationToken ct)
    {
        if (body?.TrangThai is not { } s || !TicketStatuses.All.Contains(s))
            return ProblemResults.Problem(StatusCodes.Status400BadRequest, InvalidStatus);
        return await queries.SetTicketStatusAsync(id, s, ct) is { } t ? Results.Ok(t) : ProblemResults.NotFound("Không tìm thấy ticket");
    }
}
