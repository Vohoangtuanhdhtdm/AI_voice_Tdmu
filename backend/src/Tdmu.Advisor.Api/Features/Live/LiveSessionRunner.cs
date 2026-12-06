using Tdmu.Advisor.Api.Features.KnowledgeBase;
using Tdmu.Advisor.Api.Infrastructure.Gemini.Live;

namespace Tdmu.Advisor.Api.Features.Live;

/// <summary>Thông tin một phiên Live đã bắt tay xong. <see cref="Gemini"/> là phiên Gemini đầu tiên; endpoint dispose nó.</summary>
public record LiveSessionContext(Guid ConversationId, KbScope Scope, string SystemInstruction, string Model, ILiveSession Gemini, Guid LiveSessionId);

/// <summary>Cầu nối client ↔ Gemini cho một phiên (scoped).
/// Bản tạm (Task 3): chỉ chuyển audio client tới Gemini cho tới <c>stop</c> hoặc khi client đóng; Task 4 hoàn thiện.</summary>
public class LiveSessionRunner
{
    public async Task RunAsync(LiveSocket socket, LiveSessionContext ctx, CancellationToken ct)
    {
        while (true)
        {
            switch (await socket.ReceiveAsync(ct))
            {
                case ClientClosed:
                    return;
                case ClientJson { Json: var j } when (string?)j["type"] == "stop":
                    return;
                case ClientAudio a:
                    await ctx.Gemini.SendAudioAsync(a.Pcm, ct);
                    break;
            }
        }
    }
}
