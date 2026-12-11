using System.Text.Json;

namespace Pyokomin.Client;

/// <summary>写しの変化の「何が」（仕様書 §7 の欄の名前・JSON の名前にそろえる）</summary>
public static class PropertyNames
{
    /// <summary>全部（properties を受け取った・読み直した・切って空にした）</summary>
    public const string All = "all";
    public const string Streams = "streams";
    public const string Focus = "focus";
    public const string Lanes = "lanes";
    public const string Info = "info";
    public const string Counters = "counters";
    public const string Youtube = "youtube";
    public const string Pinned = "pinned";
    public const string Poll = "poll";
}

/// <summary>
/// 写しの変化の知らせ。What は <see cref="PropertyNames"/>。VideoId は配信ごとの欄（lanes・info・counters・youtube・pinned・poll）だけ。
/// Before と After はその欄の前の値と今の値（初めて見えた配信の欄は Before が null）。
/// Source はきっかけのイベント（読み直し・切ったときは null）。送り直し（resent）やテストの配信かを見るため
/// </summary>
public sealed record PropertyChange(string What, string? VideoId, object? Before, object? After, PyokominEvent? Source);

/// <summary>
/// プロパティの写し（解説 docs/events-and-properties.md）。名乗りの直後の properties を元にし、*.changed と stream.started／ended で新しくする。
/// 閉じた配信の分は捨てる。変わったら <see cref="Changed"/> で「何が・どの配信で・前と今」を知らせる。画面を知らない
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>アプリはつなぐ部品の EventReceived ではなく、この写しの <see cref="EventReceived"/> を聞く。写しに当てたあとで流すので、
/// 発言を受け取ったときには、その前の lanes.changed が必ず写しに入っている（聞き手を付けた順番に頼らない）</item>
/// <item>つなぎ直したら、名乗りの直後にまた properties が届くので、写しはそれで今の値にそろう（頼み直さない）。
/// 続きからが gap のとき抜けるのはイベントの方で、要るなら履歴（仕様書 §8・§9）。<see cref="RefreshAsync"/> は［読み直す］の見本</item>
/// <item>つなぎ直しを待つ間は写しを残す。利用者が切ったとき（Closed）と止まったとき（Stopped）だけ空にする</item>
/// </list>
/// </remarks>
public sealed class PropertiesStore
{
    private readonly PyokominClient? _client;
    private readonly List<StreamSummary> _streams = [];
    private readonly Dictionary<string, IReadOnlyList<Lane>> _lanes = [];
    private readonly Dictionary<string, StreamState> _states = [];

    /// <summary>つなぐ部品なしで作る（試験と、自分でイベントを渡すとき・<see cref="Receive"/>）</summary>
    public PropertiesStore()
    {
    }

    /// <summary>つなぐ部品のイベントと様子を聞く写しを作る（つなぐ前に作る）</summary>
    public PropertiesStore(PyokominClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
        client.EventReceived += Receive;
        client.StatusChanged += status =>
        {
            if (status.State is ClientState.Closed or ClientState.Stopped) Reset();
        };
    }

    /// <summary>写しが変わった（何が・どの配信で・前と今）</summary>
    public event Action<PropertyChange>? Changed;

    /// <summary>写しに当てたあとのイベント（アプリはこちらを聞く）</summary>
    public event Action<PyokominEvent>? EventReceived;

    /// <summary>最初の properties を受け取ったか（つないでいないときは false）</summary>
    public bool HasData { get; private set; }

    /// <summary>Pyokomin の版と仕様の版</summary>
    public VersionInfo? Version { get; private set; }

    /// <summary>開いている配信（開いた順）</summary>
    public IReadOnlyList<StreamSummary> Streams => _streams;

    /// <summary>焦点の配信の videoId</summary>
    public string? Focus { get; private set; }

    /// <summary>その配信のレーン（無ければ空）</summary>
    public IReadOnlyList<Lane> LanesOf(string videoId) => _lanes.TryGetValue(videoId, out var l) ? l : [];

    /// <summary>その配信の様子（まだ何も届いていなければ null）</summary>
    public StreamState? StateOf(string videoId) => _states.TryGetValue(videoId, out var s) ? s : null;

    /// <summary>いまの写しを、仕様書 §7 の Properties の形で（まだ無ければ null）</summary>
    public Properties? Snapshot() => !HasData || Version is null ? null : new Properties(
        [.. _streams],
        Focus,
        Version,
        _lanes.ToDictionary(p => p.Key, p => p.Value),
        _states.ToDictionary(p => p.Key, p => p.Value));

    /// <summary>
    /// 設定の窓で選べるレーンの名前（メインを除く・同じ名前は1つ・焦点の配信のレーンが先・あとは開いた順）。
    /// レーンの ID はチャンネルごとに別なので、設定はレーンの名前で覚える（解説 docs/speech.md）
    /// </summary>
    public IReadOnlyList<string> LaneNames()
    {
        var order = new List<string>();
        if (Focus is not null && _lanes.ContainsKey(Focus)) order.Add(Focus);
        order.AddRange(_streams.Select(s => s.VideoId).Where(id => id != Focus && _lanes.ContainsKey(id)));
        // streams.changed より先に lanes.changed が来た配信も、あとに並べる
        order.AddRange(_lanes.Keys.Where(id => !order.Contains(id)));
        var names = new List<string>();
        foreach (var id in order)
        {
            foreach (var lane in _lanes[id])
            {
                if (!lane.Main && lane.Name.Length > 0 && !names.Contains(lane.Name)) names.Add(lane.Name);
            }
        }
        return names;
    }

    /// <summary>
    /// イベントを1通受け取る: 写しに当て（<see cref="Apply"/>）、そのあとで <see cref="EventReceived"/> に流す
    /// </summary>
    public void Receive(PyokominEvent ev)
    {
        Apply(ev);
        EventReceived?.Invoke(ev);
    }

    /// <summary>写しに当てる。写しに関わる種類なら true（変わった欄は <see cref="Changed"/> で知らせる）</summary>
    public bool Apply(PyokominEvent ev)
    {
        ArgumentNullException.ThrowIfNull(ev);
        var videoId = ev.Stream?.VideoId;
        switch (ev.Type)
        {
            case EventTypes.Properties:
                Load(ev.GetData<Properties>(), ev);
                return true;
            case EventTypes.StreamsChanged:
            {
                var before = _streams.ToList();
                var now = ev.GetData<StreamsChangedData>().Streams;
                _streams.Clear();
                _streams.AddRange(now);
                // 閉じた配信の分は捨てる（また開いたら、初めて見えた配信として扱う）
                var open = now.Select(s => s.VideoId).ToHashSet();
                foreach (var id in _lanes.Keys.Where(id => !open.Contains(id)).ToList()) _lanes.Remove(id);
                foreach (var id in _states.Keys.Where(id => !open.Contains(id)).ToList()) _states.Remove(id);
                Raise(PropertyNames.Streams, null, before, now.ToList(), ev);
                return true;
            }
            case EventTypes.FocusChanged:
            {
                var before = Focus;
                Focus = ev.GetData<FocusChangedData>().VideoId;
                Raise(PropertyNames.Focus, null, before, Focus, ev);
                return true;
            }
            case EventTypes.LanesChanged when videoId is not null:
            {
                var before = _lanes.TryGetValue(videoId, out var l) ? l : null;
                var now = ev.GetData<LanesChangedData>().Lanes;
                _lanes[videoId] = now;
                Raise(PropertyNames.Lanes, videoId, before, now, ev);
                return true;
            }
            // <名前>.changed には、変わった所ではなく新しい値が丸ごと入る（仕様書 §5-1）
            case EventTypes.InfoChanged when videoId is not null:
                SetState(videoId, PropertyNames.Info, DataOrNull<StreamInfo>(ev), s => s.Info, (s, v) => s with { Info = v }, ev);
                return true;
            case EventTypes.CountersChanged when videoId is not null:
                SetState(videoId, PropertyNames.Counters, DataOrNull<Counters>(ev), s => s.Counters, (s, v) => s with { Counters = v }, ev);
                return true;
            case EventTypes.YoutubeChanged when videoId is not null:
                SetState(videoId, PropertyNames.Youtube, DataOrNull<YoutubeCounts>(ev), s => s.Youtube, (s, v) => s with { Youtube = v }, ev);
                return true;
            case EventTypes.PinnedChanged when videoId is not null:
                SetState(videoId, PropertyNames.Pinned, DataOrNull<Pinned>(ev), s => s.Pinned, (s, v) => s with { Pinned = v }, ev);
                return true;
            case EventTypes.PollChanged when videoId is not null:
                SetState(videoId, PropertyNames.Poll, DataOrNull<Poll>(ev), s => s.Poll, (s, v) => s with { Poll = v }, ev);
                return true;
            // 配信の始まりと終わりは、info の kind（と始まった時刻）を変える（続けて info.changed も届くが、届く前でも写しが合うように）
            case EventTypes.StreamStarted when videoId is not null:
            {
                var startedAt = ev.GetData<StreamStartedData>().StartedAt;
                var info = StateOf(videoId)?.Info ?? EmptyInfo;
                SetState(videoId, PropertyNames.Info, info with { Kind = "live", StartedAt = startedAt ?? info.StartedAt }, s => s.Info, (s, v) => s with { Info = v }, ev);
                return true;
            }
            case EventTypes.StreamEnded when videoId is not null:
            {
                var info = StateOf(videoId)?.Info ?? EmptyInfo;
                SetState(videoId, PropertyNames.Info, info with { Kind = "ended" }, s => s.Info, (s, v) => s with { Info = v }, ev);
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary>properties.get で取り直す（頼みと返事の見本・仕様書 §4-3・§7）。つなぐ部品なしで作った写しでは何もしない</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (_client is null) return;
        // 呼んだ線（画面の線）に戻ってから写しに当てる（写しと知らせは、いつもイベントと同じ線で触る）
        var properties = await _client.GetPropertiesAsync(cancellationToken);
        Load(properties, null);
    }

    /// <summary>つないでいない形に戻す（利用者が切った・止まった）。窓が作り直せるよう all で知らせる</summary>
    public void Reset()
    {
        if (!HasData) return;
        var before = Snapshot();
        _streams.Clear();
        _lanes.Clear();
        _states.Clear();
        Focus = null;
        Version = null;
        HasData = false;
        Raise(PropertyNames.All, null, before, null, null);
    }

    private static readonly StreamInfo EmptyInfo = new(null, null, null, null, null, null, null, null);

    private void Load(Properties p, PyokominEvent? source)
    {
        var before = Snapshot();
        Version = p.Version;
        _streams.Clear();
        _streams.AddRange(p.Streams);
        Focus = p.Focus;
        _lanes.Clear();
        foreach (var (id, lanes) in p.Lanes) _lanes[id] = lanes;
        _states.Clear();
        foreach (var (id, state) in p.StreamState) _states[id] = state;
        HasData = true;
        Raise(PropertyNames.All, null, before, Snapshot(), source);
    }

    private void SetState<T>(string videoId, string what, T? value, Func<StreamState, T?> get, Func<StreamState, T?, StreamState> set, PyokominEvent source)
        where T : class
    {
        var state = StateOf(videoId) ?? new StreamState(null, null, null, null, null);
        var before = get(state);
        _states[videoId] = set(state, value);
        Raise(what, videoId, before, value, source);
    }

    /// <summary>中身が null の知らせ（固定メッセージが外れた など）は null として読む</summary>
    private static T? DataOrNull<T>(PyokominEvent ev) where T : class =>
        ev.Data.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? null : ev.GetData<T>();

    private void Raise(string what, string? videoId, object? before, object? after, PyokominEvent? source) =>
        Changed?.Invoke(new PropertyChange(what, videoId, before, after, source));
}
