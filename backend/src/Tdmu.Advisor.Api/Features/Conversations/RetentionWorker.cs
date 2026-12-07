namespace Tdmu.Advisor.Api.Features.Conversations;

public class RetentionWorker(IServiceScopeFactory scopes, IConfiguration config, TimeProvider time, ILogger<RetentionWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromHours(Math.Max(1, config.GetValue<int?>("Conversations:RetentionSweepHours") ?? 24));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var deleted = await scope.ServiceProvider.GetRequiredService<ConversationRetention>()
                    .PurgeAsync(time.GetUtcNow(), stoppingToken);
                if (deleted > 0) log.LogInformation("Đã xóa {Count} hội thoại quá hạn lưu giữ", deleted);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                log.LogError(ex, "Quét xóa hội thoại quá hạn thất bại; sẽ thử lại sau {Hours} giờ", interval.TotalHours);
            }
            try { await Task.Delay(interval, time, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}
