using Microsoft.EntityFrameworkCore;
using Tdmu.Advisor.Api.Infrastructure;

namespace Tdmu.Advisor.Api.Features.Conversations;

/// <summary>Xóa hội thoại quá hạn lưu giữ. Message và live_session bị xóa theo (cascade); ticket được giữ, conversation_id về null (SET NULL).</summary>
public class ConversationRetention(AdvisorDbContext db, IConfiguration config)
{
    public async Task<int> PurgeAsync(DateTimeOffset now, CancellationToken ct)
    {
        var months = Math.Max(1, config.GetValue<int?>("Conversations:RetentionMonths") ?? 12);
        var cutoff = now.UtcDateTime.AddMonths(-months);
        return await db.Set<Conversation>().Where(c => c.BatDau < cutoff).ExecuteDeleteAsync(ct);
    }
}
