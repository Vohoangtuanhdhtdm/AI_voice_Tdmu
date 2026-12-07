using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Tdmu.Advisor.Api.Features.Conversations;
using Tdmu.Advisor.Api.Features.Live;
using Tdmu.Advisor.Api.Infrastructure;
using Tdmu.Advisor.Tests.Infrastructure;

namespace Tdmu.Advisor.Tests;

[Collection("api")]
public class StatsEndpointTests(ApiFactory f)
{
    private static readonly DateTimeOffset Now = new(2027, 1, 15, 5, 0, 0, TimeSpan.Zero); // 12:00 giờ VN
    private static readonly DateTime Day = new(2027, 1, 12, 3, 0, 0, DateTimeKind.Utc);

    private async Task ResetAsync()
    {
        await f.ResetDatabaseAsync();
        if (f.Clock.GetUtcNow() < Now) f.Clock.SetUtcNow(Now);
    }

    private async Task SeedAsync(Action<AdvisorDbContext> seed)
    {
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdvisorDbContext>();
        seed(db);
        await db.SaveChangesAsync();
    }

    private static Conversation Conv(DateTime batDau, string kenh = "chat", bool hoiThu = false) =>
        new() { Id = Guid.NewGuid(), KenhDauTien = kenh, BatDau = batDau, LaHoiThu = hoiThu };

    private static Message Msg(Guid conv, string vaiTro, string noiDung, DateTime taoLuc, short danhGia = 0, bool coLoi = false, string? toolCalls = null) =>
        new()
        {
            Id = Guid.NewGuid(), ConversationId = conv, VaiTro = vaiTro, NoiDung = noiDung, TaoLuc = taoLuc, DanhGia = danhGia, CoLoi = coLoi,
            ToolCalls = toolCalls is null ? null : JsonNode.Parse(toolCalls),
        };

    private static Ticket Tk(Guid conv) =>
        new() { Id = Guid.NewGuid(), ConversationId = conv, HoTen = "An", LienHe = "0912345678", LyDo = "Cần tư vấn", TaoLuc = Day };

    private async Task<JsonElement> StatsAsync(string query = "")
    {
        var c = await AuthHelper.AdminClientAsync(f);
        var r = await c.GetAsync("/api/admin/thong-ke" + query);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Stats_require_admin()
    {
        await ResetAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.CreateClient().GetAsync("/api/admin/thong-ke")).StatusCode);
    }

    [Fact]
    public async Task Stats_empty_returns_nulls_and_zero_days()
    {
        await ResetAsync();
        var s = await StatsAsync();
        Assert.Equal(0, s.GetProperty("tongHoiThoai").GetInt32());
        Assert.Equal(JsonValueKind.Null, s.GetProperty("tyLeChuyenCanBo").ValueKind);
        Assert.Equal(JsonValueKind.Null, s.GetProperty("tyLeDanhGiaXau").ValueKind);
        var days = s.GetProperty("hoiThoaiTheoNgay").EnumerateArray().ToList();
        Assert.Equal(30, days.Count);
        Assert.All(days, d => { Assert.Equal(0, d.GetProperty("chat").GetInt32()); Assert.Equal(0, d.GetProperty("live").GetInt32()); });
        Assert.Equal("2027-01-15", days[^1].GetProperty("ngay").GetString());
        Assert.Equal("2026-12-17", days[0].GetProperty("ngay").GetString());
        Assert.Equal("2027-01-15", s.GetProperty("den").GetString());
        Assert.Equal(0, s.GetProperty("chuDeHayHoi").GetArrayLength());
        Assert.Equal(0, s.GetProperty("cauChuaTraLoiDuoc").GetArrayLength());
    }

    [Fact]
    public async Task Stats_groups_days_in_vietnam_time()
    {
        await ResetAsync();
        await SeedAsync(db => db.AddRange(
            Conv(new DateTime(2027, 1, 10, 16, 30, 0, DateTimeKind.Utc), "chat"),
            Conv(new DateTime(2027, 1, 10, 17, 30, 0, DateTimeKind.Utc), "live")));
        var s = await StatsAsync("?tu=2027-01-09&den=2027-01-12");
        var days = s.GetProperty("hoiThoaiTheoNgay").EnumerateArray().ToDictionary(d => d.GetProperty("ngay").GetString()!);
        Assert.Equal(4, days.Count);
        Assert.Equal(1, days["2027-01-10"].GetProperty("chat").GetInt32());
        Assert.Equal(0, days["2027-01-10"].GetProperty("live").GetInt32());
        Assert.Equal(0, days["2027-01-11"].GetProperty("chat").GetInt32());
        Assert.Equal(1, days["2027-01-11"].GetProperty("live").GetInt32());
        Assert.Equal(2, s.GetProperty("tongHoiThoai").GetInt32());
    }

    [Fact]
    public async Task Stats_rates_topics_and_unanswered()
    {
        await ResetAsync();
        var c1 = Conv(Day); var c2 = Conv(Day.AddMinutes(1)); var c3 = Conv(Day.AddMinutes(2)); var c4 = Conv(Day.AddMinutes(3));
        const string diem = """[{"name":"tra_diem_chuan","args":{},"ket_qua":"ok"}]""";
        const string phi = """[{"name":"tra_hoc_phi","args":{},"ket_qua":"ok"}]""";
        const string nf = """[{"name":"tra_nganh","args":{},"ket_qua":"khong_tim_thay"}]""";
        await SeedAsync(db => db.AddRange(c1, c2, c3, c4, Tk(c1.Id),
            Msg(c1.Id, "user", "điểm chuẩn?", Day), Msg(c1.Id, "assistant", "a", Day.AddSeconds(1), 1, toolCalls: diem),
            Msg(c2.Id, "user", "điểm chuẩn 2?", Day), Msg(c2.Id, "assistant", "b", Day.AddSeconds(1), 1, toolCalls: diem),
            Msg(c3.Id, "user", "điểm chuẩn 3?", Day), Msg(c3.Id, "assistant", "c", Day.AddSeconds(1), 1, toolCalls: diem),
            Msg(c4.Id, "user", "học phí?", Day), Msg(c4.Id, "assistant", "d", Day.AddSeconds(1), -1, toolCalls: phi),
            Msg(c1.Id, "user", "ngành vũ trụ học?", Day.AddMinutes(10)), Msg(c1.Id, "assistant", "không có", Day.AddMinutes(10).AddSeconds(1), toolCalls: nf),
            Msg(c2.Id, "user", "câu gây lỗi", Day.AddMinutes(20)), Msg(c2.Id, "assistant", "", Day.AddMinutes(20).AddSeconds(1), coLoi: true)));
        var s = await StatsAsync();
        Assert.Equal(4, s.GetProperty("tongHoiThoai").GetInt32());
        Assert.Equal(0.25, s.GetProperty("tyLeChuyenCanBo").GetDouble());
        Assert.Equal(3, s.GetProperty("soDanhGiaTot").GetInt32());
        Assert.Equal(1, s.GetProperty("soDanhGiaXau").GetInt32());
        Assert.Equal(0.25, s.GetProperty("tyLeDanhGiaXau").GetDouble());
        var top = s.GetProperty("chuDeHayHoi")[0];
        Assert.Equal("tra_diem_chuan", top.GetProperty("tool").GetString());
        Assert.Equal(3, top.GetProperty("soLan").GetInt32());
        var un = s.GetProperty("cauChuaTraLoiDuoc").EnumerateArray().ToList();
        Assert.Equal(["câu gây lỗi", "ngành vũ trụ học?"], un.Select(x => x.GetProperty("cauHoi").GetString()).ToArray());
        Assert.Equal(c2.Id, un[0].GetProperty("conversationId").GetGuid());
    }

    [Fact]
    public async Task Stats_excludes_playground()
    {
        await ResetAsync();
        var real = Conv(Day); var play = Conv(Day, hoiThu: true);
        await SeedAsync(db => db.AddRange(real, play, Tk(play.Id),
            Msg(play.Id, "user", "hỏi thử", Day), Msg(play.Id, "assistant", "x", Day.AddSeconds(1), -1,
                toolCalls: """[{"name":"tra_hoc_phi","ket_qua":"khong_tim_thay"}]"""),
            new LiveSessionRecord { Id = Guid.NewGuid(), ConversationId = play.Id, Model = "m", BatDau = Day, SoGiay = 600 }));
        var s = await StatsAsync();
        Assert.Equal(1, s.GetProperty("tongHoiThoai").GetInt32());
        Assert.Equal(0.0, s.GetProperty("tyLeChuyenCanBo").GetDouble());
        Assert.Equal(0, s.GetProperty("soDanhGiaXau").GetInt32());
        Assert.Equal(JsonValueKind.Null, s.GetProperty("tyLeDanhGiaXau").ValueKind);
        Assert.Equal(0, s.GetProperty("chuDeHayHoi").GetArrayLength());
        Assert.Equal(0, s.GetProperty("cauChuaTraLoiDuoc").GetArrayLength());
        Assert.Equal(0.0, s.GetProperty("phutLiveTrongKhoang").GetDouble());
    }

    [Fact]
    public async Task Stats_live_minutes()
    {
        await ResetAsync();
        var today = Conv(new DateTime(2027, 1, 15, 3, 0, 0, DateTimeKind.Utc), "live");
        var yesterday = Conv(new DateTime(2027, 1, 14, 3, 0, 0, DateTimeKind.Utc), "live");
        await SeedAsync(db => db.AddRange(today, yesterday,
            new LiveSessionRecord { Id = Guid.NewGuid(), ConversationId = today.Id, Model = "m", BatDau = today.BatDau, SoGiay = 90 },
            new LiveSessionRecord { Id = Guid.NewGuid(), ConversationId = yesterday.Id, Model = "m", BatDau = yesterday.BatDau, SoGiay = 30 }));
        var s = await StatsAsync("?tu=2027-01-14&den=2027-01-15");
        Assert.Equal(2.0, s.GetProperty("phutLiveTrongKhoang").GetDouble());
        Assert.Equal(1.5, s.GetProperty("phutLiveHomNay").GetDouble());
        Assert.Equal(300, s.GetProperty("nganSachPhutNgay").GetInt32());
    }

    [Theory]
    [InlineData("?tu=2027-01-10&den=2027-01-09")]
    [InlineData("?tu=abc")]
    [InlineData("?tu=2025-01-01&den=2027-01-01")]
    public async Task Stats_rejects_bad_range(string query)
    {
        await ResetAsync();
        var r = await (await AuthHelper.AdminClientAsync(f)).GetAsync("/api/admin/thong-ke" + query);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("Khoảng ngày không hợp lệ", await r.Content.ReadAsStringAsync());
    }
}
