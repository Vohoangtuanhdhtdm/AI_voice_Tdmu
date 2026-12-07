using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Tdmu.Advisor.Api.Features.Conversations;
using Tdmu.Advisor.Api.Features.Live;
using Tdmu.Advisor.Api.Infrastructure;
using Tdmu.Advisor.Api.Infrastructure.Gemini.Live;
using Tdmu.Advisor.Tests.Infrastructure;

namespace Tdmu.Advisor.Tests;

[Collection("api")]
public class StatsEndpointTests(ApiFactory f)
{
    // Mọi ngày suy ra từ đồng hồ dùng chung: chỉ đẩy tiến tới 12:00 giờ VN kế tiếp (không bao giờ lùi).
    private DateTimeOffset Now;
    private DateOnly TodayVn;
    private DateTime Day => VnNoonUtc(TodayVn.AddDays(-3)).UtcDateTime;
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static DateTimeOffset VnNoonUtc(DateOnly d) => new DateTimeOffset(d.Year, d.Month, d.Day, 5, 0, 0, TimeSpan.Zero);

    private async Task ResetAsync()
    {
        await f.ResetDatabaseAsync();
        var now = f.Clock.GetUtcNow();
        var today = VietnamDateRange.TodayVn(f.Clock);
        var noon = VnNoonUtc(today);
        if (noon < now) noon = VnNoonUtc(today.AddDays(1));
        f.Clock.SetUtcNow(noon);
        Now = noon;
        TodayVn = VietnamDateRange.TodayVn(f.Clock);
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

    private Ticket Tk(Guid conv) =>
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
        Assert.Equal(D(TodayVn), days[^1].GetProperty("ngay").GetString());
        Assert.Equal(D(TodayVn.AddDays(-29)), days[0].GetProperty("ngay").GetString());
        Assert.Equal(D(TodayVn), s.GetProperty("den").GetString());
        Assert.Equal(0, s.GetProperty("chuDeHayHoi").GetArrayLength());
        Assert.Equal(0, s.GetProperty("cauChuaTraLoiDuoc").GetArrayLength());
    }

    [Fact]
    public async Task Stats_groups_days_in_vietnam_time()
    {
        await ResetAsync();
        var d10 = TodayVn.AddDays(-5);
        var d11 = d10.AddDays(1);
        // 16:30Z = 23:30 VN cùng ngày d10; 17:30Z = 00:30 VN ngày d11.
        var boundary = new DateTime(d10.Year, d10.Month, d10.Day, 0, 0, 0, DateTimeKind.Utc);
        await SeedAsync(db => db.AddRange(
            Conv(boundary.AddHours(16).AddMinutes(30), "chat"),
            Conv(boundary.AddHours(17).AddMinutes(30), "live")));
        var s = await StatsAsync($"?tu={D(d10.AddDays(-1))}&den={D(d10.AddDays(2))}");
        var days = s.GetProperty("hoiThoaiTheoNgay").EnumerateArray().ToDictionary(d => d.GetProperty("ngay").GetString()!);
        Assert.Equal(4, days.Count);
        Assert.Equal(1, days[D(d10)].GetProperty("chat").GetInt32());
        Assert.Equal(0, days[D(d10)].GetProperty("live").GetInt32());
        Assert.Equal(0, days[D(d11)].GetProperty("chat").GetInt32());
        Assert.Equal(1, days[D(d11)].GetProperty("live").GetInt32());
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
        var yDay = TodayVn.AddDays(-1);
        var today = Conv(Now.UtcDateTime.AddHours(-2), "live");
        var yesterday = Conv(VnNoonUtc(yDay).UtcDateTime, "live");
        await SeedAsync(db => db.AddRange(today, yesterday,
            new LiveSessionRecord { Id = Guid.NewGuid(), ConversationId = today.Id, Model = "m", BatDau = today.BatDau, KetThuc = today.BatDau.AddSeconds(90), SoGiay = 90 },
            new LiveSessionRecord { Id = Guid.NewGuid(), ConversationId = yesterday.Id, Model = "m", BatDau = yesterday.BatDau, KetThuc = yesterday.BatDau.AddSeconds(30), SoGiay = 30 }));
        var s = await StatsAsync($"?tu={D(yDay)}&den={D(TodayVn)}");
        Assert.Equal(2.0, s.GetProperty("phutLiveTrongKhoang").GetDouble());
        Assert.Equal(1.5, s.GetProperty("phutLiveHomNay").GetDouble());
        Assert.Equal(300, s.GetProperty("nganSachPhutNgay").GetInt32());
    }

    [Fact]
    public async Task Stats_live_today_matches_budget_open_and_playground()
    {
        await ResetAsync();
        var closed = Conv(Now.UtcDateTime.AddHours(-3), "live");
        var play = Conv(Now.UtcDateTime.AddHours(-2), "live", hoiThu: true);
        var open = Conv(Now.UtcDateTime.AddSeconds(-120), "live");
        var tooLong = Conv(Now.UtcDateTime.AddHours(-1), "live"); // mở quá lâu: bị chặn ở MaxSessionMinutes
        await SeedAsync(db => db.AddRange(closed, play, open, tooLong,
            new LiveSessionRecord { Id = Guid.NewGuid(), ConversationId = closed.Id, Model = "m", BatDau = closed.BatDau, KetThuc = closed.BatDau.AddSeconds(60), SoGiay = 60 },
            new LiveSessionRecord { Id = Guid.NewGuid(), ConversationId = play.Id, Model = "m", BatDau = play.BatDau, KetThuc = play.BatDau.AddSeconds(30), SoGiay = 30 },
            new LiveSessionRecord { Id = Guid.NewGuid(), ConversationId = open.Id, Model = "m", BatDau = open.BatDau },
            new LiveSessionRecord { Id = Guid.NewGuid(), ConversationId = tooLong.Id, Model = "m", BatDau = tooLong.BatDau }));
        var cap = f.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<LiveOptions>>().Value.MaxSessionMinutes * 60;
        var s = await StatsAsync();
        var expected = Math.Round((60 + 30 + 120 + cap) / 60.0, 1);
        Assert.Equal(expected, s.GetProperty("phutLiveHomNay").GetDouble());
        // Khoảng thống kê: chỉ phiên đã đóng của hội thoại thật.
        Assert.Equal(1.0, s.GetProperty("phutLiveTrongKhoang").GetDouble());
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
