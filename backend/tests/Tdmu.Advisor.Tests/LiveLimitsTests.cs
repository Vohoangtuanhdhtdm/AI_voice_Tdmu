using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tdmu.Advisor.Api.Features.Conversations;
using Tdmu.Advisor.Api.Features.Live;
using Tdmu.Advisor.Api.Infrastructure;
using Tdmu.Advisor.Api.Infrastructure.Gemini.Live;
using Tdmu.Advisor.Tests.Infrastructure;

namespace Tdmu.Advisor.Tests;

[Collection("api")]
public class LiveLimitsTests(ApiFactory f)
{
    // 01:00 giờ VN ngày 10/12/2026 = 18:00 UTC ngày 9/12.
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 18, 0, 0, TimeSpan.Zero);

    private static IOptions<LiveOptions> Opts(int budget = 10, int max = 10, int conc = 2) =>
        Options.Create(new LiveOptions { DailyMinuteBudget = budget, MaxSessionMinutes = max, MaxConcurrentSessions = conc });

    [Fact]
    public void Gate_refuses_beyond_max_and_reopens_after_exit()
    {
        var gate = new LiveConcurrencyGate(Opts(conc: 2));
        Assert.True(gate.TryEnter());
        Assert.True(gate.TryEnter());
        Assert.False(gate.TryEnter());
        Assert.Equal(2, gate.Active);
        gate.Exit();
        Assert.True(gate.TryEnter());
    }

    private async Task<(LiveBudget budget, AdvisorDbContext db, Guid conv, IServiceScope scope)> SetupAsync(Microsoft.Extensions.Time.Testing.FakeTimeProvider clock, IOptions<LiveOptions> o)
    {
        await f.ResetDatabaseAsync();
        var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdvisorDbContext>();
        var conv = new Conversation { Id = Guid.NewGuid(), BatDau = Now.UtcDateTime };
        db.Add(conv);
        await db.SaveChangesAsync();
        return (new LiveBudget(db, o, clock), db, conv.Id, scope);
    }

    private static LiveSessionRecord Rec(Guid conv, DateTime start, int? seconds) => new()
    {
        Id = Guid.NewGuid(), ConversationId = conv, Model = "m", BatDau = start,
        KetThuc = seconds is null ? null : start.AddSeconds(seconds.Value), SoGiay = seconds ?? 0,
    };

    [Fact]
    public async Task Budget_counts_finished_and_open_sessions_of_vietnam_day()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(Now);
        var (budget, db, conv, scope) = await SetupAsync(clock, Opts(budget: 10));
        using var _ = scope;
        // Ngày VN hôm trước (23:59 VN = 16:59 UTC): không tính.
        db.Add(Rec(conv, Now.UtcDateTime.AddMinutes(-61), 600));
        // Hôm nay (VN): 00:30 VN = 17:30 UTC, xong sau 6 phút.
        db.Add(Rec(conv, Now.UtcDateTime.AddMinutes(-30), 360));
        await db.SaveChangesAsync();
        Assert.True(await budget.HasMinutesLeftAsync(default)); // 6 < 10

        db.Add(Rec(conv, Now.UtcDateTime.AddMinutes(-4), null)); // đang mở 4 phút
        await db.SaveChangesAsync();
        Assert.False(await budget.HasMinutesLeftAsync(default)); // 6 + 4 = 10, không còn
    }

    [Fact]
    public async Task Open_session_older_than_max_minutes_counts_as_max()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(Now);
        var (budget, db, conv, scope) = await SetupAsync(clock, Opts(budget: 11, max: 10));
        using var _ = scope;
        db.Add(Rec(conv, Now.UtcDateTime.AddMinutes(-50), null)); // mở từ 50 phút trước (cùng ngày VN)
        await db.SaveChangesAsync();
        Assert.True(await budget.HasMinutesLeftAsync(default));   // chỉ tính 10 < 11
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.True(await budget.HasMinutesLeftAsync(default));   // vẫn 10, không tăng
        var b2 = new LiveBudget(db, Opts(budget: 10, max: 10), clock);
        Assert.False(await b2.HasMinutesLeftAsync(default));
    }

    [Fact]
    public async Task Finish_sets_end_and_seconds()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(Now);
        var (budget, db, conv, scope) = await SetupAsync(clock, Opts());
        using var _ = scope;
        var rec = await budget.StartAsync(conv, "gemini-x", default);
        clock.Advance(TimeSpan.FromSeconds(90.2));
        await budget.FinishAsync(rec.Id, default);
        var saved = await db.Set<LiveSessionRecord>().AsNoTracking().SingleAsync(x => x.Id == rec.Id);
        Assert.Equal(91, saved.SoGiay);
        Assert.Equal(clock.GetUtcNow().UtcDateTime, saved.KetThuc);
        Assert.Equal("gemini-x", saved.Model);
    }

    [Fact]
    public async Task Reset_never_moves_clock_backwards()
    {
        f.Clock.Advance(TimeSpan.FromMinutes(30));
        var advanced = f.Clock.GetUtcNow();
        await f.ResetDatabaseAsync();
        await f.ResetDatabaseAsync();
        Assert.True(f.Clock.GetUtcNow() >= advanced);
    }
}
