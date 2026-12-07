using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Tdmu.Advisor.Api.Features.Conversations;
using Tdmu.Advisor.Api.Infrastructure;
using Tdmu.Advisor.Tests.Infrastructure;

namespace Tdmu.Advisor.Tests;

[Collection("api")]
public class AdminConversationEndpointsTests(ApiFactory f)
{
    private static readonly DateTime Base = new(2027, 1, 10, 3, 0, 0, DateTimeKind.Utc);

    private async Task SeedAsync(Action<AdvisorDbContext> seed)
    {
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdvisorDbContext>();
        seed(db);
        await db.SaveChangesAsync();
    }

    private static Conversation Conv(DateTime batDau, string kenh = "chat", bool hoiThu = false) =>
        new() { Id = Guid.NewGuid(), KenhDauTien = kenh, BatDau = batDau, LaHoiThu = hoiThu };

    private static Message Msg(Guid conv, string vaiTro, string noiDung, DateTime taoLuc, short danhGia = 0, bool coLoi = false,
        string? toolCalls = null, string? latency = null) =>
        new()
        {
            Id = Guid.NewGuid(), ConversationId = conv, VaiTro = vaiTro, NoiDung = noiDung, TaoLuc = taoLuc,
            DanhGia = danhGia, CoLoi = coLoi,
            ToolCalls = toolCalls is null ? null : JsonNode.Parse(toolCalls),
            LatencyMs = latency is null ? null : JsonNode.Parse(latency),
        };

    private static Ticket Tk(Guid? conv, DateTime taoLuc) =>
        new() { Id = Guid.NewGuid(), ConversationId = conv, HoTen = "An", LienHe = "0912345678", LyDo = "Cần tư vấn", TaoLuc = taoLuc };

    private async Task<JsonElement> ListAsync(string query = "")
    {
        var c = await AuthHelper.AdminClientAsync(f);
        var r = await c.GetAsync("/api/admin/conversations" + query);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static List<Guid> Ids(JsonElement list) =>
        list.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();

    [Fact]
    public async Task List_requires_admin()
    {
        await f.ResetDatabaseAsync();
        var r = await f.CreateClient().GetAsync("/api/admin/conversations");
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task List_excludes_playground_and_sorts_newest_first()
    {
        await f.ResetDatabaseAsync();
        var old = Conv(Base); var newer = Conv(Base.AddHours(2)); var play = Conv(Base.AddHours(1), hoiThu: true);
        await SeedAsync(db => db.AddRange(old, newer, play));
        var list = await ListAsync();
        Assert.Equal(2, list.GetProperty("total").GetInt32());
        Assert.Equal([newer.Id, old.Id], Ids(list));
    }

    [Fact]
    public async Task List_filters_by_vietnam_date()
    {
        await f.ResetDatabaseAsync();
        var a = Conv(new DateTime(2027, 1, 10, 16, 30, 0, DateTimeKind.Utc));
        var b = Conv(new DateTime(2027, 1, 10, 17, 30, 0, DateTimeKind.Utc));
        await SeedAsync(db => db.AddRange(a, b));
        Assert.Equal([a.Id], Ids(await ListAsync("?tu=2027-01-10&den=2027-01-10")));
        Assert.Equal([b.Id], Ids(await ListAsync("?tu=2027-01-11&den=2027-01-11")));
    }

    [Theory]
    [InlineData("?tu=2027-02-01&den=2027-01-01")]
    [InlineData("?tu=2026-01-01&den=2027-06-01")]
    [InlineData("?tu=abc")]
    public async Task List_rejects_bad_range(string query)
    {
        await f.ResetDatabaseAsync();
        var c = await AuthHelper.AdminClientAsync(f);
        var r = await c.GetAsync("/api/admin/conversations" + query);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("Khoảng ngày không hợp lệ", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
    }

    [Fact]
    public async Task List_filters_kenh_rating_and_not_found()
    {
        await f.ResetDatabaseAsync();
        var plain = Conv(Base); var live = Conv(Base.AddMinutes(1), "live"); var bad = Conv(Base.AddMinutes(2));
        var nf = Conv(Base.AddMinutes(3)); var ok = Conv(Base.AddMinutes(4));
        await SeedAsync(db =>
        {
            db.AddRange(plain, live, bad, nf, ok);
            db.Add(Msg(bad.Id, "assistant", "x", Base, danhGia: -1));
            db.Add(Msg(nf.Id, "assistant", "x", Base, toolCalls: """[{"name":"tra_diem_chuan","args":{},"ket_qua":"khong_tim_thay"}]"""));
            db.Add(Msg(ok.Id, "assistant", "x", Base, toolCalls: """[{"name":"tra_diem_chuan","args":{},"ket_qua":"ok"}]"""));
        });
        Assert.Equal([live.Id], Ids(await ListAsync("?kenh=live")));
        Assert.Equal([bad.Id], Ids(await ListAsync("?danhGiaXau=true")));
        Assert.Equal([nf.Id], Ids(await ListAsync("?khongTimThay=true")));
    }

    [Fact]
    public async Task List_item_fields()
    {
        await f.ResetDatabaseAsync();
        var full = Conv(Base.AddHours(1)); var empty = Conv(Base);
        await SeedAsync(db =>
        {
            db.AddRange(full, empty);
            db.Add(Msg(full.Id, "assistant", "Chào bạn", Base));
            db.Add(Msg(full.Id, "user", "Câu hỏi đầu", Base.AddSeconds(1)));
            db.Add(Msg(full.Id, "assistant", "Trả lời", Base.AddSeconds(2)));
            db.Add(Msg(full.Id, "user", "Câu hỏi hai", Base.AddSeconds(3)));
            db.Add(Msg(full.Id, "assistant", "Trả lời hai", Base.AddSeconds(4)));
            db.Add(Tk(full.Id, Base));
        });
        var items = (await ListAsync()).GetProperty("items").EnumerateArray().ToList();
        var f1 = items.Single(x => x.GetProperty("id").GetGuid() == full.Id);
        Assert.Equal(5, f1.GetProperty("soTin").GetInt32());
        Assert.Equal("Câu hỏi đầu", f1.GetProperty("cauHoiDau").GetString());
        Assert.True(f1.GetProperty("coTicket").GetBoolean());
        Assert.False(f1.GetProperty("coDanhGiaXau").GetBoolean());
        var e1 = items.Single(x => x.GetProperty("id").GetGuid() == empty.Id);
        Assert.Equal(0, e1.GetProperty("soTin").GetInt32());
        Assert.Equal(JsonValueKind.Null, e1.GetProperty("cauHoiDau").ValueKind);
        Assert.False(e1.GetProperty("coTicket").GetBoolean());
    }

    [Fact]
    public async Task List_clamps_paging()
    {
        await f.ResetDatabaseAsync();
        await SeedAsync(db => { for (var i = 0; i < 25; i++) db.Add(Conv(Base.AddMinutes(i))); });
        var a = await ListAsync("?pageSize=500");
        Assert.Equal(25, a.GetProperty("items").GetArrayLength()); Assert.Equal(25, a.GetProperty("total").GetInt32());
        var b = await ListAsync("?page=0&pageSize=10");
        Assert.Equal(10, b.GetProperty("items").GetArrayLength()); Assert.Equal(25, b.GetProperty("total").GetInt32());
        var c = await ListAsync("?page=3&pageSize=10");
        Assert.Equal(5, c.GetProperty("items").GetArrayLength()); Assert.Equal(25, c.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task List_one_sided_date_range_defaults()
    {
        await f.ResetDatabaseAsync();
        var today = Api.Features.Conversations.VietnamDateRange.TodayVn(f.Clock);
        DateTime Noon(DateOnly d) => DateTime.SpecifyKind(d.ToDateTime(new TimeOnly(12, 0)).AddHours(-7), DateTimeKind.Utc); // 12:00 VN -> UTC
        // Chỉ có tu: den = hôm nay.
        var old = Conv(Noon(today.AddDays(-10))); var recent = Conv(Noon(today.AddDays(-2))); var now = Conv(Noon(today));
        // Chỉ có den: tu = den - 29 ngày.
        var den = today.AddDays(-100);
        var first = Conv(Noon(den.AddDays(-29))); var tooOld = Conv(Noon(den.AddDays(-30))); var last = Conv(Noon(den)); var after = Conv(Noon(den.AddDays(1)));
        await SeedAsync(db => db.AddRange(old, recent, now, first, tooOld, last, after));
        var a = Ids(await ListAsync($"?tu={today.AddDays(-2):yyyy-MM-dd}"));
        Assert.Equal(new[] { now.Id, recent.Id }.OrderBy(x => x), a.OrderBy(x => x));
        var b = Ids(await ListAsync($"?den={den:yyyy-MM-dd}"));
        Assert.Equal(new[] { last.Id, first.Id }.OrderBy(x => x), b.OrderBy(x => x));
    }

    [Fact]
    public async Task List_huge_page_is_clamped()
    {
        await f.ResetDatabaseAsync();
        await SeedAsync(db => { for (var i = 0; i < 3; i++) db.Add(Conv(Base.AddMinutes(i))); });
        var r = await ListAsync("?page=2147483647");
        Assert.Equal(0, r.GetProperty("items").GetArrayLength()); Assert.Equal(3, r.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Detail_returns_messages_tools_latency_and_tickets()
    {
        await f.ResetDatabaseAsync();
        var conv = Conv(Base);
        await SeedAsync(db =>
        {
            db.Add(conv);
            db.Add(Msg(conv.Id, "assistant", "Trả lời", Base.AddSeconds(2),
                toolCalls: """[{"name":"tra_diem_chuan","args":{},"ket_qua":"ok"}]""", latency: """{"total":1234}"""));
            db.Add(Msg(conv.Id, "user", "Hỏi", Base.AddSeconds(1)));
            db.Add(Tk(conv.Id, Base));
        });
        var c = await AuthHelper.AdminClientAsync(f);
        var r = await c.GetAsync($"/api/admin/conversations/{conv.Id}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var d = await r.Content.ReadFromJsonAsync<JsonElement>();
        var msgs = d.GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal(["user", "assistant"], msgs.Select(m => m.GetProperty("vaiTro").GetString()).ToArray());
        Assert.Equal("tra_diem_chuan", msgs[1].GetProperty("toolCalls")[0].GetProperty("name").GetString());
        Assert.Equal(1234, msgs[1].GetProperty("latencyMs").GetProperty("total").GetInt32());
        Assert.Equal("0912345678", d.GetProperty("tickets")[0].GetProperty("lienHe").GetString());
    }

    [Fact]
    public async Task Detail_404_for_unknown_and_playground()
    {
        await f.ResetDatabaseAsync();
        var play = Conv(Base, hoiThu: true);
        await SeedAsync(db => db.Add(play));
        var c = await AuthHelper.AdminClientAsync(f);
        foreach (var id in new[] { Guid.NewGuid(), play.Id })
        {
            var r = await c.GetAsync($"/api/admin/conversations/{id}");
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
            Assert.Equal("Không tìm thấy hội thoại", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        }
    }
}
