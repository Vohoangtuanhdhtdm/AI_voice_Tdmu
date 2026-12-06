using Microsoft.EntityFrameworkCore;
using Tdmu.Advisor.Api.Features.Conversations;

namespace Tdmu.Advisor.Api.Features.Live;

/// <summary>Một phiên giọng nói Live (bảng <c>live_session</c>). Chỉ lưu thời lượng, không lưu âm thanh.</summary>
public class LiveSessionRecord
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public string Model { get; set; } = "";
    public DateTime BatDau { get; set; }
    public DateTime? KetThuc { get; set; }
    public int SoGiay { get; set; }
}

public static class LiveSessionModelConfiguration
{
    public static void Configure(ModelBuilder mb) => mb.Entity<LiveSessionRecord>(e =>
    {
        e.ToTable("live_session");
        e.HasKey(x => x.Id);
        e.Property(x => x.Id).ValueGeneratedNever();
        e.Property(x => x.Model).IsRequired();
        e.HasOne<Conversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
        e.HasIndex(x => x.BatDau);
    });
}
