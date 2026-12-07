namespace Tdmu.Advisor.Api.Infrastructure.Http;

/// <summary>CORS cho widget nhúng: danh sách <c>Cors:AllowedOrigins</c> dùng chung với kiểm tra Origin của <c>/ws/live</c>. Danh sách rỗng thì mọi origin khác bị từ chối.</summary>
public static class CorsSetup
{
    public const string WidgetPolicy = "widget";
    public const string AllowedOriginsKey = "Cors:AllowedOrigins";

    public static IServiceCollection AddWidgetCors(this IServiceCollection services, IConfiguration config)
    {
        var origins = (config.GetSection(AllowedOriginsKey).Get<string[]>() ?? [])
            .Select(o => o.Trim().TrimEnd('/')).Where(o => o.Length > 0).ToArray();
        return services.AddCors(o => o.AddPolicy(WidgetPolicy, p =>
        {
            if (origins.Length > 0) p.WithOrigins(origins);
            p.WithMethods("GET", "POST").WithHeaders("Content-Type");
        }));
    }
}
