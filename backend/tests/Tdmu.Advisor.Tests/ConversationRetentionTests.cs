using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Tdmu.Advisor.Api.Features.Conversations;
using Tdmu.Advisor.Api.Features.Live;
using Tdmu.Advisor.Api.Infrastructure;
using Tdmu.Advisor.Tests.Infrastructure;

namespace Tdmu.Advisor.Tests;

[Collection("api")]
public class ConversationRetentionTests(ApiFactory f)
{
    private static IConfiguration Cfg(params (string, string)[] kv) =>
        new ConfigurationBuilder().AddInMemoryCollection(kv.Select(x => new KeyValuePair<string, string?>(x.Item1, x.Item2))).Build();

    private async Task SeedAsync(Action<AdvisorDbContext> seed)
    {
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdvisorDbContext>();
        seed(db);
        await db.SaveChangesAsync();
    }

    private async Task<T> QueryAsync<T>(Func<AdvisorDbContext, Task<T>> q)
    {
        using var scope = f.Services.CreateScope();
        return await q(scope.ServiceProvider.GetRequiredService<AdvisorDbContext>());
    }

    private async Task<int> PurgeAsync(DateTimeOffset now, IConfiguration cfg)
    {
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdvisorDbContext>();
        return await new ConversationRetention(db, cfg).PurgeAsync(now, CancellationToken.None);
    }

    private static Conversation Conv(DateTime batDau) => new() { Id = Guid.NewGuid(), BatDau = batDau };

    [Fact]
    public async Task Purge_deletes_only_older_than_retention()
    {
        await f.ResetDatabaseAsync();
        var now = new DateTimeOffset(2027, 6, 15, 0, 0, 0, TimeSpan.Zero);
        var old = Conv(new DateTime(2026, 6, 14, 23, 59, 0, DateTimeKind.Utc));
        var fresh = Conv(new DateTime(2026, 6, 15, 0, 1, 0, DateTimeKind.Utc));
        await SeedAsync(db =>
        {
            db.AddRange(old, fresh);
            db.Add(new Message { Id = Guid.NewGuid(), ConversationId = old.Id, NoiDung = "cũ" });
            db.Add(new Message { Id = Guid.NewGuid(), ConversationId = fresh.Id, NoiDung = "mới" });
            db.Add(new LiveSessionRecord { Id = Guid.NewGuid(), ConversationId = old.Id, Model = "m", BatDau = old.BatDau });
            db.Add(new LiveSessionRecord { Id = Guid.NewGuid(), ConversationId = fresh.Id, Model = "m", BatDau = fresh.BatDau });
        });

        var n = await PurgeAsync(now, Cfg(("Conversations:RetentionMonths", "12")));

        Assert.Equal(1, n);
        Assert.Equal([fresh.Id], await QueryAsync(db => db.Set<Conversation>().Select(c => c.Id).ToListAsync()));
        Assert.Equal([fresh.Id], await QueryAsync(db => db.Set<Message>().Select(m => m.ConversationId).ToListAsync()));
        Assert.Equal([fresh.Id], await QueryAsync(db => db.Set<LiveSessionRecord>().Select(m => m.ConversationId).ToListAsync()));
    }

    [Fact]
    public async Task Purge_keeps_tickets_and_nulls_conversation()
    {
        await f.ResetDatabaseAsync();
        var now = new DateTimeOffset(2027, 6, 15, 0, 0, 0, TimeSpan.Zero);
        var old = Conv(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var tk = new Ticket { Id = Guid.NewGuid(), ConversationId = old.Id, HoTen = "An", LienHe = "0912345678", LyDo = "Tư vấn" };
        await SeedAsync(db => { db.Add(old); db.Add(tk); });

        Assert.Equal(1, await PurgeAsync(now, Cfg()));

        var after = await QueryAsync(db => db.Set<Ticket>().SingleAsync(t => t.Id == tk.Id));
        Assert.Null(after.ConversationId);
        Assert.Equal("0912345678", after.LienHe);
    }

    [Fact]
    public async Task Purge_respects_configured_months_and_floor()
    {
        await f.ResetDatabaseAsync();
        var now = new DateTimeOffset(2027, 6, 15, 0, 0, 0, TimeSpan.Zero);
        var d40 = Conv(now.UtcDateTime.AddDays(-40));
        var d10 = Conv(now.UtcDateTime.AddDays(-10));
        await SeedAsync(db => db.AddRange(d40, d10));

        Assert.Equal(1, await PurgeAsync(now, Cfg(("Conversations:RetentionMonths", "1"))));
        Assert.Equal([d10.Id], await QueryAsync(db => db.Set<Conversation>().Select(c => c.Id).ToListAsync()));

        Assert.Equal(0, await PurgeAsync(now, Cfg(("Conversations:RetentionMonths", "0"))));
        Assert.Single(await QueryAsync(db => db.Set<Conversation>().ToListAsync()));
    }

    [Fact]
    public async Task Worker_purges_on_start_and_after_interval()
    {
        await f.ResetDatabaseAsync();
        var worker = new RetentionWorker(f.Services.GetRequiredService<IServiceScopeFactory>(),
            Cfg(("Conversations:RetentionMonths", "12"), ("Conversations:RetentionSweepHours", "24")),
            f.Clock, NullLogger<RetentionWorker>.Instance);

        var first = Conv(f.Clock.GetUtcNow().UtcDateTime.AddMonths(-13));
        await SeedAsync(db => db.Add(first));
        await worker.StartAsync(CancellationToken.None);
        try
        {
            Assert.True(await WaitGoneAsync(first.Id, advance: false), "lần quét khi khởi động không xóa");

            var second = Conv(f.Clock.GetUtcNow().UtcDateTime.AddMonths(-13));
            await SeedAsync(db => db.Add(second));
            // Worker có thể chưa kịp đăng ký bộ hẹn giờ nên tua đồng hồ lặp lại (chỉ tiến) trong lúc chờ.
            Assert.True(await WaitGoneAsync(second.Id, advance: true), "lần quét theo chu kỳ không xóa");
        }
        finally { await worker.StopAsync(CancellationToken.None); }
    }

    private async Task<bool> WaitGoneAsync(Guid id, bool advance)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (advance) f.Clock.Advance(TimeSpan.FromHours(24));
            if (!await QueryAsync(db => db.Set<Conversation>().AnyAsync(c => c.Id == id))) return true;
            await Task.Delay(50);
        }
        return false;
    }
}
