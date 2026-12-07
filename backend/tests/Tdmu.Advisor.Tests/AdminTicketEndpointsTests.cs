using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tdmu.Advisor.Api.Features.Conversations;
using Tdmu.Advisor.Api.Infrastructure;
using Tdmu.Advisor.Tests.Infrastructure;

namespace Tdmu.Advisor.Tests;

[Collection("api")]
public class AdminTicketEndpointsTests(ApiFactory f)
{
    private static readonly DateTime Base = new(2027, 1, 10, 3, 0, 0, DateTimeKind.Utc);

    private async Task SeedAsync(Action<AdvisorDbContext> seed)
    {
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdvisorDbContext>();
        seed(db);
        await db.SaveChangesAsync();
    }

    private static Ticket Tk(string trangThai, DateTime taoLuc, Guid? conv = null) =>
        new() { Id = Guid.NewGuid(), ConversationId = conv, HoTen = "An", LienHe = "0912345678", LyDo = "Cần tư vấn", TrangThai = trangThai, TaoLuc = taoLuc };

    private async Task<JsonElement> ListAsync(string query = "")
    {
        var c = await AuthHelper.AdminClientAsync(f);
        var r = await c.GetAsync("/api/admin/tickets" + query);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static List<Guid> Ids(JsonElement list) =>
        list.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();

    [Fact]
    public async Task Tickets_require_admin()
    {
        await f.ResetDatabaseAsync();
        var c = f.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/admin/tickets")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await c.PatchAsJsonAsync($"/api/admin/tickets/{Guid.NewGuid()}", new { trangThai = "xong" })).StatusCode);
    }

    [Fact]
    public async Task Tickets_on_playground_conversation_are_not_listed_or_counted()
    {
        await f.ResetDatabaseAsync();
        var play = new Conversation { Id = Guid.NewGuid(), BatDau = Base, LaHoiThu = true };
        var real = new Conversation { Id = Guid.NewGuid(), BatDau = Base };
        var onPlay = Tk("moi", Base, play.Id); var onReal = Tk("moi", Base.AddHours(1), real.Id); var orphan = Tk("moi", Base.AddHours(2));
        await SeedAsync(db => db.AddRange(play, real, onPlay, onReal, orphan));
        var list = await ListAsync();
        Assert.Equal(2, list.GetProperty("total").GetInt32());
        Assert.Equal([orphan.Id, onReal.Id], Ids(list));
    }

    [Fact]
    public async Task Tickets_sorted_by_status_then_newest()
    {
        await f.ResetDatabaseAsync();
        var xongNew = Tk("xong", Base.AddHours(5)); var moiOld = Tk("moi", Base);
        var moiNew = Tk("moi", Base.AddHours(1)); var dxl = Tk("dang_xu_ly", Base.AddHours(9));
        var xongOld = Tk("xong", Base.AddHours(2));
        await SeedAsync(db => db.AddRange(xongNew, moiOld, moiNew, dxl, xongOld));
        var list = await ListAsync();
        Assert.Equal(5, list.GetProperty("total").GetInt32());
        Assert.Equal([moiNew.Id, moiOld.Id, dxl.Id, xongNew.Id, xongOld.Id], Ids(list));
    }

    [Fact]
    public async Task Tickets_filter_by_status()
    {
        await f.ResetDatabaseAsync();
        var a = Tk("xong", Base); var b = Tk("moi", Base);
        await SeedAsync(db => db.AddRange(a, b));
        var list = await ListAsync("?trangThai=xong");
        Assert.Equal([a.Id], Ids(list));
        Assert.Equal(1, list.GetProperty("total").GetInt32());
        var r = await (await AuthHelper.AdminClientAsync(f)).GetAsync("/api/admin/tickets?trangThai=abc");
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("Trạng thái không hợp lệ", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Patch_updates_status()
    {
        await f.ResetDatabaseAsync();
        var t = Tk("moi", Base);
        await SeedAsync(db => db.Add(t));
        var r = await (await AuthHelper.AdminClientAsync(f)).PatchAsJsonAsync($"/api/admin/tickets/{t.Id}", new { trangThai = "dang_xu_ly" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(t.Id, body.GetProperty("id").GetGuid());
        Assert.Equal("dang_xu_ly", body.GetProperty("trangThai").GetString());
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdvisorDbContext>();
        Assert.Equal("dang_xu_ly", (await db.Set<Ticket>().AsNoTracking().SingleAsync(x => x.Id == t.Id)).TrangThai);
    }

    [Fact]
    public async Task Patch_rejects_invalid_and_unknown()
    {
        await f.ResetDatabaseAsync();
        var t = Tk("moi", Base);
        await SeedAsync(db => db.Add(t));
        var c = await AuthHelper.AdminClientAsync(f);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PatchAsJsonAsync($"/api/admin/tickets/{t.Id}", new { trangThai = "dong" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PatchAsJsonAsync($"/api/admin/tickets/{t.Id}", new { })).StatusCode);
        var r = await c.PatchAsJsonAsync($"/api/admin/tickets/{Guid.NewGuid()}", new { trangThai = "xong" });
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Contains("Không tìm thấy ticket", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Ticket_without_conversation_is_listed()
    {
        await f.ResetDatabaseAsync();
        var t = Tk("moi", Base);
        await SeedAsync(db => db.Add(t));
        var item = (await ListAsync()).GetProperty("items")[0];
        Assert.Equal(JsonValueKind.Null, item.GetProperty("conversationId").ValueKind);
        Assert.Equal("0912345678", item.GetProperty("lienHe").GetString());
    }

    [Fact]
    public async Task Huge_page_is_clamped_for_tickets_and_conversations()
    {
        await f.ResetDatabaseAsync();
        var conv = new Conversation { Id = Guid.NewGuid(), KenhDauTien = "chat", BatDau = Base };
        await SeedAsync(db => { db.Add(conv); db.Add(Tk("moi", Base)); db.Add(Tk("xong", Base)); });
        var c = await AuthHelper.AdminClientAsync(f);
        foreach (var (url, total) in new[] { ("/api/admin/tickets", 2), ("/api/admin/conversations", 1) })
        {
            var r = await c.GetAsync($"{url}?page=2147483647&pageSize=100");
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            var body = await r.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(0, body.GetProperty("items").GetArrayLength());
            Assert.Equal(total, body.GetProperty("total").GetInt32());
        }
    }
}
