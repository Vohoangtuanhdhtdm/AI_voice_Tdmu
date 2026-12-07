using Microsoft.Extensions.Options;
using Tdmu.Advisor.Api.Features.Agent.Tools;
using Tdmu.Advisor.Api.Infrastructure.Gemini;
using Tdmu.Advisor.Api.Infrastructure.Gemini.Live;

namespace Tdmu.Advisor.Api.Features.Evaluation;

/// <summary>Cấu hình máy chủ đang hiệu lực, để bộ đánh giá (eval/) ghi lại cho mỗi lần chạy.</summary>
public record EvalConfigResponse(string RetrievalMode, string[] EnabledTools, string ChatModel, string FallbackChatModel,
    string LiveModel, string LiveFallbackModel);

public static class EvalConfigEndpoints
{
    public static void MapEvalConfigEndpoints(this RouteGroupBuilder admin) =>
        admin.MapGet("/danh-gia/cau-hinh", (ToolRegistry tools, IOptions<RagOptions> rag, IOptions<AgentOptions> agent, IOptions<LiveOptions> live) =>
        {
            var names = tools.Declarations().Select(d => (string)d!["name"]!).Order(StringComparer.Ordinal).ToArray();
            return Results.Ok(new EvalConfigResponse(rag.Value.RetrievalMode, names, agent.Value.ChatModel, agent.Value.FallbackChatModel,
                live.Value.Model, live.Value.FallbackModel));
        });
}
