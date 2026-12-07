using System.Text.Json.Nodes;

namespace Tdmu.Advisor.Api.Infrastructure.Gemini.Live;

/// <summary>Cấu hình một phiên Live. <paramref name="FunctionDeclarations"/> lấy từ <c>ToolRegistry.Declarations()</c>;
/// <paramref name="ResumeHandle"/> null khi mở phiên mới.</summary>
public record LiveSessionConfig(string Model, string SystemInstruction, JsonArray FunctionDeclarations, string Voice, string? ResumeHandle);

public record LiveToolResponse(string? Id, string Name, JsonObject Response);

public record LiveFunctionCall(string? Id, string Name, JsonObject Args);

public abstract record LiveEvent;

/// <summary>Audio ra: PCM16 little-endian 24 kHz mono.</summary>
public record LiveAudio(byte[] Pcm24k) : LiveEvent;

public record LiveInputTranscript(string Text) : LiveEvent;

public record LiveOutputTranscript(string Text) : LiveEvent;

public record LiveToolCall(IReadOnlyList<LiveFunctionCall> Calls) : LiveEvent;

public record LiveInterrupted : LiveEvent;

public record LiveTurnComplete : LiveEvent;

public record LiveResumptionHandle(string Handle) : LiveEvent;

public record LiveGoAway(TimeSpan? TimeLeft) : LiveEvent;
