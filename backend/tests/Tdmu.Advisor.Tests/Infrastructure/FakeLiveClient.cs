using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Tdmu.Advisor.Api.Infrastructure.Gemini.Live;

namespace Tdmu.Advisor.Tests.Infrastructure;

/// <summary>Gemini Live giả cho test: không gọi mạng. Mỗi lần kết nối lấy một phiên từ <see cref="Sessions"/>
/// (rỗng thì tạo <see cref="FakeLiveSession"/> mới); phiên đã cấp nằm trong <see cref="Opened"/>.</summary>
public class FakeLiveClient : ILiveClient
{
    private readonly object _lock = new();

    public Queue<Func<FakeLiveSession>> Sessions { get; } = new();

    /// <summary>Lỗi ném ra khi kết nối. <see cref="FailConnectTimes"/> &gt; 0: chỉ ném ở chừng ấy lần kết nối kế tiếp
    /// rồi tự xóa; 0: ném ở mọi lần.</summary>
    public Exception? FailConnect { get; set; }
    public int FailConnectTimes { get; set; }

    /// <summary>Cấu hình của mọi lần gọi ConnectAsync (kể cả lần bị <see cref="FailConnect"/>), theo thứ tự.</summary>
    public List<LiveSessionConfig> Connects { get; } = [];

    /// <summary>Các phiên đã cấp, theo thứ tự.</summary>
    public List<FakeLiveSession> Opened { get; } = [];

    public Task<ILiveSession> ConnectAsync(LiveSessionConfig config, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Connects.Add(config);
            if (FailConnect is { } fail)
            {
                if (FailConnectTimes > 0 && --FailConnectTimes == 0) FailConnect = null;
                throw fail;
            }
            var session = Sessions.Count > 0 ? Sessions.Dequeue()() : new FakeLiveSession();
            session.Config = config;
            Opened.Add(session);
            return Task.FromResult<ILiveSession>(session);
        }
    }

    /// <summary>Phiên mới nhất (ném nếu chưa có phiên nào).</summary>
    public FakeLiveSession Last { get { lock (_lock) return Opened[^1]; } }

    public void Reset()
    {
        lock (_lock)
        {
            Sessions.Clear();
            FailConnect = null;
            FailConnectTimes = 0;
            Connects.Clear();
            Opened.Clear();
        }
    }
}

/// <summary>Phiên Live giả: ghi lại dữ liệu nhận được; test đẩy sự kiện bằng <see cref="Emit"/>, <see cref="Fail"/>, <see cref="Complete"/>.</summary>
public class FakeLiveSession : ILiveSession
{
    private readonly object _lock = new();
    private readonly Channel<LiveEvent> _events = Channel.CreateUnbounded<LiveEvent>();
    private readonly List<byte[]> _audio = [];
    private readonly List<string> _texts = [];
    private readonly List<LiveToolResponse> _toolResponses = [];
    private volatile bool _disposed;

    public LiveSessionConfig? Config { get; internal set; }

    /// <summary>Các frame audio đã nhận (bản sao).</summary>
    public IReadOnlyList<byte[]> Audio { get { lock (_lock) return _audio.ToList(); } }
    /// <summary>Tổng số byte audio đã nhận.</summary>
    public int AudioBytes { get { lock (_lock) return _audio.Sum(a => a.Length); } }
    public IReadOnlyList<string> Texts { get { lock (_lock) return _texts.ToList(); } }
    public IReadOnlyList<LiveToolResponse> ToolResponses { get { lock (_lock) return _toolResponses.ToList(); } }
    public bool Disposed => _disposed;

    public void Emit(LiveEvent e) => _events.Writer.TryWrite(e);

    /// <summary>Kết thúc luồng sự kiện bằng lỗi: ReceiveAsync ném <paramref name="ex"/> sau các sự kiện đã đẩy.</summary>
    public void Fail(Exception ex) => _events.Writer.TryComplete(ex);

    /// <summary>Gemini đóng phiên bình thường: ReceiveAsync kết thúc sau các sự kiện đã đẩy.</summary>
    public void Complete() => _events.Writer.TryComplete();

    public Task SendAudioAsync(ReadOnlyMemory<byte> pcm16k, CancellationToken ct)
    {
        lock (_lock) _audio.Add(pcm16k.ToArray());
        return Task.CompletedTask;
    }

    public Task SendTextTurnAsync(string text, CancellationToken ct)
    {
        lock (_lock) _texts.Add(text);
        return Task.CompletedTask;
    }

    public Task SendToolResponsesAsync(IReadOnlyList<LiveToolResponse> responses, CancellationToken ct)
    {
        lock (_lock) _toolResponses.AddRange(responses);
        return Task.CompletedTask;
    }

    public async IAsyncEnumerable<LiveEvent> ReceiveAsync([EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var e in _events.Reader.ReadAllAsync(ct)) yield return e;
    }

    public ValueTask DisposeAsync()
    {
        _disposed = true;
        _events.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }

    /// <summary>Chờ tới khi <paramref name="condition"/> đúng (mặc định tối đa 5 giây), dùng cho test bất đồng bộ.</summary>
    public async Task WaitUntilAsync(Func<FakeLiveSession, bool> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (!condition(this))
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("FakeLiveSession: hết thời gian chờ điều kiện.");
            await Task.Delay(10);
        }
    }
}
