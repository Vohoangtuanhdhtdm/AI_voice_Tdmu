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
public class PublicConversationEndpointsTests(ApiFactory f)
{
    private async Task<List<Ticket>> TicketsAsync()
    {
        using var scope = f.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AdvisorDbContext>().Set<Ticket>().AsNoTracking().ToListAsync();
    }

    private async Task<Guid> NewConversationAsync()
    {
        using var scope = f.Services.CreateScope();
        var c = await scope.ServiceProvider.GetRequiredService<ConversationStore>().GetOrCreateAsync(null, "chat", false, null, null, default);
        return c.Id;
    }

    [Fact]
    public async Task Ticket_created_with_phone_or_email()
    {
        await f.ResetDatabaseAsync();
        var conv = await NewConversationAsync();
        var client = f.CreateClient();

        var r1 = await client.PostAsJsonAsync("/api/tickets", new { conversationId = conv, hoTen = "  Nguyễn An  ", lienHe = "091 234-5678", lyDo = "Cần tư vấn ngành CNTT" });
        Assert.Equal(HttpStatusCode.Created, r1.StatusCode);
        Assert.True((await r1.Content.ReadFromJsonAsync<JsonElement>()).TryGetProperty("id", out _));
        var r2 = await client.PostAsJsonAsync("/api/tickets", new { hoTen = "Bình", lienHe = "binh@example.com" });
        Assert.Equal(HttpStatusCode.Created, r2.StatusCode);
        var r3 = await client.PostAsJsonAsync("/api/tickets", new { hoTen = "Chi", lienHe = "+84.912.345.678" });
        Assert.Equal(HttpStatusCode.Created, r3.StatusCode);

        var tickets = (await TicketsAsync()).OrderBy(t => t.TaoLuc).ToList();
        Assert.Equal(3, tickets.Count);
        Assert.Equal("Nguyễn An", tickets[0].HoTen);
        Assert.Equal(conv, tickets[0].ConversationId);
        Assert.Equal("Cần tư vấn ngành CNTT", tickets[0].LyDo);
        Assert.Equal("Người dùng yêu cầu gặp cán bộ tư vấn", tickets[1].LyDo);
    }

    public static TheoryData<string?, string?, string?> BadTickets() => new()
    {
        { "", "0912345678", null },
        { "   ", "0912345678", null },
        { new string('a', 101), "0912345678", null },
        { "An", "12345", null },
        { "An", "không-phải-liên-hệ", null },
        { "An", "a@b", null },
        { "An", "", null },
        { "An", null, null },
        { "An", "0912345678", new string('x', 501) },
        { "An", new string('a', 250) + "@b.vn", null }, // 255 ký tự
        { "An", "0٩١٢٣٤٥٦٧٨", null }, // chữ số Ả Rập-Ấn không phải số điện thoại
    };

    [Fact]
    public async Task Ticket_contact_longer_than_254_is_rejected_with_contact_message()
    {
        await f.ResetDatabaseAsync();
        var client = f.CreateClient();
        var ok = await client.PostAsJsonAsync("/api/tickets", new { hoTen = "An", lienHe = new string('a', 249) + "@b.vn" });
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);

        var res = await client.PostAsJsonAsync("/api/tickets", new { hoTen = "An", lienHe = new string('a', 250) + "@b.vn" });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var problem = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Vui lòng nhập số điện thoại hoặc email hợp lệ", problem.GetProperty("title").GetString());
        Assert.Single(await TicketsAsync());
    }

    [Theory]
    [MemberData(nameof(BadTickets))]
    public async Task Ticket_rejects_bad_contact_and_long_name(string? hoTen, string? lienHe, string? lyDo)
    {
        await f.ResetDatabaseAsync();
        var res = await f.CreateClient().PostAsJsonAsync("/api/tickets", new { hoTen, lienHe, lyDo });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var problem = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("title").GetString()));
        Assert.Empty(await TicketsAsync());
    }

    [Fact]
    public async Task Ticket_with_unknown_conversation_stores_null()
    {
        await f.ResetDatabaseAsync();
        var res = await f.CreateClient().PostAsJsonAsync("/api/tickets", new { conversationId = Guid.NewGuid(), hoTen = "An", lienHe = "0912345678" });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        Assert.Null(Assert.Single(await TicketsAsync()).ConversationId);
    }

    private async Task<Guid> AddMessageAsync(string role)
    {
        var conv = await NewConversationAsync();
        using var scope = f.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<ConversationStore>().AddAsync(conv, role, "chat", "nội dung", null, null, false, default)).Id;
    }

    private async Task<short> RatingOfAsync(Guid id)
    {
        using var scope = f.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<AdvisorDbContext>().Set<Message>().AsNoTracking().SingleAsync(m => m.Id == id)).DanhGia;
    }

    [Fact]
    public async Task Rating_updates_assistant_message()
    {
        await f.ResetDatabaseAsync();
        var id = await AddMessageAsync("assistant");
        var client = f.CreateClient();
        foreach (var v in new[] { 1, -1, 0 })
        {
            var res = await client.PostAsJsonAsync($"/api/messages/{id}/danh-gia", new { giaTri = v });
            Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
            Assert.Equal(v, await RatingOfAsync(id));
        }
    }

    [Fact]
    public async Task Rating_user_message_404()
    {
        await f.ResetDatabaseAsync();
        var id = await AddMessageAsync("user");
        var client = f.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync($"/api/messages/{id}/danh-gia", new { giaTri = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync($"/api/messages/{Guid.NewGuid()}/danh-gia", new { giaTri = 1 })).StatusCode);
        Assert.Equal(0, await RatingOfAsync(id));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(-2)]
    public async Task Rating_out_of_range_400(int value)
    {
        await f.ResetDatabaseAsync();
        var id = await AddMessageAsync("assistant");
        var res = await f.CreateClient().PostAsJsonAsync($"/api/messages/{id}/danh-gia", new { giaTri = value });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(0, await RatingOfAsync(id));
    }
}
