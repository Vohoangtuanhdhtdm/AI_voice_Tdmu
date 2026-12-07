using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tdmu.Advisor.Api.Features.Agent.Tools;
using Tdmu.Advisor.Api.Infrastructure;
using Tdmu.Advisor.Api.Infrastructure.Gemini.Live;

namespace Tdmu.Advisor.Api.Features.Live;

/// <summary>Giới hạn số phiên Live đồng thời (singleton). Phải gọi <see cref="Exit"/> đúng một lần cho mỗi <see cref="TryEnter"/> thành công.</summary>
public sealed class LiveConcurrencyGate(IOptions<LiveOptions> o)
{
    private int _active;

    public int Active => Volatile.Read(ref _active);

    public bool TryEnter()
    {
        var max = o.Value.MaxConcurrentSessions;
        while (true)
        {
            var cur = Volatile.Read(ref _active);
            if (cur >= max) return false;
            if (Interlocked.CompareExchange(ref _active, cur + 1, cur) == cur) return true;
        }
    }

    public void Exit()
    {
        while (true)
        {
            var cur = Volatile.Read(ref _active);
            if (cur <= 0) return;
            if (Interlocked.CompareExchange(ref _active, cur - 1, cur) == cur) return;
        }
    }
}

/// <summary>Ngân sách phút Live theo ngày lịch Việt Nam (scoped).</summary>
public class LiveBudget(AdvisorDbContext db, IOptions<LiveOptions> o, TimeProvider clock)
{
    public async Task<bool> HasMinutesLeftAsync(CancellationToken ct) =>
        await UsedSecondsTodayAsync(ct) < (long)o.Value.DailyMinuteBudget * 60;

    /// <summary>
    /// Số giây Live đã dùng trong ngày lịch Việt Nam hiện tại (mọi hội thoại, kể cả Hỏi thử): phiên đã đóng tính theo SoGiay,
    /// phiên đang mở tính theo thời gian đã trôi, tối đa MaxSessionMinutes.
    /// </summary>
    public async Task<long> UsedSecondsTodayAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var localNow = TimeZoneInfo.ConvertTime(now, ToolText.VietnamTime);
        var startLocal = DateTime.SpecifyKind(localNow.Date, DateTimeKind.Unspecified);
        var start = TimeZoneInfo.ConvertTimeToUtc(startLocal, ToolText.VietnamTime);
        var end = TimeZoneInfo.ConvertTimeToUtc(startLocal.AddDays(1), ToolText.VietnamTime);

        var rows = db.Set<LiveSessionRecord>().AsNoTracking().Where(x => x.BatDau >= start && x.BatDau < end);
        long used = await rows.Where(x => x.KetThuc != null).SumAsync(x => (long)x.SoGiay, ct);
        var cap = (long)o.Value.MaxSessionMinutes * 60;
        var opens = await rows.Where(x => x.KetThuc == null).Select(x => x.BatDau).ToListAsync(ct);
        foreach (var b in opens)
        {
            var elapsed = (long)Math.Ceiling((now.UtcDateTime - DateTime.SpecifyKind(b, DateTimeKind.Utc)).TotalSeconds);
            used += Math.Clamp(elapsed, 0, cap);
        }
        return used;
    }

    public async Task<LiveSessionRecord> StartAsync(Guid conversationId, string model, CancellationToken ct)
    {
        var rec = new LiveSessionRecord
        {
            Id = Guid.NewGuid(),
            ConversationId = conversationId,
            Model = model,
            BatDau = clock.GetUtcNow().UtcDateTime,
        };
        db.Add(rec);
        await db.SaveChangesAsync(ct);
        return rec;
    }

    public async Task FinishAsync(Guid sessionId, CancellationToken ct)
    {
        var rec = await db.Set<LiveSessionRecord>().FirstOrDefaultAsync(x => x.Id == sessionId, ct);
        if (rec is null || rec.KetThuc is not null) return;
        var now = clock.GetUtcNow().UtcDateTime;
        rec.KetThuc = now;
        rec.SoGiay = (int)Math.Max(0, Math.Ceiling((now - DateTime.SpecifyKind(rec.BatDau, DateTimeKind.Utc)).TotalSeconds));
        await db.SaveChangesAsync(ct);
    }
}
