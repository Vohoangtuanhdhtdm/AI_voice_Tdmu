using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tdmu.Advisor.Api.Features.Live;
using Tdmu.Advisor.Api.Infrastructure;
using Tdmu.Advisor.Api.Infrastructure.Gemini.Live;

namespace Tdmu.Advisor.Api.Features.Conversations;

public record DayCount(string Ngay, int Chat, int Live);
public record TopicCount(string Tool, int SoLan);
public record UnansweredQuestion(Guid ConversationId, string CauHoi, DateTime TaoLuc);

public record StatsView(string Tu, string Den, int TongHoiThoai, IReadOnlyList<DayCount> HoiThoaiTheoNgay,
    double? TyLeChuyenCanBo, int SoDanhGiaTot, int SoDanhGiaXau, double? TyLeDanhGiaXau,
    IReadOnlyList<TopicCount> ChuDeHayHoi, IReadOnlyList<UnansweredQuestion> CauChuaTraLoiDuoc,
    double PhutLiveTrongKhoang, double PhutLiveHomNay, int NganSachPhutNgay);

/// <summary>Thống kê dashboard; chỉ tính hội thoại thật (LaHoiThu = false) có BatDau nằm trong khoảng [start, end).</summary>
public class StatsService(AdvisorDbContext db, TimeProvider clock, IOptions<LiveOptions> live)
{
    private const int MaxTopics = 10;
    private const int MaxUnanswered = 20;
    private const string NotFoundJson = """[{"ket_qua":"khong_tim_thay"}]""";

    private record DayRow(string Ngay, string Kenh, int SoLuong);

    public async Task<StatsView> GetAsync(DateTime startUtc, DateTime endUtc, DateOnly tu, DateOnly den, CancellationToken ct)
    {
        var convs = db.Set<Conversation>().AsNoTracking().Where(c => !c.LaHoiThu && c.BatDau >= startUtc && c.BatDau < endUtc);

        // Nhóm theo ngày lịch Việt Nam của BatDau (cột timestamptz).
        var dayRows = await db.Database.SqlQuery<DayRow>($"""
            SELECT to_char((c.bat_dau AT TIME ZONE 'Asia/Ho_Chi_Minh')::date, 'YYYY-MM-DD') AS ngay,
                   c.kenh_dau_tien AS kenh, count(*)::int AS so_luong
            FROM conversation c
            WHERE NOT c.la_hoi_thu AND c.bat_dau >= {startUtc} AND c.bat_dau < {endUtc}
            GROUP BY 1, 2
            """).ToListAsync(ct);
        var byDay = dayRows.GroupBy(r => r.Ngay).ToDictionary(g => g.Key,
            g => (Chat: g.Where(r => r.Kenh == "chat").Sum(r => r.SoLuong), Live: g.Where(r => r.Kenh == "live").Sum(r => r.SoLuong)));
        var days = new List<DayCount>();
        for (var d = tu; d <= den; d = d.AddDays(1))
        {
            var key = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var (chat, lv) = byDay.GetValueOrDefault(key);
            days.Add(new DayCount(key, chat, lv));
        }

        var total = await convs.CountAsync(ct);
        var withTicket = await convs.CountAsync(c => db.Set<Ticket>().Any(t => t.ConversationId == c.Id), ct);

        var msgs = db.Set<Message>().AsNoTracking().Where(m => m.VaiTro == "assistant" && convs.Any(c => c.Id == m.ConversationId));
        var tot = await msgs.CountAsync(m => m.DanhGia == 1, ct);
        var xau = await msgs.CountAsync(m => m.DanhGia == -1, ct);

        var topics = await db.Database.SqlQuery<TopicCount>($"""
            SELECT e.elem->>'name' AS tool, count(*)::int AS so_lan
            FROM message m
            JOIN conversation c ON c.id = m.conversation_id
            CROSS JOIN LATERAL jsonb_array_elements(
                CASE WHEN jsonb_typeof(m.tool_calls) = 'array' THEN m.tool_calls ELSE '[]'::jsonb END) AS e(elem)
            WHERE m.vai_tro = 'assistant' AND NOT c.la_hoi_thu AND c.bat_dau >= {startUtc} AND c.bat_dau < {endUtc}
              AND e.elem->>'name' IS NOT NULL
            GROUP BY 1 ORDER BY 2 DESC, 1 LIMIT {MaxTopics}
            """).ToListAsync(ct);

        var notFound = NotFoundJson;
        var unanswered = await db.Database.SqlQuery<UnansweredQuestion>($"""
            SELECT a.conversation_id AS conversation_id, q.noi_dung AS cau_hoi, a.tao_luc AS tao_luc
            FROM message a
            JOIN conversation c ON c.id = a.conversation_id
            CROSS JOIN LATERAL (
                SELECT u.noi_dung FROM message u
                WHERE u.conversation_id = a.conversation_id AND u.vai_tro = 'user' AND u.tao_luc <= a.tao_luc
                ORDER BY u.tao_luc DESC, u.id DESC LIMIT 1) q
            WHERE a.vai_tro = 'assistant' AND (a.co_loi OR a.tool_calls @> {notFound}::jsonb)
              AND NOT c.la_hoi_thu AND c.bat_dau >= {startUtc} AND c.bat_dau < {endUtc}
            ORDER BY a.tao_luc DESC, a.id LIMIT {MaxUnanswered}
            """).ToListAsync(ct);

        var liveQ = db.Set<LiveSessionRecord>().AsNoTracking()
            .Join(db.Set<Conversation>().Where(c => !c.LaHoiThu), s => s.ConversationId, c => c.Id, (s, _) => s);
        var todayStart = VietnamDateRange.TodayVn(clock);
        VietnamDateRange.TryParse(todayStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), null, todayStart, 1, out var today);
        var secRange = await liveQ.Where(s => s.BatDau >= startUtc && s.BatDau < endUtc).SumAsync(s => (long)s.SoGiay, ct);
        var secToday = await liveQ.Where(s => s.BatDau >= today.StartUtc && s.BatDau < today.EndUtc).SumAsync(s => (long)s.SoGiay, ct);

        return new StatsView(
            tu.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), den.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            total, days,
            total == 0 ? null : (double)withTicket / total,
            tot, xau, tot + xau == 0 ? null : (double)xau / (tot + xau),
            topics, unanswered,
            Math.Round(secRange / 60.0, 1), Math.Round(secToday / 60.0, 1), live.Value.DailyMinuteBudget);
    }
}
