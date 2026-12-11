using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace Pyokomin.FakeServer;

/// <summary>仮のサーバーの設定（既定は仕様書 §8・§10・§11 の値）</summary>
public sealed record FakeServerOptions
{
    /// <summary>待ち受ける番号（0 なら空いている番号）</summary>
    public int Port { get; init; } = 18080;
    public TimeSpan AuthTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan RateWindow { get; init; } = TimeSpan.FromSeconds(10);
    public int MaxRequests { get; init; } = 10;
    public int MaxHistory { get; init; } = 5;
    public int MaxKept { get; init; } = 1000;
    public int MaxLines { get; init; } = 16;
    /// <summary>名乗りの失敗がこの数を超えたら、1 分の間 429 で断る（仕様書 §10）</summary>
    public int MaxAuthFailuresPerMinute { get; init; } = 10;
    /// <summary>筋書きを時計で進めるか（試験では止めて、手で進める）</summary>
    public bool Scenario { get; init; } = true;
    public TimeSpan Tick { get; init; } = TimeSpan.FromSeconds(1);
    /// <summary>始める前に筋書きを進める回数（配信中・固定・アンケートの所から見るため）</summary>
    public int SkipTicks { get; init; }
    /// <summary>筋書きにテストモード（仕様書 §14）の段を入れるか</summary>
    public bool TestModeInScenario { get; init; }
}

/// <summary>
/// 仮のサーバー: Pyokomin の「イベントとプロパティ」の口（仕様書 v1）を、決まった筋書きでまねる。
/// Web の見本の tools/fake-server.mjs と同じ筋書き（名乗り・購読・履歴・つなぎ直し・続きから・回数の上限）に、
/// 遅れで捨てる（dropped）・テストモードの外枠（test と info.test）・呼び名・名乗りの失敗の 429 を足した物。
/// </summary>
/// <remarks>.NET に入っている物だけ（TcpListener と WebSocket.CreateFromStream）で書いてある。</remarks>
public sealed class FakeServer : IAsyncDisposable
{
    public const string SpecVersion = "1.1";

    /// <summary>試しの秘密（本物の鍵ではない・32 バイト）</summary>
    public static readonly byte[] FakeSecret = Encoding.ASCII.GetBytes("pyokomin-sample-fake-secret-0001");

    /// <summary>試しの鍵の ID → (見せる範囲, 呼び名を含める)</summary>
    public static readonly IReadOnlyDictionary<string, (string Scope, bool Nickname)> FakeKeys = new Dictionary<string, (string, bool)>
    {
        ["0123456789abcdef"] = ("counts", false),
        ["fedcba9876543210"] = ("text", false),
        ["00112233445566aa"] = ("text", true),
    };

    /// <summary>最初の配信の videoId（筋書きを1回りするたびに、次の配信へ替わる・<see cref="CurrentVideoId"/>）</summary>
    public const string MainVideoId = "sampleVideo01";

    /// <summary>筋書きの1回りで配信を終わらせる秒（筋書きは1秒に1歩）</summary>
    public const int CycleEndTick = 120;

    /// <summary>配信が終わってから、次の配信を始めるまでの秒</summary>
    public const int CycleGapTicks = 10;

    // 「いまの配信」を表す既定の値（引数の既定には定数しか書けないため）
    private const string Current = "(いまの配信)";
    public const string TestVideoId = "test-sample01";

    // 日本語を \uXXXX にせずそのまま書く（読める形で送る）
    private static readonly System.Text.Json.JsonSerializerOptions JsonWrite = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All),
    };

    private static readonly string[] Names = ["@hoshi", "@kumo", "@ame", "@kaze", "@yuki", "@sora", "@umi", "@tsuki"];
    private const string Icon = "https://yt3.ggpht.com/sample-icon=s64";

    private readonly Lock _gate = new(); // 状態と、線への積み込みはこの鍵の中で（届く順を守る）
    private readonly List<Conn> _conns = [];
    private readonly List<Kept> _kept = [];
    private readonly Dictionary<string, List<JsonObject>> _past = []; // 配信ごとの履歴（古い順）
    private readonly Dictionary<string, StreamData> _streams = []; // 開いている配信（開いた順は _order）
    private readonly List<string> _order = [];
    private readonly HashSet<string> _revoked = [];
    private readonly Queue<DateTimeOffset> _authFailures = new();
    private readonly HashSet<string> _commenters = [];
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;
    private Timer? _timer;
    private DateTimeOffset _blockedUntil;
    private long _seq;
    private long _evictedSeq; // 窓から押し出した最後の seq
    // 線だけのイベント（つないだときの properties）の eventId → その続きの境の seq（仕様書 §8・本物の Pyokomin と同じ）
    private readonly Dictionary<string, long> _lineOnlyAfter = [];
    private int _n;
    private int _ticks; // いまの1回りの中の歩数
    private int _cycle; // 何回り目か（0 から）
    private string? _focus;
    private bool _countersDirty;
    private bool _breakNextResume;

    public FakeServer(FakeServerOptions? options = null)
    {
        Options = options ?? new FakeServerOptions();
        OpenStream(MainVideoId, "見本の配信", test: false);
        _focus = MainVideoId;
        // つないだ直後でも履歴を読めるよう、前の発言を少し持っておく
        var start = DateTimeOffset.UtcNow.AddSeconds(-90);
        for (var i = 0; i < 150; i++) _past[MainVideoId].Add(MakeMessage(start.AddMilliseconds(i * 600), MainVideoId));
    }

    public FakeServerOptions Options { get; }

    /// <summary>いまの配信の videoId（1回りごとに替わる。最初は <see cref="MainVideoId"/>）</summary>
    public string CurrentVideoId { get; private set; } = MainVideoId;

    /// <summary>待ち受けている番号</summary>
    public int Port { get; private set; }

    /// <summary>つなぐ先</summary>
    public Uri Url => new($"ws://127.0.0.1:{Port}/api/v1/events");

    /// <summary>名乗りの通った線の数</summary>
    public int AuthedCount
    {
        get { lock (_gate) return _conns.Count(c => c.KeyId is not null); }
    }

    /// <summary>試しの鍵の文字列</summary>
    public static string FakeToken(string scope = "text", bool nickname = false)
    {
        var keyId = FakeKeys.First(k => k.Value.Scope == scope && k.Value.Nickname == nickname).Key;
        return $"pyk1.{keyId}.{System.Buffers.Text.Base64Url.EncodeToString(FakeSecret)}";
    }

    // ---- 始める・止める ----

    public Task<int> StartAsync()
    {
        _listener = new TcpListener(IPAddress.Loopback, Options.Port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        for (var i = 0; i < Options.SkipTicks; i++) Tick();
        _cts = new CancellationTokenSource();
        _acceptTask = AcceptLoopAsync(_cts.Token);
        if (Options.Scenario) _timer = new Timer(_ => Tick(), null, Options.Tick, Options.Tick);
        return Task.FromResult(Port);
    }

    public async ValueTask DisposeAsync()
    {
        if (_timer is not null) await _timer.DisposeAsync().ConfigureAwait(false);
        DropAll(4000);
        if (_cts is not null) await _cts.CancelAsync().ConfigureAwait(false);
        _listener?.Stop();
        if (_acceptTask is not null)
        {
            try
            {
                await _acceptTask.ConfigureAwait(false);
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException)
            {
            }
        }
        _cts?.Dispose();
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var client = await _listener!.AcceptTcpClientAsync(token).ConfigureAwait(false);
            _ = HandleClientAsync(client, token);
        }
    }

    /// <summary>HTTP の Upgrade を読み、WebSocket にする。口の名前が違えば 404・多すぎれば 503・失敗が続けば 429</summary>
    private async Task HandleClientAsync(TcpClient client, CancellationToken token)
    {
        using var _ = client;
        var stream = client.GetStream();
        var header = await ReadHeaderAsync(stream, token).ConfigureAwait(false);
        if (header is null) return;
        var lines = header.Split("\r\n");
        var path = lines[0].Split(' ').ElementAtOrDefault(1);
        var headers = lines.Skip(1).Select(l => l.Split(':', 2)).Where(p => p.Length == 2)
            .ToDictionary(p => p[0].Trim().ToLowerInvariant(), p => p[1].Trim());
        async Task Answer(string status)
        {
            var bytes = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(bytes, token).ConfigureAwait(false);
        }
        if (path != "/api/v1/events" || !headers.TryGetValue("upgrade", out var up) || !up.Equals("websocket", StringComparison.OrdinalIgnoreCase)
            || !headers.TryGetValue("sec-websocket-key", out var wsKey))
        {
            await Answer("404 Not Found").ConfigureAwait(false);
            return;
        }
        if (IsBlocked())
        {
            await Answer("429 Too Many Requests").ConfigureAwait(false);
            return;
        }
        int count;
        lock (_gate) count = _conns.Count;
        if (count >= Options.MaxLines)
        {
            await Answer("503 Service Unavailable").ConfigureAwait(false);
            return;
        }
        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(wsKey + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
        var response = $"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(response), token).ConfigureAwait(false);
        using var ws = WebSocket.CreateFromStream(stream, isServer: true, subProtocol: null, keepAliveInterval: TimeSpan.Zero);
        var conn = new Conn(this, ws);
        lock (_gate) _conns.Add(conn);
        try
        {
            await conn.RunAsync(token).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate) _conns.Remove(conn);
        }
    }

    private static async Task<string?> ReadHeaderAsync(NetworkStream stream, CancellationToken token)
    {
        var buf = new List<byte>();
        var one = new byte[1];
        while (buf.Count < 16384)
        {
            var n = await stream.ReadAsync(one, token).ConfigureAwait(false);
            if (n == 0) return null;
            buf.Add(one[0]);
            if (buf.Count >= 4 && buf[^4] == '\r' && buf[^3] == '\n' && buf[^2] == '\r' && buf[^1] == '\n')
            {
                return Encoding.ASCII.GetString([.. buf]).TrimEnd();
            }
        }
        return null;
    }

    private bool IsBlocked()
    {
        lock (_gate) return DateTimeOffset.UtcNow < _blockedUntil;
    }

    private void NoteAuthFailure()
    {
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            _authFailures.Enqueue(now);
            while (_authFailures.Count > 0 && now - _authFailures.Peek() > TimeSpan.FromMinutes(1)) _authFailures.Dequeue();
            if (_authFailures.Count >= Options.MaxAuthFailuresPerMinute)
            {
                _blockedUntil = now.AddMinutes(1);
                _authFailures.Clear();
            }
        }
    }

    // ---- 配信と状態 ----

    private sealed class StreamData
    {
        public required JsonObject Summary { get; init; }
        public required JsonArray Lanes { get; init; }
        public required JsonObject Info { get; set; }
        public JsonObject Counters { get; set; } = EmptyCounters();
        public JsonObject Youtube { get; set; } = new() { ["viewers"] = null, ["likes"] = null };
        public JsonObject? Pinned { get; set; }
        public JsonObject? Poll { get; set; }
    }

    private void OpenStream(string videoId, string title, bool test)
    {
        var channel = new JsonObject { ["id"] = "UCsampleChannel0001", ["name"] = "見本のチャンネル" };
        var info = new JsonObject
        {
            ["title"] = title,
            ["channel"] = channel.DeepClone(),
            ["kind"] = test ? "live" : "upcoming",
            ["premiere"] = false,
            ["startedAt"] = test ? Now() : null,
            ["own"] = false,
            ["restriction"] = null,
        };
        if (test) info["test"] = true;
        _streams[videoId] = new StreamData
        {
            Summary = new JsonObject { ["videoId"] = videoId, ["title"] = title, ["channel"] = channel },
            Lanes =
            [
                new JsonObject { ["id"] = $"{videoId}-main", ["name"] = "すべて", ["main"] = true },
                new JsonObject { ["id"] = $"{videoId}-sc", ["name"] = "スパチャ", ["main"] = false },
            ],
            Info = info,
        };
        _order.Add(videoId);
        _past.TryAdd(videoId, []);
    }

    private static JsonObject EmptyCounters()
    {
        static JsonObject Roles() => new() { ["total"] = 0, ["owner"] = 0, ["moderator"] = 0, ["member"] = 0, ["viewer"] = 0, ["unknown"] = 0 };
        return new JsonObject
        {
            ["comments"] = Roles(),
            ["commenters"] = Roles(),
            ["firstCommenters"] = 0,
            ["superchats"] = new JsonObject { ["count"] = 0, ["byCurrency"] = new JsonObject() },
            ["stickers"] = new JsonObject { ["count"] = 0, ["byCurrency"] = new JsonObject() },
            ["memberships"] = new JsonObject { ["join"] = 0, ["milestone"] = 0, ["gift"] = 0, ["giftReceived"] = 0, ["giftsTotal"] = 0 },
            ["lanes"] = new JsonObject(),
            ["countedFrom"] = Now(),
            ["complete"] = true,
        };
    }

    private JsonObject PropertiesData(bool light)
    {
        var state = new JsonObject();
        var lanes = new JsonObject();
        foreach (var id in _order)
        {
            var s = _streams[id];
            lanes[id] = s.Lanes.DeepClone();
            state[id] = new JsonObject
            {
                ["info"] = s.Info.DeepClone(),
                ["counters"] = s.Counters.DeepClone(),
                ["youtube"] = s.Youtube.DeepClone(),
                ["pinned"] = s.Pinned is null ? null : light ? new JsonObject { ["text"] = null } : s.Pinned.DeepClone(),
                ["poll"] = s.Poll is null ? null : light ? LightPoll(s.Poll) : s.Poll.DeepClone(),
            };
        }
        return new JsonObject
        {
            ["streams"] = new JsonArray([.. _order.Select(id => _streams[id].Summary.DeepClone())]),
            ["focus"] = _focus,
            ["version"] = new JsonObject { ["app"] = "0.0.0-fake", ["specVersion"] = SpecVersion },
            ["lanes"] = lanes,
            ["streamState"] = state,
        };
    }

    private static JsonObject LightPoll(JsonObject poll)
    {
        var p = (JsonObject)poll.DeepClone();
        p["question"] = null;
        foreach (var c in p["choices"]!.AsArray()) c!["text"] = null;
        return p;
    }

    // ---- 配る ----

    /// <summary>購読で絞るための印（誰にでも届くイベントは null）</summary>
    private sealed record Filter(string Type, string? Origin = null, string? Kind = null, string[]? Marks = null, string[]? Lanes = null);

    /// <summary>続きからの窓に持つ1通（全部の形と軽い形）</summary>
    private sealed record Kept(JsonObject Full, JsonObject Light, Filter? Filter);

    private JsonObject MakeEvent(string type, JsonNode? data, string? stream, JsonObject? test)
    {
        var ev = new JsonObject
        {
            ["specVersion"] = SpecVersion,
            ["eventId"] = Guid.NewGuid().ToString(),
            ["seq"] = ++_seq,
            ["type"] = type,
            ["occurredAt"] = Now(),
        };
        if (stream is not null) ev["stream"] = new JsonObject { ["videoId"] = stream };
        ev["data"] = data;
        if (test is not null) ev["test"] = test;
        return ev;
    }

    /// <summary>1通を配る。filter があれば購読の合う線だけ。テストの配信の物には外枠の test を付ける</summary>
    private JsonObject Publish(string type, JsonNode? data, string? stream = Current, JsonNode? light = null, Filter? filter = null, JsonObject? test = null)
    {
        if (stream == Current) stream = CurrentVideoId;
        lock (_gate)
        {
            var full = MakeEvent(type, data, stream, test);
            var lightEv = (JsonObject)full.DeepClone();
            lightEv["data"] = (light ?? data)?.DeepClone();
            var k = new Kept(full, lightEv, filter);
            Keep(k);
            foreach (var c in _conns)
            {
                if (c.KeyId is null || !c.Accepts(k)) continue;
                c.Deliver(c.Shape(k), droppable: true);
            }
            return full;
        }
    }

    /// <summary>名乗りの通った線それぞれで、次の count 通を「遅れで捨てた」扱いにする（次に届く1通に dropped が付く）</summary>
    public void SimulateDrops(int count)
    {
        lock (_gate)
        {
            foreach (var c in _conns) c.SkipNext = count;
        }
    }

    /// <summary>名乗りの通った線を全部切る（つなぎ直しの見本用）</summary>
    public void DropAll(int code = 4000)
    {
        lock (_gate)
        {
            foreach (var c in _conns) c.Close(code);
        }
    }

    /// <summary>鍵を取り消す（その鍵でつないでいる線は 4409 で切れる）</summary>
    public void Revoke(string keyId)
    {
        lock (_gate)
        {
            _revoked.Add(keyId);
            foreach (var c in _conns.Where(c => c.KeyId == keyId)) c.Close(4409);
        }
    }

    /// <summary>
    /// 次の「続きから」の返事を1回だけ形の外れた物にする（resume を数にする）。
    /// 外部アプリが思わぬ返事でも止まらないかを見るため。本物の Pyokomin はこの形を返さない
    /// </summary>
    public void BreakNextResumeReply()
    {
        lock (_gate) _breakNextResume = true;
    }

    /// <summary>続きからの窓を空にする（gap を見るため）。線だけの ID も続きからにできなくなる</summary>
    public void ForgetKept()
    {
        lock (_gate)
        {
            _kept.Clear();
            _evictedSeq = _seq;
            _lineOnlyAfter.Clear();
        }
    }

    /// <summary>続きからの窓へ（直近 MaxKept 通）。押し出した分より前の線だけの ID は捨てる</summary>
    private void Keep(Kept k)
    {
        _kept.Add(k);
        if (_kept.Count <= Options.MaxKept) return;
        while (_kept.Count > Options.MaxKept)
        {
            _evictedSeq = SeqOf(_kept[0].Full);
            _kept.RemoveAt(0);
        }
        foreach (var id in _lineOnlyAfter.Where(p => p.Value < _evictedSeq).Select(p => p.Key).ToList()) _lineOnlyAfter.Remove(id);
    }

    /// <summary>線だけのイベントの ID を覚える（多くても窓と同じ数・古い方から捨てる）</summary>
    private void RememberLineOnly(JsonObject ev)
    {
        _lineOnlyAfter[ev["eventId"]!.GetValue<string>()] = SeqOf(ev);
        while (_lineOnlyAfter.Count > Options.MaxKept)
        {
            _lineOnlyAfter.Remove(_lineOnlyAfter.MinBy(p => p.Value).Key);
        }
    }

    private static long SeqOf(JsonObject ev) => ev["seq"]!.GetValue<long>();

    // ---- 発言 ----

    private JsonObject MakeMessage(DateTimeOffset at, string videoId, string kind = "normal")
    {
        var i = _n++;
        var name = Names[i % Names.Length];
        var role = i % 7 == 0 ? "moderator" : i % 3 == 0 ? "member" : "viewer";
        var segments = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = $"見本のコメント {i} " } };
        if (i % 5 == 0) segments.Add(new JsonObject { ["type"] = "emoji", ["name"] = ":smile:", ["imageUrl"] = "https://yt3.ggpht.com/sample-emoji=s48", ["custom"] = true });
        if (i % 11 == 0) segments.Add(new JsonObject { ["type"] = "link", ["text"] = "example.com", ["url"] = "https://example.com/" });
        // 本文は誰でも書ける文字。タグに見える文字も、文字のまま出ることを見る
        if (i % 13 == 0) segments.Add(new JsonObject { ["type"] = "text", ["text"] = " <b>これはタグではなく文字</b>" });
        var message = new JsonObject
        {
            ["id"] = $"msg-{i:D6}",
            ["publishedAt"] = at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'"),
            ["kind"] = kind,
            ["segments"] = segments,
            ["author"] = new JsonObject
            {
                ["channelId"] = $"UCsampleAuthor{i % Names.Length:D4}",
                ["handle"] = name,
                ["iconUrl"] = Icon,
                ["memberBadgeUrl"] = role == "member" ? "https://yt3.ggpht.com/sample-badge=s32" : null,
                ["role"] = role,
                ["memberMonths"] = role == "member" ? i % 24 : null,
            },
        };
        if (kind == "superchat") message["superchat"] = new JsonObject { ["amount"] = "￥500", ["value"] = 500, ["currency"] = "JPY", ["tier"] = 2 };
        if (kind == "membership") message["membership"] = new JsonObject { ["type"] = "join", ["months"] = null, ["levelName"] = "メンバー", ["giftCount"] = null };
        return new JsonObject
        {
            ["origin"] = "live",
            ["message"] = message,
            ["marks"] = new JsonObject
            {
                ["firstComment"] = i < Names.Length,
                ["channelVisit"] = null,
                ["gapDays"] = null,
                ["renamed"] = false,
                ["own"] = false,
                // 呼び名は1人だけに付ける（鍵で「呼び名を含める」を選んだ線にだけ届く）
                ["nickname"] = name == "@hoshi" ? "ほしさん" : null,
            },
            ["lanes"] = kind == "superchat" ? new JsonArray($"{videoId}-main", $"{videoId}-sc") : new JsonArray($"{videoId}-main"),
        };
    }

    /// <summary>発言の軽い形（仕様書 §6-1）</summary>
    internal static JsonObject LightMessage(JsonObject d)
    {
        var o = (JsonObject)d.DeepClone();
        var m = o["message"]!.AsObject();
        m.Remove("segments");
        var a = m["author"]!.AsObject();
        m["author"] = new JsonObject { ["role"] = a["role"]?.DeepClone(), ["memberMonths"] = a["memberMonths"]?.DeepClone() };
        if (m["sticker"] is JsonObject st)
        {
            m["sticker"] = new JsonObject { ["amount"] = st["amount"]?.DeepClone(), ["value"] = st["value"]?.DeepClone(), ["currency"] = st["currency"]?.DeepClone() };
        }
        o["marks"]!["nickname"] = null;
        return o;
    }

    private static string[] MarkNamesOf(JsonObject marks)
    {
        var list = new List<string>();
        if (marks["firstComment"]?.GetValue<bool>() == true) list.Add("firstComment");
        var visit = marks["channelVisit"]?.GetValue<string>();
        if (visit == "first") list.Add("channelFirst");
        if (visit == "returning") list.Add("channelReturning");
        if (marks["renamed"]?.GetValue<bool>() == true) list.Add("renamed");
        if (marks["own"]?.GetValue<bool>() == true) list.Add("own");
        return [.. list];
    }

    /// <summary>発言を1件流す（数も足す）。流したイベントを返す</summary>
    public JsonObject PublishMessage(string kind = "normal", string videoId = Current, JsonObject? test = null)
    {
        if (videoId == Current) videoId = CurrentVideoId;
        JsonObject data;
        lock (_gate)
        {
            data = MakeMessage(DateTimeOffset.UtcNow, videoId, kind);
            _past[videoId].Add(data);
            var c = _streams[videoId].Counters;
            var role = data["message"]!["author"]!["role"]!.GetValue<string>();
            if (kind is "normal" or "superchat")
            {
                Inc(c["comments"]!, "total");
                Inc(c["comments"]!, role);
                var who = videoId + "/" + data["message"]!["author"]!["channelId"]!.GetValue<string>();
                if (_commenters.Add(who))
                {
                    Inc(c["commenters"]!, "total");
                    Inc(c["commenters"]!, role);
                    if (data["marks"]!["firstComment"]!.GetValue<bool>()) c["firstCommenters"] = c["firstCommenters"]!.GetValue<int>() + 1;
                }
            }
            if (kind == "superchat")
            {
                Inc(c["superchats"]!, "count");
                var by = c["superchats"]!["byCurrency"]!.AsObject();
                by["JPY"] = (by["JPY"]?.GetValue<int>() ?? 0) + 500;
            }
            if (kind == "membership") Inc(c["memberships"]!, "join");
            foreach (var l in data["lanes"]!.AsArray()) Inc(c["lanes"]!, l!.GetValue<string>());
            _countersDirty = true;
        }
        var filter = new Filter("chat.message", "live", kind, MarkNamesOf(data["marks"]!.AsObject()),
            [.. data["lanes"]!.AsArray().Select(l => l!.GetValue<string>())]);
        return Publish("chat.message", data, videoId, LightMessage(data), filter, test);
    }

    private static void Inc(JsonNode o, string name) => o[name] = (o[name]?.GetValue<int>() ?? 0) + 1;

    /// <summary>ギフトなどの演出の行（軽い形では raw が null）</summary>
    public JsonObject PublishEffect()
    {
        var data = new JsonObject { ["key"] = $"fx-{_n++}", ["at"] = Now(), ["kind"] = "giftBanner", ["raw"] = new JsonObject { ["sample"] = true } };
        var light = (JsonObject)data.DeepClone();
        light["raw"] = null;
        return Publish("chat.effect", data, CurrentVideoId, light, new Filter("chat.effect"));
    }

    /// <summary>ファイル共有が届いた知らせ（軽い形では name が null）</summary>
    public JsonObject PublishShare(bool own = false)
    {
        var data = new JsonObject { ["kind"] = "file", ["name"] = "見本の資料.pdf", ["own"] = own };
        var light = (JsonObject)data.DeepClone();
        light["name"] = null;
        return Publish("share.arrived", data, CurrentVideoId, light, new Filter("share.arrived"));
    }

    public JsonObject DeleteMessage(string id) =>
        Publish("chat.deleted", new JsonObject { ["messageIds"] = new JsonArray(id) }, CurrentVideoId, filter: new Filter("chat.deleted"));

    /// <summary>知らない種類のイベントと、知らない欄の付いた発言を流す（外部アプリが無視できるかを見るため・仕様書 §12）</summary>
    public void PublishUnknown()
    {
        Publish("future.thing", new JsonObject { ["anything"] = 1 });
        lock (_gate)
        {
            var data = MakeMessage(DateTimeOffset.UtcNow, CurrentVideoId);
            data["futureField"] = new JsonObject { ["x"] = 1 };
            data["message"]!["kind"] = "futureKind";
            data["message"]!["futureField"] = "x";
            _past[CurrentVideoId].Add(data);
            var light = LightMessage(data);
            Publish("chat.message", data, CurrentVideoId, light, new Filter("chat.message", "live", "futureKind", [], [$"{CurrentVideoId}-main"]));
        }
    }

    public void StartStream()
    {
        JsonObject info;
        lock (_gate)
        {
            var s = _streams[CurrentVideoId];
            s.Info["kind"] = "live";
            s.Info["startedAt"] = Now();
            info = (JsonObject)s.Info.DeepClone();
        }
        Publish("stream.started", new JsonObject { ["startedAt"] = info["startedAt"]!.DeepClone() });
        Publish("info.changed", info);
    }

    public void EndStream()
    {
        JsonObject info;
        lock (_gate)
        {
            _streams[CurrentVideoId].Info["kind"] = "ended";
            info = (JsonObject)_streams[CurrentVideoId].Info.DeepClone();
        }
        Publish("stream.ended", new JsonObject());
        Publish("info.changed", info);
    }

    /// <summary>
    /// 次の1回りへ: 前の配信を閉じ、videoId を替えた新しい配信を開いて焦点にする（数はその配信の始まりから数える）。
    /// つないでいる線には streams.changed・focus.changed・新しい配信の lanes.changed が届く
    /// </summary>
    public void NextCycle()
    {
        string old;
        lock (_gate)
        {
            old = CurrentVideoId;
            _cycle++;
            CurrentVideoId = $"sampleVideo{_cycle + 1:00}";
            _streams.Remove(old);
            _order.Remove(old);
            _past.Remove(old);
            _commenters.Clear();
            _countersDirty = false;
            OpenStream(CurrentVideoId, "見本の配信", test: false);
            if (_focus == old || _focus is null) _focus = CurrentVideoId;
            _ticks = 0;
        }
        PublishStreams();
        Publish("focus.changed", new JsonObject { ["videoId"] = _focus }, stream: null);
        Publish("lanes.changed", new JsonObject { ["lanes"] = _streams[CurrentVideoId].Lanes.DeepClone() });
    }

    // ---- テストモード（仕様書 §14） ----

    /// <summary>テストの外枠（scenario・step・label）</summary>
    public static JsonObject TestMark(string scenario, int? step, string label) =>
        new() { ["scenario"] = scenario, ["step"] = step, ["label"] = label };

    /// <summary>テストの配信を開く（streams に増え、info.test が true）</summary>
    public void StartTestMode()
    {
        lock (_gate)
        {
            if (_streams.ContainsKey(TestVideoId)) return;
            OpenStream(TestVideoId, "テストの配信", test: true);
        }
        PublishStreams();
        Publish("lanes.changed", new JsonObject { ["lanes"] = _streams[TestVideoId].Lanes.DeepClone() }, TestVideoId,
            test: TestMark("basic", 1, "レーンの一覧"));
    }

    /// <summary>テストの配信に試しの発言を流す（外枠に test が付く）</summary>
    public JsonObject PublishTestMessage(string scenario = "manual", int? step = null, string label = "発言") =>
        PublishMessage("normal", TestVideoId, TestMark(scenario, step, label));

    /// <summary>テストの配信を閉じる</summary>
    public void StopTestMode()
    {
        lock (_gate)
        {
            if (!_streams.Remove(TestVideoId)) return;
            _order.Remove(TestVideoId);
            if (_focus == TestVideoId) _focus = CurrentVideoId;
        }
        PublishStreams();
    }

    private void PublishStreams()
    {
        JsonArray list;
        lock (_gate) list = new JsonArray([.. _order.Select(id => _streams[id].Summary.DeepClone())]);
        Publish("streams.changed", new JsonObject { ["streams"] = list }, stream: null);
    }

    // ---- 筋書き ----

    /// <summary>筋書きを1回進める（Web の見本の仮のサーバーと同じ流れ）</summary>
    public void Tick()
    {
        var t = Interlocked.Increment(ref _ticks);
        if (t == CycleEndTick + CycleGapTicks)
        {
            // 配信が終わって間をおいたら、新しい配信で筋書きをくり返す
            NextCycle();
            return;
        }
        if (t == 3) StartStream();
        bool live;
        lock (_gate) live = _streams[CurrentVideoId].Info["kind"]!.GetValue<string>() == "live";
        if (live)
        {
            for (var i = 0; i < 1 + t % 4; i++) PublishMessage();
            if (t % 10 == 0) PublishMessage("superchat");
            if (t % 15 == 0) PublishMessage("membership");
            if (t % 9 == 0)
            {
                string? id;
                lock (_gate) id = _past[CurrentVideoId].Count >= 2 ? _past[CurrentVideoId][^2]["message"]!["id"]!.GetValue<string>() : null;
                if (id is not null) DeleteMessage(id);
            }
            if (t % 12 == 0) PublishEffect();
            if (t % 25 == 0) PublishShare(t % 50 == 0);
            if (t % 5 == 0)
            {
                JsonObject yt;
                lock (_gate)
                {
                    _streams[CurrentVideoId].Youtube = new JsonObject
                    {
                        ["viewers"] = new JsonObject { ["value"] = 100 + t, ["readAt"] = Now() },
                        ["likes"] = new JsonObject { ["value"] = 10 + t / 3, ["readAt"] = Now() },
                    };
                    yt = (JsonObject)_streams[CurrentVideoId].Youtube.DeepClone();
                }
                Publish("youtube.changed", yt);
            }
            if (t == 8)
            {
                lock (_gate) _streams[CurrentVideoId].Pinned = new JsonObject { ["text"] = "見本の固定メッセージ" };
                Publish("pinned.changed", new JsonObject { ["text"] = "見本の固定メッセージ" }, light: new JsonObject { ["text"] = null });
            }
            if (t is >= 10 and <= 40 && t % 5 == 0)
            {
                var a = Math.Min(70, 30 + t);
                var poll = new JsonObject
                {
                    ["question"] = "見本のアンケート: どれが好き？",
                    ["choices"] = new JsonArray(
                        new JsonObject { ["text"] = "りんご", ["percent"] = a },
                        new JsonObject { ["text"] = "みかん", ["percent"] = 100 - a }),
                    ["votes"] = t * 3,
                    ["ended"] = t == 40,
                };
                lock (_gate) _streams[CurrentVideoId].Poll = (JsonObject)poll.DeepClone();
                Publish("poll.changed", poll, light: LightPoll(poll));
            }
        }
        if (Options.TestModeInScenario)
        {
            if (t == 20) StartTestMode();
            if (t is > 20 and <= 30) PublishTestMessage("basic", t - 19, "発言");
            if (t == 35) StopTestMode();
        }
        JsonObject? counters = null;
        lock (_gate)
        {
            if (_countersDirty)
            {
                _countersDirty = false;
                counters = (JsonObject)_streams[CurrentVideoId].Counters.DeepClone();
            }
        }
        if (counters is not null) Publish("counters.changed", counters);
        if (t == CycleEndTick) EndStream();
        if (t == 60) DropAll(4000); // 1回りに1回、線を切る（つなぎ直しと「続きから」の見本）
    }

    private static string Now() => DateTimeOffset.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");

    // ---- 1本の線 ----

    /// <summary>1本の線: 名乗り・頼み・購読・履歴を受け持つ。送る物は列に積み、1つの係が順に送る</summary>
    private sealed class Conn(FakeServer server, WebSocket ws)
    {
        private static readonly string[] Types = ["chat.message", "chat.deleted", "chat.effect", "share.arrived"];
        private static readonly string[] Origins = ["live", "replay"];
        private static readonly string[] Kinds = ["normal", "superchat", "sticker", "membership"];
        private static readonly string[] Marks = ["firstComment", "channelFirst", "channelReturning", "renamed", "own"];

        private readonly Channel<(string? Text, int CloseCode)> _out = Channel.CreateUnbounded<(string?, int)>();
        private readonly string _challenge = System.Buffers.Text.Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        private readonly Queue<DateTimeOffset> _requests = new();
        private readonly Queue<DateTimeOffset> _history = new();
        private bool _closed;
        private int _dropped;

        public string? KeyId { get; private set; }
        public string? Scope { get; private set; }
        public bool Nickname { get; private set; }
        public Subscription? Sub { get; private set; }
        public int SkipNext { get; set; }
        private bool Light => Scope == "counts" || Sub?.Light == true;

        public sealed record Subscription(HashSet<string>? Types, HashSet<string>? Origins, HashSet<string>? Kinds, HashSet<string>? Marks, HashSet<string>? Lanes, bool Light);

        public async Task RunAsync(CancellationToken token)
        {
            var writer = WriteLoopAsync(token);
            Deliver(new JsonObject { ["type"] = "auth.challenge", ["specVersion"] = SpecVersion, ["challenge"] = _challenge }, droppable: false);
            using var authTimer = new Timer(_ =>
            {
                lock (server._gate)
                {
                    if (KeyId is null) Close(4408);
                }
            }, null, server.Options.AuthTimeout, Timeout.InfiniteTimeSpan);
            try
            {
                await ReadLoopAsync(token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException)
            {
            }
            finally
            {
                lock (server._gate) _closed = true;
                _out.Writer.TryComplete();
            }
            try
            {
                await writer.ConfigureAwait(false);
            }
            catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException or ObjectDisposedException)
            {
            }
        }

        private async Task ReadLoopAsync(CancellationToken token)
        {
            var buf = new byte[8192];
            using var msg = new MemoryStream();
            while (ws.State == WebSocketState.Open)
            {
                var r = await ws.ReceiveAsync(buf, token).ConfigureAwait(false);
                if (r.MessageType == WebSocketMessageType.Close) return;
                msg.Write(buf, 0, r.Count);
                if (msg.Length > 4096)
                {
                    lock (server._gate) Close(4413);
                    return;
                }
                if (!r.EndOfMessage) continue;
                var bytes = msg.ToArray();
                msg.SetLength(0);
                lock (server._gate)
                {
                    if (r.MessageType != WebSocketMessageType.Text)
                    {
                        Close(4400);
                        return;
                    }
                    OnText(Encoding.UTF8.GetString(bytes));
                    if (_closed) return;
                }
            }
        }

        private async Task WriteLoopAsync(CancellationToken token)
        {
            await foreach (var (text, code) in _out.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                if (text is not null)
                {
                    await ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, token).ConfigureAwait(false);
                    continue;
                }
                await ws.CloseOutputAsync((WebSocketCloseStatus)code, null, token).ConfigureAwait(false);
                return;
            }
        }

        /// <summary>1通を積む（鍵 server._gate の中で呼ぶ）。droppable なら「遅れで捨てる」の試しの対象</summary>
        public void Deliver(JsonObject obj, bool droppable)
        {
            if (_closed) return;
            if (droppable && SkipNext > 0)
            {
                SkipNext--;
                _dropped++;
                return;
            }
            if (_dropped > 0)
            {
                obj = (JsonObject)obj.DeepClone();
                obj["dropped"] = _dropped;
                _dropped = 0;
            }
            _out.Writer.TryWrite((obj.ToJsonString(JsonWrite), 0));
        }

        /// <summary>閉じる番号を付けて切る（鍵 server._gate の中で呼ぶ）</summary>
        public void Close(int code)
        {
            if (_closed) return;
            _closed = true;
            _out.Writer.TryWrite((null, code));
            _out.Writer.TryComplete();
        }

        /// <summary>この線に送る形（軽い形・呼び名を含めない鍵では呼び名を外す）</summary>
        public JsonObject Shape(Kept k)
        {
            if (Light) return k.Light;
            if (Nickname || k.Full["type"]?.GetValue<string>() != "chat.message") return k.Full;
            var o = (JsonObject)k.Full.DeepClone();
            o["data"]!["marks"]!["nickname"] = null;
            return o;
        }

        private JsonObject ShapeMessage(JsonObject d)
        {
            if (Light) return LightMessage(d);
            if (Nickname) return d;
            var o = (JsonObject)d.DeepClone();
            o["marks"]!["nickname"] = null;
            return o;
        }

        /// <summary>この線の購読に合うか（省いた欄は仕様書 §6 の既定どおり）</summary>
        public bool Accepts(Kept k)
        {
            if (k.Filter is null) return true; // 誰にでも届くイベント
            if (Sub is null) return false;
            var types = Sub.Types ?? ["chat.message", "chat.deleted"];
            if (!types.Contains(k.Filter.Type)) return false;
            if (k.Filter.Type != "chat.message") return true;
            var f = k.Filter;
            if (!(Sub.Origins ?? ["live"]).Contains(f.Origin!)) return false;
            if (Sub.Kinds is not null && !Sub.Kinds.Contains(f.Kind!)) return false;
            if (Sub.Marks is not null && !f.Marks!.Any(Sub.Marks.Contains)) return false;
            if (Sub.Lanes is not null && !f.Lanes!.Any(Sub.Lanes.Contains)) return false;
            return true;
        }

        private void OnText(string text)
        {
            JsonNode? node;
            try
            {
                node = JsonNode.Parse(text);
            }
            catch (System.Text.Json.JsonException)
            {
                Close(4400);
                return;
            }
            if (node is not JsonObject j)
            {
                Close(4400);
                return;
            }
            if (KeyId is null) OnAuth(j);
            else OnRequest(j);
        }

        private static string? Str(JsonObject j, string name) =>
            j[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

        private void OnAuth(JsonObject j)
        {
            var keyId = Str(j, "keyId");
            var signature = Str(j, "signature");
            if (Str(j, "type") != "auth" || keyId is null || signature is null || signature.Length > 128)
            {
                Close(4400);
                return;
            }
            var want = Encoding.ASCII.GetBytes(System.Buffers.Text.Base64Url.EncodeToString(HMACSHA256.HashData(FakeSecret, Encoding.UTF8.GetBytes(_challenge))));
            var got = Encoding.UTF8.GetBytes(signature);
            if (!FakeKeys.TryGetValue(keyId, out var key) || server._revoked.Contains(keyId) || !CryptographicOperations.FixedTimeEquals(want, got))
            {
                server.NoteAuthFailure();
                Close(4401);
                return;
            }
            KeyId = keyId;
            Scope = key.Scope;
            Nickname = key.Nickname;
            Deliver(new JsonObject { ["type"] = "auth.ok", ["specVersion"] = SpecVersion, ["scope"] = Scope, ["nickname"] = Nickname }, droppable: false);
            var props = server.MakeEvent("properties", server.PropertiesData(Light), null, null);
            server.RememberLineOnly(props);
            Deliver(props, droppable: false);
        }

        /// <summary>回数の上限（仕様書 §11）。上限なら true。断った頼みは数えない</summary>
        private bool Limited(Queue<DateTimeOffset> list, int max)
        {
            var now = DateTimeOffset.UtcNow;
            while (list.Count > 0 && now - list.Peek() >= server.Options.RateWindow) list.Dequeue();
            if (list.Count >= max) return true;
            list.Enqueue(now);
            return false;
        }

        private void Reply(string id, JsonObject body)
        {
            body.Insert(0, "replyTo", id);
            Deliver(body, droppable: false);
        }

        private void OnRequest(JsonObject j)
        {
            var id = Str(j, "id");
            var type = Str(j, "type");
            if (id is null || id.Length is < 1 or > 64 || type is null)
            {
                Close(4400);
                return;
            }
            if (type == "history")
            {
                OnHistory(id, j);
                return;
            }
            if (type is not ("properties.get" or "subscribe"))
            {
                Reply(id, new JsonObject { ["type"] = "error", ["error"] = "unsupported" });
                return;
            }
            if (Limited(_requests, server.Options.MaxRequests))
            {
                Reply(id, new JsonObject { ["type"] = "error", ["error"] = "rateLimited" });
                return;
            }
            if (type == "properties.get")
            {
                if (j.Any(p => p.Key is not ("id" or "type")))
                {
                    Close(4400);
                    return;
                }
                Reply(id, new JsonObject { ["type"] = "properties", ["data"] = server.PropertiesData(Light) });
                return;
            }
            OnSubscribe(id, j);
        }

        private HashSet<string>? ReadList(JsonObject j, string name, string[]? allowed, out bool bad)
        {
            bad = false;
            var v = j[name];
            if (v is null) return null;
            if (v is not JsonArray arr)
            {
                bad = true;
                return null;
            }
            var set = new HashSet<string>();
            foreach (var x in arr)
            {
                if (x is not JsonValue xv || !xv.TryGetValue<string>(out var s) || s.Length == 0 || (allowed is not null && !allowed.Contains(s)))
                {
                    bad = true;
                    return null;
                }
                set.Add(s);
            }
            return set;
        }

        private void OnSubscribe(string id, JsonObject j)
        {
            string[] known = ["id", "type", "types", "origins", "kinds", "marks", "lanes", "light", "resumeFrom"];
            if (j.Any(p => !known.Contains(p.Key)))
            {
                Close(4400);
                return;
            }
            var types = ReadList(j, "types", Types, out var b1);
            var origins = ReadList(j, "origins", Origins, out var b2);
            var kinds = ReadList(j, "kinds", Kinds, out var b3);
            var marks = ReadList(j, "marks", Marks, out var b4);
            var lanes = ReadList(j, "lanes", null, out var b5);
            var lightNode = j["light"];
            var resumeNode = j["resumeFrom"];
            bool? light = null;
            if (lightNode is not null)
            {
                if (lightNode is JsonValue lv && lv.TryGetValue<bool>(out var lb)) light = lb;
                else b1 = true;
            }
            string? resumeFrom = null;
            if (resumeNode is not null)
            {
                if (resumeNode is JsonValue rv && rv.TryGetValue<string>(out var rs)) resumeFrom = rs;
                else b1 = true;
            }
            if (b1 || b2 || b3 || b4 || b5)
            {
                Close(4400);
                return;
            }
            Sub = new Subscription(types, origins, kinds, marks, lanes, light == true);
            if (string.IsNullOrEmpty(resumeFrom))
            {
                Reply(id, new JsonObject { ["type"] = "subscribed" });
                return;
            }
            if (server._breakNextResume)
            {
                server._breakNextResume = false;
                Reply(id, new JsonObject { ["type"] = "subscribed", ["resume"] = 1 });
                return;
            }
            var at = server._kept.FindIndex(k => k.Full["eventId"]!.GetValue<string>() == resumeFrom);
            IEnumerable<Kept> rest;
            if (at >= 0)
            {
                rest = server._kept.Skip(at + 1);
            }
            else if (server._lineOnlyAfter.TryGetValue(resumeFrom, out var after) && server._evictedSeq <= after)
            {
                // 線だけのイベント（つないだときの properties）の ID: それより後の窓の分（仕様書 §8）
                rest = server._kept.Where(k => SeqOf(k.Full) > after);
            }
            else
            {
                Reply(id, new JsonObject { ["type"] = "subscribed", ["resume"] = "gap" });
                return;
            }
            Reply(id, new JsonObject { ["type"] = "subscribed", ["resume"] = "ok" });
            foreach (var k in rest.ToList())
            {
                if (!Accepts(k)) continue;
                var o = (JsonObject)Shape(k).DeepClone();
                o["resent"] = true;
                Deliver(o, droppable: false);
            }
        }

        private void OnHistory(string id, JsonObject j)
        {
            string[] known = ["id", "type", "stream", "before", "limit"];
            var stream = Str(j, "stream");
            var beforeNode = j["before"];
            string? before = null;
            var badBefore = beforeNode is not null && !(beforeNode is JsonValue bv && bv.TryGetValue(out before));
            var limit = 100;
            var badLimit = j["limit"] is not null && !(j["limit"] is JsonValue lv && lv.TryGetValue(out limit));
            if (j.Any(p => !known.Contains(p.Key)) || string.IsNullOrEmpty(stream) || stream.Length > 64 || badBefore
                || (before?.Length ?? 0) > 512 || badLimit || limit is < 1 or > 200)
            {
                Close(4400);
                return;
            }
            if (Limited(_history, server.Options.MaxHistory))
            {
                Reply(id, new JsonObject { ["type"] = "error", ["error"] = "rateLimited" });
                return;
            }
            if (!server._streams.ContainsKey(stream))
            {
                Reply(id, new JsonObject { ["type"] = "error", ["error"] = "unknownStream" });
                return;
            }
            // 続きの印は仮のサーバーが決めた形（外部アプリは読まない・組み立てない）
            var past = server._past[stream];
            var end = past.Count;
            if (before is not null)
            {
                if (before.Length < 2 || before[0] != 'p' || !int.TryParse(before.AsSpan(1), out end) || end < 0 || end > past.Count)
                {
                    Reply(id, new JsonObject { ["type"] = "error", ["error"] = "badCursor" });
                    return;
                }
            }
            var startAt = Math.Max(0, end - limit);
            var messages = new JsonArray([.. past.Skip(startAt).Take(end - startAt).Select(d => (JsonNode)ShapeMessage(d).DeepClone())]);
            Reply(id, new JsonObject
            {
                ["type"] = "history",
                ["stream"] = new JsonObject { ["videoId"] = stream },
                ["messages"] = messages,
                ["next"] = startAt > 0 ? $"p{startAt}" : null,
                ["source"] = "record",
                ["countedFrom"] = past.Count > 0 ? past[0]["message"]!["publishedAt"]!.DeepClone() : null,
            });
        }
    }
}
