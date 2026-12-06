using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Tdmu.Advisor.Tests.Infrastructure;

/// <summary>Dữ liệu tuyển sinh tối thiểu dùng chung cho test chat và Live.</summary>
public static class KbSeed
{
    public static async Task<Guid> CreateAsync(HttpClient c, string slug, object body)
    {
        var res = await c.PostAsJsonAsync($"/api/admin/kb/{slug}", body);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("logicalId").GetGuid();
    }

    /// <summary>Xóa DB rồi tạo mùa 2026, ngành CNTT, phương thức THPT và một điểm chuẩn; <paramref name="publish"/> thì xuất bản.
    /// Trả về client admin đã đăng nhập.</summary>
    public static async Task<HttpClient> SeedReleaseAsync(ApiFactory f, bool publish = true)
    {
        await f.ResetDatabaseAsync();
        var c = await AuthHelper.AdminClientAsync(f);
        await CreateAsync(c, "mua-tuyen-sinh", new { nam = 2026, laHienTai = true });
        var cntt = await CreateAsync(c, "nganh", new { maNganh = "7480201", ten = "Công nghệ thông tin", tenGoiKhac = new[] { "CNTT" } });
        var thpt = await CreateAsync(c, "phuong-thuc", new { ma = "THPT", ten = "Xét điểm thi tốt nghiệp THPT", thangDiem = 30 });
        await CreateAsync(c, "diem-chuan", new { nganhLid = cntt, nam = 2026, phuongThucLid = thpt, diem = 21.5, nguonTen = "Thông báo điểm chuẩn 2026", nguonUrl = "https://x.test/dc" });
        if (publish)
            Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync("/api/admin/releases", new { ghiChu = "x" })).StatusCode);
        return c;
    }
}
