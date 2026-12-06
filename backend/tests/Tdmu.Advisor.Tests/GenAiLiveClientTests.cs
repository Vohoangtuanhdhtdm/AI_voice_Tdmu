using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using Google.GenAI.Types;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Tdmu.Advisor.Api.Features.Agent.Tools;
using Tdmu.Advisor.Api.Infrastructure.Gemini;
using Tdmu.Advisor.Api.Infrastructure.Gemini.Live;
using Tdmu.Advisor.Tests.Infrastructure;

namespace Tdmu.Advisor.Tests;

[Collection("api")]
public class GenAiLiveClientTests(ApiFactory f)
{
    private JsonArray Declarations()
    {
        using var s = f.Services.CreateScope();
        return s.ServiceProvider.GetRequiredService<ToolRegistry>().Declarations();
    }

    private LiveSessionConfig Config(string? handle = null) =>
        new("gemini-3.8-live", "Bạn là trợ lý tuyển sinh.", Declarations(), "Kore", handle);

    [Fact]
    public void ToSdkConfig_requests_audio_only_with_transcriptions_and_compression()
    {
        var c = GenAiLiveClient.ToSdkConfig(Config());
        Assert.Equal([Modality.Audio], c.ResponseModalities);
        Assert.NotNull(c.InputAudioTranscription);
        Assert.NotNull(c.OutputAudioTranscription);
        Assert.NotNull(c.ContextWindowCompression?.SlidingWindow);
    }

    [Fact]
    public void ToSdkConfig_sets_resumption_handle_only_when_resuming()
    {
        Assert.Null(GenAiLiveClient.ToSdkConfig(Config()).SessionResumption!.Handle);
        Assert.Equal("h-123", GenAiLiveClient.ToSdkConfig(Config("h-123")).SessionResumption!.Handle);
    }

    [Fact]
    public void ToSdkConfig_sets_voice_and_system_instruction()
    {
        var c = GenAiLiveClient.ToSdkConfig(Config());
        Assert.Equal("Kore", c.SpeechConfig!.VoiceConfig!.PrebuiltVoiceConfig!.VoiceName);
        Assert.Equal("Bạn là trợ lý tuyển sinh.", c.SystemInstruction!.Parts![0].Text);
    }

    [Fact]
    public void ToSdkConfig_declares_all_tools_with_lowercase_json_schema()
    {
        var decl = Declarations();
        var c = GenAiLiveClient.ToSdkConfig(Config());
        var fns = Assert.Single(c.Tools!).FunctionDeclarations!;
        Assert.Equal(8, fns.Count);
        Assert.Equal(decl.Select(d => (string)d!["name"]!).Order(), fns.Select(x => x.Name!).Order());
        foreach (var d in decl)
        {
            var fn = fns.Single(x => x.Name == (string)d!["name"]!);
            Assert.Equal((string)d!["description"]!, fn.Description);
            var schema = Assert.IsAssignableFrom<JsonNode>(fn.ParametersJsonSchema);
            Assert.True(JsonNode.DeepEquals(d["parameters"], schema), $"Schema của {fn.Name} khác: {schema.ToJsonString()}");
            Assert.Null(fn.Parameters);
        }
    }

    private static LiveServerMessage Content(LiveServerContent c) => new() { ServerContent = c };

    [Fact]
    public void ToEvents_maps_inline_audio()
    {
        var msg = Content(new() { ModelTurn = new Google.GenAI.Types.Content { Parts = [new Part { InlineData = new Blob { Data = [1, 2, 3, 4], MimeType = "audio/pcm;rate=24000" } }] } });
        var a = Assert.IsType<LiveAudio>(Assert.Single(GenAiLiveClient.ToEvents(msg)));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, a.Pcm24k);
    }

    [Fact]
    public void ToEvents_maps_transcriptions()
    {
        var events = GenAiLiveClient.ToEvents(Content(new()
        {
            InputTranscription = new Transcription { Text = "xin chào" },
            OutputTranscription = new Transcription { Text = "chào bạn" },
        })).ToList();
        Assert.Equal([new LiveInputTranscript("xin chào"), new LiveOutputTranscript("chào bạn")], events);
    }

    [Fact]
    public void ToEvents_maps_tool_call_args_to_json_object()
    {
        var msg = new LiveServerMessage
        {
            ToolCall = new LiveServerToolCall
            {
                FunctionCalls =
                [
                    new FunctionCall { Id = "c1", Name = "tra_diem_chuan", Args = new() { ["nganh"] = "CNTT", ["nam"] = 2026 } },
                    new FunctionCall { Id = null, Name = "tim_nganh", Args = null },
                ],
            },
        };
        var call = Assert.IsType<LiveToolCall>(Assert.Single(GenAiLiveClient.ToEvents(msg)));
        Assert.Equal(2, call.Calls.Count);
        Assert.Equal("c1", call.Calls[0].Id);
        Assert.Equal("tra_diem_chuan", call.Calls[0].Name);
        Assert.Equal("CNTT", (string)call.Calls[0].Args["nganh"]!);
        Assert.Equal(2026, (int)call.Calls[0].Args["nam"]!);
        Assert.Null(call.Calls[1].Id);
        Assert.Empty(call.Calls[1].Args);
    }

    [Fact]
    public void ToEvents_maps_tool_call_args_from_deserialized_json_elements()
    {
        // Args do SDK giải mã từ JSON nên giá trị là JsonElement.
        var args = JsonSerializer.Deserialize<Dictionary<string, object>>("""{"nganh":"CNTT","nam":2026,"ds":[1,2]}""")!;
        var msg = new LiveServerMessage { ToolCall = new() { FunctionCalls = [new FunctionCall { Name = "x", Args = args }] } };
        var call = Assert.IsType<LiveToolCall>(Assert.Single(GenAiLiveClient.ToEvents(msg)));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"nganh":"CNTT","nam":2026,"ds":[1,2]}"""), call.Calls[0].Args));
    }

    [Fact]
    public void ToEvents_maps_interrupted()
    {
        Assert.IsType<LiveInterrupted>(Assert.Single(GenAiLiveClient.ToEvents(Content(new() { Interrupted = true }))));
        Assert.Empty(GenAiLiveClient.ToEvents(Content(new() { Interrupted = false })));
    }

    [Fact]
    public void ToEvents_maps_turn_complete()
    {
        Assert.IsType<LiveTurnComplete>(Assert.Single(GenAiLiveClient.ToEvents(Content(new() { TurnComplete = true }))));
    }

    [Fact]
    public void ToEvents_maps_resumption_handle_only_when_resumable()
    {
        var ok = new LiveServerMessage { SessionResumptionUpdate = new() { NewHandle = "h2", Resumable = true } };
        Assert.Equal(new LiveResumptionHandle("h2"), Assert.Single(GenAiLiveClient.ToEvents(ok)));
        var no = new LiveServerMessage { SessionResumptionUpdate = new() { NewHandle = "h3", Resumable = false } };
        Assert.Empty(GenAiLiveClient.ToEvents(no));
        var empty = new LiveServerMessage { SessionResumptionUpdate = new() { NewHandle = null, Resumable = true } };
        Assert.Empty(GenAiLiveClient.ToEvents(empty));
    }

    [Fact]
    public void ToEvents_maps_go_away_time_left()
    {
        var e = Assert.IsType<LiveGoAway>(Assert.Single(GenAiLiveClient.ToEvents(new LiveServerMessage { GoAway = new() { TimeLeft = "12.5s" } })));
        Assert.Equal(TimeSpan.FromSeconds(12.5), e.TimeLeft);
        var none = Assert.IsType<LiveGoAway>(Assert.Single(GenAiLiveClient.ToEvents(new LiveServerMessage { GoAway = new() })));
        Assert.Null(none.TimeLeft);
    }

    [Fact]
    public void ToEvents_orders_content_before_interrupted_and_turn_complete()
    {
        var msg = Content(new()
        {
            TurnComplete = true,
            Interrupted = true,
            OutputTranscription = new Transcription { Text = "b" },
            InputTranscription = new Transcription { Text = "a" },
            ModelTurn = new Google.GenAI.Types.Content { Parts = [new Part { InlineData = new Blob { Data = [9] } }, new Part { Text = "bỏ qua" }] },
        });
        var types = GenAiLiveClient.ToEvents(msg).Select(e => e.GetType()).ToList();
        Assert.Equal([typeof(LiveAudio), typeof(LiveInputTranscript), typeof(LiveOutputTranscript), typeof(LiveInterrupted), typeof(LiveTurnComplete)], types);
    }

    [Fact]
    public void ToEvents_ignores_setup_and_usage_messages()
    {
        Assert.Empty(GenAiLiveClient.ToEvents(new LiveServerMessage { SetupComplete = new() }));
    }

    [Fact]
    public void ToSdkResponse_converts_json_object_to_plain_dictionary()
    {
        var r = GenAiLiveClient.ToSdkResponse(JsonNode.Parse("""{"s":"x","n":5,"d":1.5,"b":true,"z":null,"o":{"k":[1,"a"]}}""")!.AsObject());
        Assert.Equal("x", r["s"]);
        Assert.Equal(5L, r["n"]);
        Assert.Equal(1.5, r["d"]);
        Assert.Equal(true, r["b"]);
        Assert.Null(r["z"]);
        var o = Assert.IsType<Dictionary<string, object?>>(r["o"]);
        Assert.Equal(new List<object?> { 1L, "a" }, o["k"]);
    }

    [Fact]
    public async Task ConnectAsync_without_api_key_throws_not_configured()
    {
        using var c = new GenAiLiveClient(Options.Create(new GeminiOptions { ApiKey = "" }), Options.Create(new LiveOptions()),
            NullLogger<GenAiLiveClient>.Instance);
        await Assert.ThrowsAsync<GeminiNotConfiguredException>(() => c.ConnectAsync(Config(), default));
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public void MapConnectError_maps_auth_handshake_status_to_not_configured(int status)
    {
        var ex = new WebSocketException($"The server returned status code '{status}' when status code '101' was expected.");
        Assert.IsType<GeminiNotConfiguredException>(GenAiLiveClient.MapConnectError(ex));
    }

    [Theory]
    [InlineData(404)]
    [InlineData(429)]
    [InlineData(503)]
    public void MapConnectError_maps_other_handshake_status_to_unavailable(int status)
    {
        var ex = new WebSocketException($"The server returned status code '{status}' when status code '101' was expected.");
        var u = Assert.IsType<GeminiUnavailableException>(GenAiLiveClient.MapConnectError(ex));
        Assert.Equal(status, u.Status);
    }

    [Fact]
    public void MapConnectError_maps_invalid_key_close_to_not_configured()
    {
        var ex = new InvalidOperationException("Server closed the WebSocket connection: [PolicyViolation] API key not valid. Please pass a valid API key.");
        Assert.IsType<GeminiNotConfiguredException>(GenAiLiveClient.MapConnectError(ex));
    }

    [Fact]
    public void MapConnectError_maps_quota_close_to_429_and_other_errors_to_unavailable()
    {
        var quota = new InvalidOperationException("Server closed the WebSocket connection: [InternalServerError] You exceeded your current quota (RESOURCE_EXHAUSTED).");
        Assert.Equal(429, Assert.IsType<GeminiUnavailableException>(GenAiLiveClient.MapConnectError(quota)).Status);
        var other = new System.IO.IOException("reset");
        var u = Assert.IsType<GeminiUnavailableException>(GenAiLiveClient.MapConnectError(other));
        Assert.Null(u.Status);
        Assert.Same(other, u.InnerException);
    }

    [Fact]
    public void LiveOptions_defaults_match_global_constraints()
    {
        var o = f.Services.GetRequiredService<IOptions<LiveOptions>>().Value;
        Assert.Equal("Live", LiveOptions.Section);
        Assert.Equal("gemini-3.8-live", o.Model);
        Assert.Equal("gemini-3.1-flash-live-preview", o.FallbackModel);
        Assert.Equal("Kore", o.Voice);
        Assert.Equal(10, o.MaxSessionMinutes);
        Assert.Equal(300, o.DailyMinuteBudget);
        Assert.Equal(20, o.MaxConcurrentSessions);
        Assert.Equal(6, o.ContextTurns);
        Assert.Equal(10, o.ConnectTimeoutSeconds);
    }

    [Fact]
    public void ApiFactory_replaces_live_client_with_fake()
    {
        Assert.Same(f.Live, f.Services.GetRequiredService<ILiveClient>());
    }

    [Fact]
    public async Task FakeLiveClient_records_connects_fails_then_hands_out_queued_sessions()
    {
        var fake = new FakeLiveClient { FailConnect = new GeminiUnavailableException(503), FailConnectTimes = 1 };
        var queued = new FakeLiveSession();
        fake.Sessions.Enqueue(() => queued);
        await Assert.ThrowsAsync<GeminiUnavailableException>(() => fake.ConnectAsync(Config(), default));
        var s = await fake.ConnectAsync(Config("h"), default);
        Assert.Same(queued, s);
        Assert.Equal(2, fake.Connects.Count);
        Assert.Equal("h", fake.Connects[1].ResumeHandle);
        Assert.IsType<FakeLiveSession>(await fake.ConnectAsync(Config(), default));
    }

    [Fact]
    public async Task FakeLiveSession_records_input_and_streams_emitted_events()
    {
        var s = new FakeLiveSession();
        await s.SendAudioAsync(new byte[] { 1, 2 }, default);
        await s.SendTextTurnAsync("chào", default);
        await s.SendToolResponsesAsync([new LiveToolResponse("1", "tim_nganh", new JsonObject { ["ok"] = true })], default);
        s.Emit(new LiveTurnComplete());
        s.Complete();
        var events = new List<LiveEvent>();
        await foreach (var e in s.ReceiveAsync(default)) events.Add(e);
        Assert.Equal([new LiveTurnComplete()], events);
        Assert.Equal(2, s.AudioBytes);
        Assert.Equal(["chào"], s.Texts);
        Assert.Equal("tim_nganh", Assert.Single(s.ToolResponses).Name);
        await s.DisposeAsync();
        Assert.True(s.Disposed);
    }

    [Fact]
    public async Task FakeLiveSession_fail_throws_after_emitted_events()
    {
        var s = new FakeLiveSession();
        s.Emit(new LiveInputTranscript("a"));
        s.Fail(new GeminiUnavailableException(null));
        var events = new List<LiveEvent>();
        await Assert.ThrowsAsync<GeminiUnavailableException>(async () => { await foreach (var e in s.ReceiveAsync(default)) events.Add(e); });
        Assert.Single(events);
    }
}
