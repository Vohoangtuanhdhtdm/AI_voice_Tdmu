using System.Net;
using Tdmu.Advisor.Tests.Infrastructure;

namespace Tdmu.Advisor.Tests;

[Collection("api")]
public class CorsTests(ApiFactory f)
{
    private static HttpRequestMessage Preflight(string path, string origin)
    {
        var req = new HttpRequestMessage(HttpMethod.Options, path);
        req.Headers.Add("Origin", origin);
        req.Headers.Add("Access-Control-Request-Method", "POST");
        req.Headers.Add("Access-Control-Request-Headers", "content-type");
        return req;
    }

    [Theory]
    [InlineData("/api/chat")]
    [InlineData("/api/tickets")]
    [InlineData("/api/messages/00000000-0000-0000-0000-000000000001/danh-gia")]
    public async Task Preflight_from_allowed_origin_gets_allow_origin(string path)
    {
        var res = await f.CreateClient().SendAsync(Preflight(path, ApiFactory.AllowedOrigin));
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        Assert.Equal(ApiFactory.AllowedOrigin, Assert.Single(res.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.Contains("POST", string.Join(",", res.Headers.GetValues("Access-Control-Allow-Methods")));
    }

    [Fact]
    public async Task Preflight_from_other_origin_has_no_allow_origin()
    {
        var res = await f.CreateClient().SendAsync(Preflight("/api/chat", "https://evil.example"));
        Assert.False(res.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Simple_request_from_allowed_origin_gets_allow_origin()
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/public/nganh");
        req.Headers.Add("Origin", ApiFactory.AllowedOrigin);
        var res = await f.CreateClient().SendAsync(req);
        Assert.Equal(ApiFactory.AllowedOrigin, Assert.Single(res.Headers.GetValues("Access-Control-Allow-Origin")));
    }
}
