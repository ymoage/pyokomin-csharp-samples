using System.Collections.Concurrent;
using Pyokomin.FakeServer;

namespace Pyokomin.Client.Tests;

/// <summary>試験の下回り: 仮のサーバーを空いている番号で立て、つなぐ部品を作り、届いた物を集める</summary>
internal sealed class Harness : IAsyncDisposable
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private Harness(FakeServer.FakeServer server, PyokominClient client)
    {
        Server = server;
        Client = client;
        client.EventReceived += Events.Enqueue;
        client.StatusChanged += Statuses.Enqueue;
        client.RawMessage += Raw.Enqueue;
        client.Dropped += n => Drops.Enqueue(n);
        client.Resumed += r => Resumes.Enqueue(r);
        client.HandlerFailed += Failures.Enqueue;
    }

    public FakeServer.FakeServer Server { get; }
    public PyokominClient Client { get; }
    public ConcurrentQueue<PyokominEvent> Events { get; } = new();
    public ConcurrentQueue<ClientStatus> Statuses { get; } = new();
    public ConcurrentQueue<RawMessage> Raw { get; } = new();
    public ConcurrentQueue<int> Drops { get; } = new();
    public ConcurrentQueue<string> Resumes { get; } = new();
    public ConcurrentQueue<Exception> Failures { get; } = new();

    /// <summary>筋書きを止めた仮のサーバーと、つなぐ部品を作る（まだつながない）</summary>
    public static async Task<Harness> CreateAsync(
        string? token = null,
        FakeServerOptions? serverOptions = null,
        Func<PyokominClientOptions, PyokominClientOptions>? clientOptions = null)
    {
        var server = new FakeServer.FakeServer((serverOptions ?? new FakeServerOptions()) with { Port = 0, Scenario = false });
        await server.StartAsync();
        var options = new PyokominClientOptions
        {
            Url = server.Url,
            Token = token ?? FakeServer.FakeServer.FakeToken("text"),
            RetryFirst = TimeSpan.FromMilliseconds(50),
            RetryMax = TimeSpan.FromMilliseconds(200),
        };
        if (clientOptions is not null) options = clientOptions(options);
        return new Harness(server, new PyokominClient(options));
    }

    /// <summary>つないで、名乗りが通ってプロパティが届くまで待つ</summary>
    public async Task ConnectAsync()
    {
        Client.Connect();
        await WaitUntil(() => Client.State == ClientState.Open && Events.Any(e => e.Type == EventTypes.Properties));
    }

    public IEnumerable<PyokominEvent> OfType(string type) => Events.Where(e => e.Type == type);

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await Server.DisposeAsync();
    }

    /// <summary>条件がそろうまで待つ（そろわなければ失敗）</summary>
    public static async Task WaitUntil(Func<bool> condition, TimeSpan? timeout = null)
    {
        var limit = DateTime.UtcNow + (timeout ?? Timeout);
        while (!condition())
        {
            if (DateTime.UtcNow > limit) Assert.Fail("待っている条件がそろいませんでした");
            await Task.Delay(10);
        }
    }
}
