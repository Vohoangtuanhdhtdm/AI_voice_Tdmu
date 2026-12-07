using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Tdmu.Advisor.Api.Infrastructure.Gemini;
using Tdmu.Advisor.Api.Infrastructure.Gemini.Live;
using Respawn;
using Respawn.Graph;
using Testcontainers.PostgreSql;

namespace Tdmu.Advisor.Tests.Infrastructure;

public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("pgvector/pgvector:pg16").Build();

    public const string TestJwtKey = "test-only-jwt-signing-key-0123456789-abcdef";
    public const string AdminEmail = "admin@test.local";
    public const string AdminPassword = "Admin#Test123";

    /// <summary>Origin duy nhất trong <c>Cors:AllowedOrigins</c> của môi trường test.</summary>
    public const string AllowedOrigin = "https://demo.example";

    private Respawner? _respawner;

    /// <summary>Thư mục tạm chứa file tải lên (Storage:Root) của factory này.</summary>
    public string StorageRoot { get; } = Path.Combine(Path.GetTempPath(), "tdmu-uploads-" + Guid.NewGuid().ToString("N"));

    /// <summary>Gemini giả thay cho IGeminiClient; test soạn Script/EmbedOverride trên đối tượng này.</summary>
    public FakeGeminiClient Gemini { get; } = new();

    /// <summary>Gemini Live giả thay cho ILiveClient; test xếp phiên vào <see cref="FakeLiveClient.Sessions"/>.</summary>
    public FakeLiveClient Live { get; } = new();

    /// <summary>Đồng hồ giả thay cho TimeProvider (khởi tạo bằng giờ thật); test tua bằng <c>Clock.Advance</c>.</summary>
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    /// <summary>false (mặc định): thay IGeminiClient bằng <see cref="Gemini"/> và ILiveClient bằng <see cref="Live"/>. true: giữ GeminiRestClient và GenAiLiveClient thật
    /// (chỉ dùng cho smoke test <c>GeminiLive</c>, xem <see cref="RealGeminiApiFactory"/>).</summary>
    public virtual bool UseRealGemini => false;

    public async Task InitializeAsync() => await _db.StartAsync();

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _db.DisposeAsync();
        try { if (Directory.Exists(StorageRoot)) Directory.Delete(StorageRoot, true); } catch (IOException) { }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", _db.GetConnectionString());
        builder.UseSetting("Auth:JwtKey", TestJwtKey);
        builder.UseSetting("Auth:SeedAdminEmail", AdminEmail);
        builder.UseSetting("Auth:SeedAdminPassword", AdminPassword);
        builder.UseSetting("RateLimit:PublicPermitsPerMinute", "100000");
        builder.UseSetting("RateLimit:ChatPermitsPerMinute", "100000");
        builder.UseSetting("RateLimit:LivePermitsPerMinute", "100000");
        builder.UseSetting("RateLimit:TicketPermitsPerMinute", "100000");
        builder.UseSetting("Cors:AllowedOrigins:0", AllowedOrigin);
        builder.UseSetting("Storage:Root", StorageRoot);
        builder.UseSetting("Ingestion:Enabled", "false");
        builder.UseSetting("Conversations:RetentionEnabled", "false");
        if (UseRealGemini) return;
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IGeminiClient>();
            services.AddSingleton<IGeminiClient>(Gemini);
            services.RemoveAll<ILiveClient>();
            services.AddSingleton<ILiveClient>(Live);
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
        });
    }

    /// <summary>Xóa dữ liệu mọi bảng (trừ lịch sử migration và bảng Identity). Respawner tạo lười vì ở Task 1 chưa có bảng nào.</summary>
    public async Task ResetDatabaseAsync()
    {
        Gemini.Reset();
        Live.Reset();
        // Chỉ tiến, không lùi: SetUtcNow ném lỗi nếu lùi, mà test có thể đã tua Clock vượt giờ thật.
        var real = DateTimeOffset.UtcNow;
        if (real > Clock.GetUtcNow()) Clock.SetUtcNow(real);
        await using var conn = new NpgsqlConnection(_db.GetConnectionString());
        await conn.OpenAsync();
        if (_respawner is null)
        {
            var tables = await GetTablesToIgnoreAsync(conn);
            if (!await HasResettableTablesAsync(conn, tables)) return; // Chưa có bảng nào để xóa; thử lại ở lần gọi sau.
            _respawner = await Respawner.CreateAsync(conn, new RespawnerOptions
            {
                DbAdapter = DbAdapter.Postgres,
                SchemasToInclude = ["public"],
                TablesToIgnore = tables,
            });
        }
        await _respawner.ResetAsync(conn);
    }

    private static async Task<bool> HasResettableTablesAsync(NpgsqlConnection conn, Table[] ignored)
    {
        var names = ignored.Select(t => t.Name).ToHashSet();
        await using var cmd = new NpgsqlCommand(
            "select table_name from information_schema.tables where table_schema = 'public' and table_type = 'BASE TABLE'", conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            if (!names.Contains(reader.GetString(0))) return true;
        return false;
    }

    // Respawn không hỗ trợ wildcard, nên liệt kê các bảng AspNet* hiện có (IdentityDbContext đặt tên bảng tường minh, snake_case chỉ áp dụng cho cột, khóa, chỉ mục).
    private static async Task<Table[]> GetTablesToIgnoreAsync(NpgsqlConnection conn)
    {
        var ignore = new List<Table> { new("public", "__EFMigrationsHistory") };
        await using var cmd = new NpgsqlCommand(
            "select table_name from information_schema.tables where table_schema = 'public' and table_name like 'AspNet%'", conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            ignore.Add(new Table("public", reader.GetString(0)));
        return [.. ignore];
    }
}
