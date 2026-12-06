using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tdmu.Advisor.Api.Features.Agent.Tools;
using Tdmu.Advisor.Api.Infrastructure.Gemini;
using Tdmu.Advisor.Api.Infrastructure.Gemini.Live;
using Tdmu.Advisor.Tests.Infrastructure;
using Xunit.Abstractions;

namespace Tdmu.Advisor.Tests;

/// <summary>
/// Smoke test Live duy nhất gọi Gemini thật (WebSocket BidiGenerateContent qua GenAiLiveClient). Chỉ chạy khi có GEMINI_API_KEY:
/// <c>GEMINI_API_KEY=... dotnet test backend --filter FullyQualifiedName~GeminiLiveSmokeTests</c>. CI loại bằng <c>Category!=GeminiLive</c>.
/// </summary>
[Trait("Category", "GeminiLive")]
public class GeminiLiveSmokeTests(ITestOutputHelper output)
{
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(20);

    [GeminiLiveFact]
    public async Task Live_session_answers_text_turn_with_audio()
    {
        var f = new RealGeminiApiFactory();
        await f.InitializeAsync();
        try
        {
            await RunAsync(f);
        }
        finally
        {
            foreach (var w in f.Warnings) output.WriteLine(w);
            await ((IAsyncLifetime)f).DisposeAsync();
        }
    }

    private async Task RunAsync(RealGeminiApiFactory f)
    {
        var opt = f.Services.GetRequiredService<IOptions<LiveOptions>>().Value;
        var client = f.Services.GetRequiredService<ILiveClient>();
        Assert.IsType<GenAiLiveClient>(client);
        JsonArray decl;
        using (var scope = f.Services.CreateScope())
            decl = scope.ServiceProvider.GetRequiredService<ToolRegistry>().Declarations();

        ILiveSession session;
        string model = opt.Model;
        try
        {
            session = await client.ConnectAsync(Config(opt, model, decl), default);
        }
        catch (GeminiUnavailableException ex) when (ex.Status is 429 or 503 && opt.FallbackModel.Length > 0)
        {
            output.WriteLine($"{model} trả {ex.Status}; chuyển sang {opt.FallbackModel}.");
            model = opt.FallbackModel;
            session = await client.ConnectAsync(Config(opt, model, decl), default);
        }
        output.WriteLine($"Model trả lời: {model}");

        await using (session)
        {
            await session.SendTextTurnAsync("Xin chào, bạn là ai?", default);
            using var cts = new CancellationTokenSource(AnswerTimeout);
            int audioChunks = 0, audioBytes = 0;
            var transcript = "";
            var turnComplete = false;
            try
            {
                await foreach (var e in session.ReceiveAsync(cts.Token))
                {
                    switch (e)
                    {
                        case LiveAudio a: audioChunks++; audioBytes += a.Pcm24k.Length; break;
                        case LiveOutputTranscript t: transcript += t.Text; break;
                        case LiveTurnComplete: turnComplete = true; break;
                    }
                    if (turnComplete) break;
                }
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
            output.WriteLine($"Audio: {audioChunks} mảnh, {audioBytes} byte; transcript ra: {transcript}");
            Assert.True(audioChunks > 0, "Không nhận được audio trong 20 giây.");
            Assert.True(turnComplete, "Không nhận được turnComplete trong 20 giây.");
        }
    }

    private static LiveSessionConfig Config(LiveOptions opt, string model, JsonArray decl) =>
        new(model, "Bạn là trợ lý tư vấn tuyển sinh của Trường Đại học Thủ Dầu Một. Trả lời ngắn gọn bằng tiếng Việt.",
            (JsonArray)decl.DeepClone(), opt.Voice, null);
}
