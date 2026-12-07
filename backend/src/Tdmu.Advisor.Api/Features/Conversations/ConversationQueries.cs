using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Tdmu.Advisor.Api.Infrastructure;

namespace Tdmu.Advisor.Api.Features.Conversations;

public record ConversationFilter(DateTime? StartUtc, DateTime? EndUtc, string? Kenh, bool DanhGiaXau, bool KhongTimThay);

public record ConversationListItem(Guid Id, string KenhDauTien, DateTime BatDau, int SoTin, string? CauHoiDau,
    bool CoDanhGiaXau, bool CoKhongTimThay, bool CoTicket);

public record ConversationList(IReadOnlyList<ConversationListItem> Items, int Total);

public record MessageView(Guid Id, string VaiTro, string Kenh, string NoiDung, JsonNode? ToolCalls, JsonNode? LatencyMs,
    short DanhGia, bool CoLoi, DateTime TaoLuc);

public record TicketView(Guid Id, Guid? ConversationId, string HoTen, string LienHe, string LyDo, string TrangThai, DateTime TaoLuc);

public record TicketList(IReadOnlyList<TicketView> Items, int Total);

public record ConversationDetail(Guid Id, string KenhDauTien, DateTime BatDau, string? UserAgent, bool DongYGiongNoi,
    IReadOnlyList<MessageView> Messages, IReadOnlyList<TicketView> Tickets);

/// <summary>Phân trang an toàn: offset tính bằng long rồi kẹp vào int để page rất lớn không tràn số.</summary>
public static class Paging
{
    public static int Skip(int page, int pageSize) =>
        (int)Math.Min((long)(Math.Max(page, 1) - 1) * pageSize, int.MaxValue);
}

/// <summary>Truy vấn đọc cho admin; hội thoại hỏi thử (LaHoiThu) không bao giờ xuất hiện.</summary>
public class ConversationQueries(AdvisorDbContext db)
{
    private const string NotFoundJson = """[{"ket_qua":"khong_tim_thay"}]""";

    public async Task<ConversationList> ListAsync(ConversationFilter f, int page, int pageSize, CancellationToken ct)
    {
        var q = db.Set<Conversation>().AsNoTracking().Where(c => !c.LaHoiThu);
        if (f.StartUtc is { } s) q = q.Where(c => c.BatDau >= s);
        if (f.EndUtc is { } e) q = q.Where(c => c.BatDau < e);
        if (!string.IsNullOrWhiteSpace(f.Kenh)) q = q.Where(c => c.KenhDauTien == f.Kenh);
        if (f.DanhGiaXau)
            q = q.Where(c => db.Set<Message>().Any(m => m.ConversationId == c.Id && m.VaiTro == "assistant" && m.DanhGia == -1));
        if (f.KhongTimThay)
        {
            var ids = await NotFoundIdsAsync(null, ct);
            q = q.Where(c => ids.Contains(c.Id));
        }

        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(c => c.BatDau).ThenBy(c => c.Id)
            .Skip(Paging.Skip(page, pageSize)).Take(pageSize)
            .Select(c => new
            {
                c.Id, c.KenhDauTien, c.BatDau,
                SoTin = db.Set<Message>().Count(m => m.ConversationId == c.Id),
                CauHoiDau = db.Set<Message>().Where(m => m.ConversationId == c.Id && m.VaiTro == "user")
                    .OrderBy(m => m.TaoLuc).ThenBy(m => m.Id).Select(m => m.NoiDung).FirstOrDefault(),
                CoDanhGiaXau = db.Set<Message>().Any(m => m.ConversationId == c.Id && m.VaiTro == "assistant" && m.DanhGia == -1),
                CoTicket = db.Set<Ticket>().Any(t => t.ConversationId == c.Id),
            }).ToListAsync(ct);

        var pageIds = rows.Select(r => r.Id).ToArray();
        var notFound = pageIds.Length == 0 ? [] : (await NotFoundIdsAsync(pageIds, ct)).ToHashSet();
        var items = rows.Select(r => new ConversationListItem(r.Id, r.KenhDauTien, r.BatDau, r.SoTin, r.CauHoiDau,
            r.CoDanhGiaXau, notFound.Contains(r.Id), r.CoTicket)).ToList();
        return new ConversationList(items, total);
    }

    public async Task<ConversationDetail?> GetAsync(Guid id, CancellationToken ct)
    {
        var c = await db.Set<Conversation>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.LaHoiThu, ct);
        if (c is null) return null;
        var messages = await db.Set<Message>().AsNoTracking().Where(m => m.ConversationId == id)
            .OrderBy(m => m.TaoLuc).ThenBy(m => m.Id)
            .Select(m => new MessageView(m.Id, m.VaiTro, m.Kenh, m.NoiDung, m.ToolCalls, m.LatencyMs, m.DanhGia, m.CoLoi, m.TaoLuc))
            .ToListAsync(ct);
        var tickets = await db.Set<Ticket>().AsNoTracking().Where(t => t.ConversationId == id)
            .OrderBy(t => t.TaoLuc).ThenBy(t => t.Id)
            .Select(t => new TicketView(t.Id, t.ConversationId, t.HoTen, t.LienHe, t.LyDo, t.TrangThai, t.TaoLuc))
            .ToListAsync(ct);
        return new ConversationDetail(c.Id, c.KenhDauTien, c.BatDau, c.UserAgent, c.DongYGiongNoi, messages, tickets);
    }

    public async Task<TicketList> ListTicketsAsync(string? trangThai, int page, int pageSize, CancellationToken ct)
    {
        // Ticket tạo trong Hỏi thử (hội thoại LaHoiThu) không hiện cho admin: không có hội thoại để xem lại.
        var q = db.Set<Ticket>().AsNoTracking()
            .Where(t => t.ConversationId == null || !db.Set<Conversation>().Any(c => c.Id == t.ConversationId && c.LaHoiThu));
        if (!string.IsNullOrWhiteSpace(trangThai)) q = q.Where(t => t.TrangThai == trangThai);
        var total = await q.CountAsync(ct);
        var items = await q
            .OrderBy(t => t.TrangThai == "moi" ? 0 : t.TrangThai == "dang_xu_ly" ? 1 : 2)
            .ThenByDescending(t => t.TaoLuc).ThenBy(t => t.Id)
            .Skip(Paging.Skip(page, pageSize)).Take(pageSize)
            .Select(t => new TicketView(t.Id, t.ConversationId, t.HoTen, t.LienHe, t.LyDo, t.TrangThai, t.TaoLuc))
            .ToListAsync(ct);
        return new TicketList(items, total);
    }

    public async Task<TicketView?> SetTicketStatusAsync(Guid id, string trangThai, CancellationToken ct)
    {
        var t = await db.Set<Ticket>().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return null;
        t.TrangThai = trangThai;
        await db.SaveChangesAsync(ct);
        return new TicketView(t.Id, t.ConversationId, t.HoTen, t.LienHe, t.LyDo, t.TrangThai, t.TaoLuc);
    }

    /// <summary>Id hội thoại có tin trợ lý với tool_calls chứa ket_qua = khong_tim_thay (jsonb containment).</summary>
    private async Task<List<Guid>> NotFoundIdsAsync(Guid[]? restrictTo, CancellationToken ct)
    {
        var json = NotFoundJson;
        return restrictTo is null
            ? await db.Database.SqlQuery<Guid>(
                $"SELECT DISTINCT conversation_id AS \"Value\" FROM message WHERE vai_tro = 'assistant' AND tool_calls @> {json}::jsonb").ToListAsync(ct)
            : await db.Database.SqlQuery<Guid>(
                $"SELECT DISTINCT conversation_id AS \"Value\" FROM message WHERE vai_tro = 'assistant' AND conversation_id = ANY({restrictTo}) AND tool_calls @> {json}::jsonb").ToListAsync(ct);
    }
}
