using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pyokomin.Client;

/// <summary>
/// Pyokomin の「イベントとプロパティ」の口（仕様書 v1）につなぐ部品。画面を知らない。
/// </summary>
/// <remarks>
/// <para>受け持つこと（Web の見本の PyokominClient と同じ）:</para>
/// <list type="bullet">
/// <item>名乗り（§3）: auth.challenge に印を付けて auth を返す</item>
/// <item>頼みと返事（§4-3）: 頼みに id を付け、返事の replyTo で結ぶ。error の返事は <see cref="PyokominRequestException"/></item>
/// <item>回数の上限（§11）: 上限を超えそうなら、送る前に待つ</item>
/// <item>つなぎ直し（§8）: 切れたら 1 秒・2 秒・4 秒…と間を延ばしてつなぎ直す。4401・4409 では止める（§10）</item>
/// <item>続きから（§8）: 最後に受け取った eventId を覚え、つなぎ直したら購読を resumeFrom 付きで出し直す</item>
/// <item>配る: イベントを種類ごとに聞き手へ。知らない種類・知らない欄は無視する（§12）</item>
/// </list>
/// <para>聞き手は <see cref="PyokominClientOptions.CallbackContext"/>（既定は作ったときの SynchronizationContext）で呼ぶ。</para>
/// </remarks>
public sealed class PyokominClient : IAsyncDisposable
{
    /// <summary>閉じる番号を利用者に見せる文（仕様書 §10）</summary>
    private static readonly Dictionary<int, string> CloseText = new()
    {
        [4400] = "送った1通の形が違いました（見本の作りの誤りです）",
        [4401] = "鍵が違うか、知らない鍵です。Pyokomin の設定の「連携」で鍵を確かめてください",
        [4408] = "5 秒以内に名乗れなかったので切られました",
        [4409] = "この鍵は取り消されました。Pyokomin の設定の「連携」で新しい鍵を作ってください",
        [4413] = "送った1通が大きすぎました（見本の作りの誤りです）",
        [4000] = "Pyokomin がつなぐ口を閉じました（終了したか、サーバーを止めました）",
    };

    private const string CannotConnectText =
        "つなげませんでした。Pyokomin が起動していないか、つなぐ先の番号が違います（Pyokomin の設定の連携の欄に出ている番号を入れてください）";

    /// <summary>同じ鍵でつなぎ直してはいけない番号（仕様書 §10）</summary>
    private static readonly HashSet<int> StopCodes = [4401, 4409];

    private readonly PyokominClientOptions _options;
    private readonly PyokominKey? _key;
    private readonly TimeProvider _time;
    private readonly SynchronizationContext? _context;
    private readonly RateLimiter _requestLimiter;
    private readonly RateLimiter _historyLimiter;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly Dictionary<string, List<Action<PyokominEvent>>> _handlers = [];
    private readonly Lock _handlersLock = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    private ClientWebSocket? _ws;
    private CancellationTokenSource? _runCts;
    private Task? _runTask;
    private TimeSpan _delay;
    private long _nextId;
    private int _generation; // つながるたびに増える。待っている間に線が替わったかを見る
    private SubscribeOptions? _subscription;

    /// <summary>部品を作る（まだつながない。<see cref="Connect"/> で始める）</summary>
    public PyokominClient(PyokominClientOptions options)
        : this(options, TimeProvider.System)
    {
    }

    /// <summary>時計を差し込んで作る（試験のため）</summary>
    public PyokominClient(PyokominClientOptions options, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _time = time;
        _context = options.CallbackContext ?? SynchronizationContext.Current;
        PyokominKey.TryParse(options.Token, out _key);
        _requestLimiter = new RateLimiter(options.MaxRequests, options.RateWindow, time);
        _historyLimiter = new RateLimiter(options.MaxHistory, options.RateWindow, time);
        _delay = options.RetryFirst;
    }

    // ---- 知らせ ----

    /// <summary>様子が変わった（つないでいる・開いた・待っている・止めた・切った）</summary>
    public event Action<ClientStatus>? StatusChanged;

    /// <summary>イベントが届いた（種類によらず全部）</summary>
    public event Action<PyokominEvent>? EventReceived;

    /// <summary>遅れのため、Pyokomin がイベントを捨てた（仕様書 §8・数は捨てた数）</summary>
    public event Action<int>? Dropped;

    /// <summary>つなぎ直したときの「続きから」の結果（ok・gap・仕様書 §8）</summary>
    public event Action<string>? Resumed;

    /// <summary>やり取りの記録（名乗りの印は伏せる）</summary>
    public event Action<RawMessage>? RawMessage;

    /// <summary>聞き手が例外を投げた・つなぎ直しの購読が思わぬ形で失敗した（部品は止めない）</summary>
    public event Action<Exception>? HandlerFailed;

    /// <summary>いまの様子</summary>
    public ClientState State { get; private set; } = ClientState.Idle;

    /// <summary>名乗りで知った鍵の見せる範囲（counts・text）</summary>
    public string? Scope { get; private set; }

    /// <summary>名乗りで知った「呼び名を含める」（1.1 から・古い Pyokomin では null）</summary>
    public bool? Nickname { get; private set; }

    /// <summary>最後に受け取ったイベントの eventId（つなぎ直しの続きからに使う）</summary>
    public string? LastEventId { get; private set; }

    /// <summary>いまの購読（まだ購読していなければ null）</summary>
    public SubscribeOptions? Subscription => _subscription;

    /// <summary>
    /// 種類ごとの聞き手を足す。返した物を Dispose すると外れる
    /// </summary>
    public IDisposable On(string type, Action<PyokominEvent> handler)
    {
        lock (_handlersLock)
        {
            if (!_handlers.TryGetValue(type, out var list)) _handlers[type] = list = [];
            list.Add(handler);
        }
        return new Unsubscriber(() =>
        {
            lock (_handlersLock)
            {
                if (_handlers.TryGetValue(type, out var list)) list.Remove(handler);
            }
        });
    }

    /// <summary>
    /// 種類ごとの聞き手を、中身を型に読んで足す（例: <c>On&lt;ChatMessageData&gt;(EventTypes.ChatMessage, ...)</c>）。
    /// 中身が型に読めなければ、その1通は聞き手に渡さず <see cref="HandlerFailed"/> で知らせる
    /// </summary>
    public IDisposable On<T>(string type, Action<PyokominEvent, T> handler) =>
        On(type, ev => handler(ev, ev.GetData<T>()));

    // ---- つなぐ・切る ----

    /// <summary>
    /// つなぐ（仕様書 §3）。切れたら自分でつなぎ直す。鍵の形が違えば、つながずに止める
    /// </summary>
    public void Connect()
    {
        if (_runTask is not null) return;
        if (_key is null)
        {
            SetStatus(new ClientStatus(ClientState.Stopped, Reason: "鍵の形が違います。Pyokomin の設定の「連携」で作った鍵をそのまま貼ってください"));
            return;
        }
        _runCts = new CancellationTokenSource();
        var token = _runCts.Token;
        _runTask = Task.Run(() => RunAsync(token), CancellationToken.None);
    }

    /// <summary>切る。つなぎ直しをやめ、返事を待っている頼みは closed で失敗にする</summary>
    public async Task CloseAsync()
    {
        var cts = _runCts;
        var run = _runTask;
        if (cts is null || run is null)
        {
            SetStatus(new ClientStatus(ClientState.Closed));
            return;
        }
        await cts.CancelAsync().ConfigureAwait(false);
        var ws = _ws;
        if (ws is not null)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException)
            {
                // 既に切れている
            }
        }
        try
        {
            await run.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        _runTask = null;
        _runCts = null;
        cts.Dispose();
        FailPending("closed");
        SetStatus(new ClientStatus(ClientState.Closed));
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync() => await CloseAsync().ConfigureAwait(false);

    /// <summary>つないで、切れたら間を空けてつなぎ直す（仕様書 §8・§10）</summary>
    private async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var (code, httpStatus) = await ConnectOnceAsync(token).ConfigureAwait(false);
            if (token.IsCancellationRequested) return;
            var reason = ReasonText(code, httpStatus);
            if (StopCodes.Contains(code))
            {
                SetStatus(new ClientStatus(ClientState.Stopped, code, reason));
                return;
            }
            var wait = _delay;
            _delay = TimeSpan.FromTicks(Math.Min(_delay.Ticks * 2, _options.RetryMax.Ticks));
            SetStatus(new ClientStatus(ClientState.Waiting, code, reason, wait));
            try
            {
                await Task.Delay(wait, _time, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private static string ReasonText(int code, HttpStatusCode? httpStatus) => httpStatus switch
    {
        HttpStatusCode.ServiceUnavailable => "つないでいる線が多すぎます（16 本まで）。ほかの外部アプリを閉じてから、またつなぎます",
        HttpStatusCode.TooManyRequests => "名乗りの失敗が続いたので、しばらく断られています。鍵を確かめてください",
        _ => CloseText.GetValueOrDefault(code, CannotConnectText),
    };

    /// <summary>1回つなぎ、切れるまで受け取る。切れたときの閉じる番号（つなげなければ 0）を返す</summary>
    private async Task<(int Code, HttpStatusCode? Http)> ConnectOnceAsync(CancellationToken token)
    {
        SetStatus(new ClientStatus(ClientState.Connecting));
        using var ws = new ClientWebSocket();
        ws.Options.CollectHttpResponseDetails = true; // 503・429 の答えを読むため（仕様書 §10）
        try
        {
            await ws.ConnectAsync(_options.Url, token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is WebSocketException or HttpRequestException)
        {
            var http = ws.HttpStatusCode == 0 ? (HttpStatusCode?)null : ws.HttpStatusCode;
            return (0, http);
        }
        catch (OperationCanceledException)
        {
            return (0, null);
        }

        _ws = ws;
        Interlocked.Increment(ref _generation);
        try
        {
            await ReceiveLoopAsync(ws, token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            // 切れた・切った
        }
        finally
        {
            _ws = null;
            Interlocked.Increment(ref _generation);
            FailPending("closed");
            if (State == ClientState.Open) State = ClientState.Connecting; // 次の様子は呼んだ側が知らせる
        }
        return ((int?)ws.CloseStatus ?? 0, null);
    }

    /// <summary>届いた物を1通ずつ読む（断片はつなぐ）</summary>
    private async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken token)
    {
        var buffer = new byte[8192];
        using var message = new MemoryStream();
        while (ws.State == WebSocketState.Open && !token.IsCancellationRequested)
        {
            var result = await ws.ReceiveAsync(buffer, token).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close) return;
            message.Write(buffer, 0, result.Count);
            if (!result.EndOfMessage) continue;
            var isText = result.MessageType == WebSocketMessageType.Text;
            var bytes = message.ToArray();
            message.SetLength(0);
            if (!isText) continue; // Pyokomin はバイナリを送らない
            var text = Encoding.UTF8.GetString(bytes);
            Raise(RawMessage, new RawMessage(false, text));
            await HandleTextAsync(ws, text, token).ConfigureAwait(false);
        }
    }

    /// <summary>名乗りの物（auth.challenge・auth.ok）と、それ以外に分ける</summary>
    private async Task HandleTextAsync(ClientWebSocket ws, string text, CancellationToken token)
    {
        JsonElement m;
        try
        {
            using var doc = JsonDocument.Parse(text);
            m = doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return; // 読めない物は無視
        }
        if (m.ValueKind != JsonValueKind.Object) return;
        var type = GetString(m, "type");
        if (type == "auth.challenge")
        {
            var challenge = GetString(m, "challenge");
            if (challenge is not null && _key is not null) await SendAuthAsync(ws, challenge, token).ConfigureAwait(false);
            return;
        }
        if (type == "auth.ok")
        {
            Scope = GetString(m, "scope");
            Nickname = m.TryGetProperty("nickname", out var n) && n.ValueKind is JsonValueKind.True or JsonValueKind.False ? n.GetBoolean() : null;
            _delay = _options.RetryFirst;
            // 出し直すかは開いたことを知らせる前に決める（開いた知らせの聞き手の中で購読したら、それが最初の購読になる）
            var resubscribe = _subscription is not null;
            SetStatus(new ClientStatus(ClientState.Open, Scope: Scope));
            if (resubscribe) _ = ResubscribeAsync();
            return;
        }
        HandleMessage(m);
    }

    /// <summary>challenge に印を付けて名乗る（仕様書 §3）。記録には印を伏せて出す</summary>
    private async Task SendAuthAsync(ClientWebSocket ws, string challenge, CancellationToken token)
    {
        var signature = _key!.Sign(challenge);
        var text = new JsonObject { ["type"] = "auth", ["keyId"] = _key.KeyId, ["signature"] = signature }.ToJsonString(PyokominJson.Options);
        Raise(RawMessage, new RawMessage(true, new JsonObject { ["type"] = "auth", ["keyId"] = _key.KeyId, ["signature"] = "（伏せた）" }.ToJsonString(PyokominJson.Options)));
        await SendTextAsync(ws, text, token).ConfigureAwait(false);
    }

    /// <summary>replyTo があれば頼みへの返事、eventId があればイベント、どちらも無ければ無視（仕様書 §4-1）</summary>
    private void HandleMessage(JsonElement m)
    {
        if (m.TryGetProperty("dropped", out var d) && d.ValueKind == JsonValueKind.Number && d.TryGetInt32(out var dropped) && dropped > 0)
        {
            // 返事に付くこともある（仕様書 §4-2）
            Raise(Dropped, dropped);
        }
        if (m.TryGetProperty("replyTo", out var replyTo))
        {
            var id = replyTo.ValueKind == JsonValueKind.String ? replyTo.GetString() : null;
            if (id is null || !_pending.TryRemove(id, out var tcs)) return;
            if (GetString(m, "type") == "error") tcs.TrySetException(new PyokominRequestException(GetString(m, "error") ?? "failed"));
            else tcs.TrySetResult(m);
            return;
        }
        if (!m.TryGetProperty("eventId", out _)) return; // 知らない物は無視（仕様書 §12）
        PyokominEvent ev;
        try
        {
            ev = m.Deserialize<PyokominEvent>(PyokominJson.Options)!;
        }
        catch (JsonException e)
        {
            Raise(HandlerFailed, (Exception)e);
            return;
        }
        LastEventId = ev.EventId;
        Raise(EventReceived, ev);
        List<Action<PyokominEvent>>? list;
        lock (_handlersLock)
        {
            list = _handlers.TryGetValue(ev.Type, out var l) ? [.. l] : null;
        }
        if (list is null) return;
        foreach (var handler in list) Raise(handler, ev);
    }

    // ---- 頼み ----

    /// <summary>
    /// 頼みを送り、返事を待つ（返事そのものを返す）。error の返事は <see cref="PyokominRequestException"/>。
    /// 回数の上限を超えそうなら待ってから送る（仕様書 §11）。つながっていなければ notOpen
    /// </summary>
    public async Task<JsonElement> RequestAsync(string type, object? body = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(type);
        if (State != ClientState.Open) throw new PyokominRequestException("notOpen");
        var generation = Volatile.Read(ref _generation);
        var limiter = type == "history" ? _historyLimiter : _requestLimiter;
        await limiter.WaitAsync(cancellationToken).ConfigureAwait(false);
        var ws = _ws;
        if (ws is null || State != ClientState.Open || generation != Volatile.Read(ref _generation))
        {
            throw new PyokominRequestException("notOpen");
        }

        var id = "r" + Interlocked.Increment(ref _nextId);
        var request = body is null ? new JsonObject() : JsonSerializer.SerializeToNode(body, PyokominJson.Options)!.AsObject();
        request.Insert(0, "id", id);
        request.Insert(1, "type", type);
        var text = request.ToJsonString(PyokominJson.Options);

        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        using var registration = cancellationToken.Register(() =>
        {
            if (_pending.TryRemove(id, out var t)) t.TrySetCanceled(cancellationToken);
        });
        Raise(RawMessage, new RawMessage(true, text));
        try
        {
            await SendTextAsync(ws, text, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is WebSocketException or ObjectDisposedException)
        {
            _pending.TryRemove(id, out _);
            throw new PyokominRequestException("closed");
        }
        return await tcs.Task.ConfigureAwait(false);
    }

    /// <summary>プロパティの全部（仕様書 §7）</summary>
    public async Task<Properties> GetPropertiesAsync(CancellationToken cancellationToken = default)
    {
        var reply = await RequestAsync("properties.get", null, cancellationToken).ConfigureAwait(false);
        return reply.GetProperty("data").Deserialize<Properties>(PyokominJson.Options)!;
    }

    /// <summary>
    /// 購読する（仕様書 §6）。覚えておき、つなぎ直したら最後の eventId からの続きを頼んで出し直す（§8）。
    /// まだつながっていなければ覚えるだけで null を返す（開いたら送る）
    /// </summary>
    public Task<SubscribeReply?> SubscribeAsync(SubscribeOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        _subscription = options;
        if (State != ClientState.Open) return Task.FromResult<SubscribeReply?>(null);
        return SendSubscribeAsync(resume: false, cancellationToken);
    }

    /// <summary>
    /// つなぎ直したあとの購読（待たずに走らせる）。投げっぱなしにしないため、ここで全部の例外を受ける。
    /// 頼みの失敗（notOpen・closed・error の返事）は次のつなぎ直しでまた送るので黙る。思わぬ例外は <see cref="HandlerFailed"/> で知らせる
    /// </summary>
    private async Task ResubscribeAsync()
    {
        try
        {
            await SendSubscribeAsync(resume: true).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Raise(HandlerFailed, e);
        }
    }

    /// <summary>覚えた購読を送る。resume なら最後に受け取った eventId を resumeFrom に入れる</summary>
    private async Task<SubscribeReply?> SendSubscribeAsync(bool resume, CancellationToken cancellationToken = default)
    {
        var body = JsonSerializer.SerializeToNode(_subscription, PyokominJson.Options)!.AsObject();
        if (resume && LastEventId is not null) body["resumeFrom"] = LastEventId;
        try
        {
            var reply = await RequestAsync("subscribe", body, cancellationToken).ConfigureAwait(false);
            var result = reply.Deserialize<SubscribeReply>(PyokominJson.Options)!;
            if (result.Resume is not null) Raise(Resumed, result.Resume);
            return result;
        }
        catch (PyokominRequestException) when (resume)
        {
            return null; // つなぎ直しの購読の失敗は、次のつなぎ直しでまた送る
        }
    }

    /// <summary>
    /// 履歴の1ページ（仕様書 §9）。Messages は古い順。Next を次の <paramref name="before"/> に入れると前のページ
    /// </summary>
    public async Task<HistoryPage> GetHistoryAsync(string stream, string? before = null, int? limit = null, CancellationToken cancellationToken = default)
    {
        var body = new JsonObject { ["stream"] = stream };
        if (before is not null) body["before"] = before;
        if (limit is not null) body["limit"] = limit;
        var reply = await RequestAsync("history", body, cancellationToken).ConfigureAwait(false);
        return reply.Deserialize<HistoryPage>(PyokominJson.Options)!;
    }

    // ---- 下回り ----

    private async Task SendTextAsync(ClientWebSocket ws, string text, CancellationToken token)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        await _sendLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await ws.SendAsync(bytes, WebSocketMessageType.Text, true, token).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private void FailPending(string code)
    {
        foreach (var id in _pending.Keys)
        {
            if (_pending.TryRemove(id, out var tcs)) tcs.TrySetException(new PyokominRequestException(code));
        }
    }

    private void SetStatus(ClientStatus status)
    {
        State = status.State;
        Raise(StatusChanged, status);
    }

    private static string? GetString(JsonElement m, string name) =>
        m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>聞き手を呼ぶ（呼ぶ所があればそこへ送る）。聞き手の誤りで部品を止めない</summary>
    private void Raise<T>(Action<T>? handler, T value)
    {
        if (handler is null) return;
        void Call()
        {
            try
            {
                handler(value);
            }
            catch (Exception e)
            {
                if (!ReferenceEquals(handler, HandlerFailed)) HandlerFailed?.Invoke(e);
            }
        }
        if (_context is null) Call();
        else _context.Post(_ => Call(), null);
    }

    private sealed class Unsubscriber(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;

        /// <summary>聞くのをやめる（2回呼んでも1回だけ）</summary>
    public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
    }
}
