namespace Tdmu.Advisor.Api.Infrastructure.Gemini.Live;

public class LiveOptions
{
    public const string Section = "Live";
    public string Model { get; set; } = "gemini-3.8-live";
    /// <summary>Mô hình dự phòng khi <see cref="Model"/> quá tải (429/503).</summary>
    public string FallbackModel { get; set; } = "gemini-3.1-flash-live-preview";
    public string Voice { get; set; } = "Kore";
    public int MaxSessionMinutes { get; set; } = 10;
    /// <summary>Client không gửi khung nào (audio hay JSON) trong chừng ấy giây thì kết thúc phiên như client đã đóng; 0 = tắt.</summary>
    public int ClientIdleSeconds { get; set; } = 15;
    public int DailyMinuteBudget { get; set; } = 300;
    public int MaxConcurrentSessions { get; set; } = 20;
    /// <summary>Số lượt hội thoại gần nhất đưa vào ngữ cảnh khi mở phiên (spec 5.5).</summary>
    public int ContextTurns { get; set; } = 6;
    public int ConnectTimeoutSeconds { get; set; } = 10;
}
