using Microsoft.Extensions.Options;
using Tdmu.Advisor.Api.Features.Agent.Tools;

namespace Tdmu.Advisor.Api.Infrastructure.Gemini;

public static class AgentRagOptionsSetup
{
    public static readonly string[] RetrievalModes = ["hybrid", "dense"];

    /// <summary>Đăng ký Agent và Rag kèm kiểm tra giá trị khi khởi động (sai cấu hình thì ứng dụng không chạy).</summary>
    public static IServiceCollection AddAgentAndRagOptions(this IServiceCollection services, IConfiguration config)
    {
        services.AddOptions<AgentOptions>().Bind(config.GetSection(AgentOptions.Section)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<AgentOptions>, AgentOptionsValidator>();
        services.AddOptions<RagOptions>().Bind(config.GetSection(RagOptions.Section))
            .Validate(o => RetrievalModes.Contains(o.RetrievalMode),
                $"Rag:RetrievalMode phải là một trong: {string.Join(", ", RetrievalModes)}.")
            .ValidateOnStart();
        return services;
    }
}

/// <summary>Agent:EnabledTools chỉ được chứa tên tool đã đăng ký trong DI.</summary>
public class AgentOptionsValidator(IServiceScopeFactory scopes) : IValidateOptions<AgentOptions>
{
    public ValidateOptionsResult Validate(string? name, AgentOptions options)
    {
        if (options.EnabledTools is not { Length: > 0 }) return ValidateOptionsResult.Success;
        using var scope = scopes.CreateScope();
        var known = scope.ServiceProvider.GetServices<IAgentTool>().Select(t => t.Name).ToHashSet();
        var unknown = options.EnabledTools.Where(t => !known.Contains(t)).ToArray();
        return unknown.Length == 0 ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail($"Agent:EnabledTools có tool không tồn tại: {string.Join(", ", unknown)}.");
    }
}
