using System.Text.Json;
using System.Text.Json.Nodes;
using Tdmu.Advisor.Api.Features.Agent.Tools;
using Tdmu.Advisor.Api.Features.KnowledgeBase;

namespace Tdmu.Advisor.Api.Features.Live;

/// <summary>Khung <c>start</c> của client. <paramref name="Consent"/> false khi thiếu trường.</summary>
public record LiveStart(Guid? ConversationId, bool Consent, KbScope Scope, string? AccessToken, string? ResumeHandle);

/// <summary>Khung JSON của giao thức <c>/ws/live</c> (camelCase, luôn có <c>type</c>).</summary>
public static class LiveProtocol
{
    /// <summary>null nếu <c>type</c> khác <c>"start"</c> hoặc một trường sai kiểu. Trường thiếu hoặc null được coi như bỏ trống.</summary>
    public static LiveStart? ParseStart(JsonObject o)
    {
        if (!TryString(o, "type", out var type) || type != "start") return null;

        Guid? conversationId = null;
        if (!TryString(o, "conversationId", out var cid)) return null;
        if (cid is not null)
        {
            if (!Guid.TryParse(cid, out var g)) return null;
            conversationId = g;
        }

        var consent = false;
        if (o["consent"] is { } c)
        {
            if (c.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False)) return null;
            consent = c.GetValue<bool>();
        }

        if (!TryString(o, "scope", out var scopeText)) return null;
        KbScope scope;
        if (scopeText is null || string.Equals(scopeText, "published", StringComparison.OrdinalIgnoreCase)) scope = KbScope.Published;
        else if (string.Equals(scopeText, "draft", StringComparison.OrdinalIgnoreCase)) scope = KbScope.Draft;
        else return null;

        if (!TryString(o, "accessToken", out var token)) return null;
        if (!TryString(o, "resumeHandle", out var handle)) return null;
        return new LiveStart(conversationId, consent, scope,
            string.IsNullOrEmpty(token) ? null : token, string.IsNullOrEmpty(handle) ? null : handle);
    }

    /// <summary>false nếu trường có mặt mà không phải chuỗi; <paramref name="value"/> null khi thiếu hoặc null.</summary>
    private static bool TryString(JsonObject o, string name, out string? value)
    {
        value = null;
        var node = o[name];
        if (node is null) return true;
        if (node.GetValueKind() != JsonValueKind.String) return false;
        value = node.GetValue<string>();
        return true;
    }

    public static JsonObject Ready(Guid conversationId, string model) =>
        new() { ["type"] = "ready", ["conversationId"] = conversationId.ToString(), ["model"] = model };

    public static JsonObject ResumeHandle(string h) => new() { ["type"] = "resume_handle", ["handle"] = h };

    public static JsonObject TranscriptIn(string t) => new() { ["type"] = "transcript_in", ["text"] = t };

    public static JsonObject TranscriptOut(string t) => new() { ["type"] = "transcript_out", ["text"] = t };

    /// <param name="state">"start" hoặc "end".</param>
    public static JsonObject ToolStatus(string name, string state) => new() { ["type"] = "tool_status", ["name"] = name, ["state"] = state };

    public static JsonObject Citations(IEnumerable<NguonRef> items) => new()
    {
        ["type"] = "citations",
        ["items"] = new JsonArray(items.Select(n => (JsonNode)new JsonObject { ["ten"] = n.Ten, ["url"] = n.Url }).ToArray()),
    };

    public static JsonObject Interrupted() => new() { ["type"] = "interrupted" };

    public static JsonObject TurnEnd(Guid messageId) => new() { ["type"] = "turn_end", ["messageId"] = messageId.ToString() };

    /// <param name="reason">het_ngan_sach | qua_tai | gemini_loi.</param>
    public static JsonObject FallbackToChat(string reason) => new() { ["type"] = "fallback_to_chat", ["reason"] = reason };

    /// <param name="code">yeu_cau_khong_hop_le | can_dong_y | khong_co_quyen | chua_xuat_ban | het_thoi_gian.</param>
    public static JsonObject Error(string code, string title) => new() { ["type"] = "error", ["code"] = code, ["title"] = title };
}
