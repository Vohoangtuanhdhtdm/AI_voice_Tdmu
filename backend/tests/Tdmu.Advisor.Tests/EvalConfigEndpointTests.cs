using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tdmu.Advisor.Api.Features.Agent.Tools;
using Tdmu.Advisor.Api.Infrastructure.Gemini;
using Tdmu.Advisor.Tests.Infrastructure;

namespace Tdmu.Advisor.Tests;

[Collection("api")]
public class EvalConfigEndpointTests(ApiFactory f)
{
    [Fact]
    public async Task Returns_active_config_for_admin()
    {
        var c = await AuthHelper.AdminClientAsync(f);
        var res = await c.GetAsync("/api/admin/danh-gia/cau-hinh");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var j = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("hybrid", j.GetProperty("retrievalMode").GetString());
        var tools = j.GetProperty("enabledTools").EnumerateArray().Select(x => x.GetString()!).ToArray();
        Assert.Equal(8, tools.Length);
        Assert.Equal(tools.Order(StringComparer.Ordinal), tools);
        using var s = f.Services.CreateScope();
        var agent = s.ServiceProvider.GetRequiredService<IOptions<AgentOptions>>().Value;
        Assert.Equal(agent.ChatModel, j.GetProperty("chatModel").GetString());
        Assert.Equal(agent.FallbackChatModel, j.GetProperty("fallbackChatModel").GetString());
        Assert.False(string.IsNullOrEmpty(j.GetProperty("liveModel").GetString()));
        Assert.False(string.IsNullOrEmpty(j.GetProperty("liveFallbackModel").GetString()));
    }

    [Fact]
    public async Task Anonymous_gets_401()
    {
        var res = await f.CreateClient().GetAsync("/api/admin/danh-gia/cau-hinh");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    private sealed class StubTool(string name) : IAgentTool
    {
        public string Name => name;
        public JsonObject Declaration => new() { ["name"] = name };
        public Task<ToolResult> InvokeAsync(JsonObject args, ToolContext ctx, CancellationToken ct) => Task.FromResult(ToolResult.Error());
    }

    private static IOptions<T> Resolve<T>(Dictionary<string, string?> cfg) where T : class
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(cfg).Build();
        var services = new ServiceCollection();
        foreach (var n in new[] { "tra_lich_tuyen_sinh", "chuyen_tiep_can_bo", "tra_diem_chuan", "tra_to_hop", "tim_nganh", "tra_hoc_phi", "tim_kiem_tri_thuc", "tra_chi_tieu" })
            services.AddSingleton<IAgentTool>(new StubTool(n));
        services.AddAgentAndRagOptions(config);
        return services.BuildServiceProvider().GetRequiredService<IOptions<T>>();
    }

    [Fact]
    public void Options_validation_rejects_unknown_mode_and_unknown_tool()
    {
        Assert.Equal("dense", Resolve<RagOptions>(new() { ["Rag:RetrievalMode"] = "dense" }).Value.RetrievalMode);
        Assert.Throws<OptionsValidationException>(() => Resolve<RagOptions>(new() { ["Rag:RetrievalMode"] = "sparse" }).Value);
        Assert.Throws<OptionsValidationException>(() => Resolve<AgentOptions>(new() { ["Agent:EnabledTools:0"] = "khong_ton_tai" }).Value);
        Assert.Equal(["tim_nganh"], Resolve<AgentOptions>(new() { ["Agent:EnabledTools:0"] = "tim_nganh" }).Value.EnabledTools);
    }
}
