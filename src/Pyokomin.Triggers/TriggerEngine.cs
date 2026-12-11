using Pyokomin.Client;

namespace Pyokomin.Triggers;

/// <summary>
/// きっかけの仕組み（解説 docs/triggers.md）。プロパティの写し（<see cref="PropertiesStore"/>）を聞き、
/// 届いたイベントとプロパティの変化から、対応表（<see cref="Rules"/>）の行を1つ決めて <see cref="Fired"/> で知らせる。
/// 画面も音も知らない。行にぶら下げる物（音・声など）は使う側が決める（<see cref="TriggerRule{T}.Payload"/>）
/// </summary>
/// <remarks>
/// 二重や取りこぼしを作らない決まり（わけは docs/triggers.md）:
/// <list type="bullet">
/// <item>続きからの送り直し（resent）では当てない（つなぎ直しで昔の分がまとめて当たらないように・仕様書 §8）</item>
/// <item>リプレイの発言（origin が replay）では当てない（過去の発言で鳴らない・仕様書 §6）</item>
/// <item>テストの配信は <see cref="IncludeTestStream"/> のときだけ（仕様書 §14）</item>
/// <item>メンバーシップをもらった側の行（giftReceived）では当てない（贈った側の1回で当てる・仕様書 §5-3）</item>
/// <item>自分が上げた共有（share.arrived の own）では当てない（仕様書 §5-5）</item>
/// <item>chat.effect の kind は見ない（保証されないため・仕様書 §5-4）</item>
/// <item>レーンは名前で選び、写しのその配信のレーンの一覧で ID を引く（ID はチャンネルごとに別・仕様書 §7）</item>
/// <item>しきいは写しの変化の Before と After で、N 以下から N を超えたときに1回（仕様書 §7-2）</item>
/// <item>1つのイベントで当てるのは1行だけ。選んだ行が間の中なら、下の行へ回さない（<see cref="TriggerOrder.All"/> のときは合った行を全部・間の中の行だけ外す）</item>
/// </list>
/// </remarks>
public sealed class TriggerEngine<T>
{
    private readonly PropertiesStore _store;
    private readonly TimeProvider _time;
    private readonly Dictionary<TriggerRule<T>, DateTimeOffset> _lastFired = new(ReferenceEqualityComparer.Instance);

    // しきいの「最後に数えた値」（配信ごと・数ごと）。写しは null も含めてそのまま映すので、
    // 「null の間は数えない（null をまたいで前の値と比べる）」ための覚えは使う側（ここ）が持つ。閉じた配信と all で捨てる
    private readonly Dictionary<(string VideoId, TriggerKind Metric), long> _lastCounted = [];

    // いま当てているイベントで、しきいを越えた数（写しの Changed は、同じイベントの EventReceived より先に呼ばれる）
    private readonly List<(PyokominEvent Source, TriggerKind Metric, long Before, long After, PropertyChange Change)> _crossings = [];

    private IReadOnlyList<TriggerRule<T>> _rules = [];

    /// <summary>写しを聞いて、きっかけを決める部品を作る</summary>
    public TriggerEngine(PropertiesStore store, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _time = time ?? TimeProvider.System;
        store.Changed += OnChanged;
        store.EventReceived += OnEvent;
    }

    /// <summary>対応表。替えると、間の覚えを捨てる</summary>
    public IReadOnlyList<TriggerRule<T>> Rules
    {
        get => _rules;
        set
        {
            _rules = value ?? [];
            _lastFired.Clear();
        }
    }

    /// <summary>合う行が複数あったときの選び方（既定は上の行が勝つ）</summary>
    public TriggerOrder Order { get; set; } = TriggerOrder.RuleOrder;

    /// <summary>テストの配信（外枠に test のあるイベント）でも当てるか</summary>
    public bool IncludeTestStream { get; set; } = true;

    /// <summary>
    /// テストの配信が開いている間は、テストの配信だけで当てるか（既定 true）。写しにテストの配信
    /// （info.test が true か、videoId が test- で始まる）がある間は、ほかの配信のイベントと変化では当てない。閉じたら元に戻る。
    /// わけ: 本物の配信を開いたままテストモードで試すと、両方が混ざって見比べられない（仕様書 §14）
    /// </summary>
    public bool TestStreamOnlyWhileOpen { get; set; } = true;

    /// <summary>
    /// 行が当たった。1つのイベントで多くても1回。
    /// 写しの <see cref="PropertiesStore.EventReceived"/> と同じ線で呼ばれる（常駐の土台では、つなぐ部品の聞き手と同じ画面の線）
    /// </summary>
    public event Action<TriggerMatch<T>>? Fired;

    /// <summary>
    /// 合った行が全部そろった（<see cref="Order"/> が <see cref="TriggerOrder.All"/> のときだけ・合った行が1つ以上のとき1つのイベントで1回）。
    /// 並びはその配信のレーンの並び → 表の順。All のときは <see cref="Fired"/> を出さず、ほかの並べ方のときはこれを出さない
    /// </summary>
    public event Action<IReadOnlyList<TriggerMatch<T>>>? FiredAll;

    /// <summary>その配信に、この名前のレーンがあるか（窓の「いまの配信にはありません」）</summary>
    public bool HasLane(string? videoId, string laneName) =>
        videoId is not null && _store.LanesOf(videoId).Any(l => !l.Main && l.Name == laneName);

    /// <summary>
    /// きっかけに要る種類だけを購読する形（要らなければ null・購読しない）。origins は live だけ。
    /// <b>新しい種類を足したら、ここにも足す</b>（購読しないと届かない種類のとき）
    /// </summary>
    public static SubscribeOptions? SubscriptionFor(IEnumerable<Trigger> triggers, bool light)
    {
        var list = triggers.ToList();
        var types = new List<string>();
        if (list.Any(t => TriggerKinds.IsMessage(t.Kind))) types.Add(EventTypes.ChatMessage);
        if (list.Any(t => t.Kind == TriggerKind.Effect)) types.Add(EventTypes.ChatEffect);
        if (list.Any(t => t.Kind == TriggerKind.ShareArrived)) types.Add(EventTypes.ShareArrived);
        if (types.Count == 0) return null;
        return new SubscribeOptions { Types = types, Origins = ["live"], Light = light ? true : null };
    }

    /// <summary>
    /// イベントを1通見て、当てる行を決める（<see cref="Fired"/> を呼ぶ前の計算・間の覚えも進める）。当てなければ null
    /// </summary>
    public TriggerMatch<T>? Evaluate(PyokominEvent ev)
    {
        ArgumentNullException.ThrowIfNull(ev);
        // 取り違えを黙らせない: All のときに1行だけ選ぶと、2つ目からの行が黙って消える
        if (Order == TriggerOrder.All) throw new InvalidOperationException("Order が All のときは EvaluateAll を使ってください");
        var candidates = Candidates(ev);
        if (candidates.Count == 0) return null;
        var chosen = Order == TriggerOrder.LaneOrder
            ? candidates.OrderBy(c => c.LaneIndex).ThenBy(c => c.Index).First()
            : candidates[0];
        // 選んだ行が間の中なら、下の行へ回さず当てない（同じ出来事で別の音が鳴る、を作らない）
        var now = _time.GetUtcNow();
        if (InGap(chosen.Rule, now)) return null;
        _lastFired[chosen.Rule] = now;
        return new TriggerMatch<T>(chosen.Rule, ev, chosen.Change);
    }

    /// <summary>
    /// イベントを1通見て、合った行を全部返す（<see cref="TriggerOrder.All"/> のとき・<see cref="FiredAll"/> を呼ぶ前の計算）。
    /// 並びはその配信のレーンの並び → 表の順。間の中の行だけ外し、ほかは返す。当てる行が無ければ空。
    /// 当てない決まり（送り直し・リプレイ・テストの配信など）は <see cref="Evaluate"/> と同じ1か所
    /// </summary>
    public IReadOnlyList<TriggerMatch<T>> EvaluateAll(PyokominEvent ev)
    {
        ArgumentNullException.ThrowIfNull(ev);
        if (Order != TriggerOrder.All) throw new InvalidOperationException("Order が All でないときは Evaluate を使ってください");
        var now = _time.GetUtcNow();
        var matches = new List<TriggerMatch<T>>();
        foreach (var c in Candidates(ev).OrderBy(c => c.LaneIndex).ThenBy(c => c.Index))
        {
            if (InGap(c.Rule, now)) continue;
            _lastFired[c.Rule] = now;
            matches.Add(new TriggerMatch<T>(c.Rule, ev, c.Change));
        }
        return matches;
    }

    private bool InGap(TriggerRule<T> rule, DateTimeOffset now) =>
        _lastFired.TryGetValue(rule, out var last) && now - last < TimeSpan.FromSeconds(Math.Max(0, rule.GapSeconds));

    /// <summary>当てない決まりを通ったあとの、イベントに合う行（表の順）。当てない決まりはここの1か所</summary>
    private List<(TriggerRule<T> Rule, int Index, int LaneIndex, PropertyChange? Change)> Candidates(PyokominEvent ev)
    {
        var candidates = new List<(TriggerRule<T> Rule, int Index, int LaneIndex, PropertyChange? Change)>();
        var crossings = _crossings.Where(c => ReferenceEquals(c.Source, ev)).ToList();
        _crossings.Clear();
        // 続きからの送り直し（resent）は当てない: つなぎ直しで、切れていた間の分がまとめて鳴るのを防ぐ（仕様書 §8）
        if (ev.Resent == true) return candidates;
        // テストの配信（外枠に test）は選べる: テストモードで試すときは当て、本番だけにしたいときは外す（仕様書 §4-2・§14）
        if (ev.IsTest && !IncludeTestStream) return candidates;
        // テストの配信が開いている間は、テストの配信だけ（本物の配信と混ざって見比べられないため・仕様書 §14）
        if (TestStreamOnlyWhileOpen && ev.Stream?.VideoId is { } videoId && !IsTestStream(videoId) && IsTestStreamOpen()) return candidates;

        var message = ev.Type == EventTypes.ChatMessage ? ev.GetData<ChatMessageData>() : null;
        for (var i = 0; i < _rules.Count; i++)
        {
            var rule = _rules[i];
            if (!MatchesEvent(rule.When, ev, message, crossings, out var laneIndex, out var change)) continue;
            candidates.Add((rule, i, laneIndex, change));
        }
        return candidates;
    }

    /// <summary>テストの配信か（info.test が true か、videoId が test- で始まる・仕様書 §14）</summary>
    private bool IsTestStream(string videoId) =>
        videoId.StartsWith("test-", StringComparison.Ordinal) || _store.StateOf(videoId)?.Info?.Test == true;

    /// <summary>写しにテストの配信が開いているか</summary>
    private bool IsTestStreamOpen() => _store.Streams.Any(s => IsTestStream(s.VideoId));

    private void OnEvent(PyokominEvent ev)
    {
        if (Order == TriggerOrder.All)
        {
            var all = EvaluateAll(ev);
            if (all.Count > 0) FiredAll?.Invoke(all);
            return;
        }
        var match = Evaluate(ev);
        if (match is not null) Fired?.Invoke(match);
    }

    /// <summary>
    /// 1つの行がイベントに合うか。laneIndex は LaneOrder の並べ替え用（その配信のレーンの並びの位置・レーンでなければ大きい値）。
    /// <b>新しい種類を足したら、ここに見分けを足す</b>
    /// </summary>
    private bool MatchesEvent(Trigger t, PyokominEvent ev, ChatMessageData? m, List<(PyokominEvent Source, TriggerKind Metric, long Before, long After, PropertyChange Change)> crossings,
        out int laneIndex, out PropertyChange? change)
    {
        laneIndex = int.MaxValue;
        change = null;
        if (TriggerKinds.IsMessage(t.Kind))
        {
            if (m is null || ev.Stream?.VideoId is not { } videoId) return false;
            // リプレイの発言（origin が replay）は当てない: 過去の発言で鳴らない（仕様書 §5-3・§6）。
            // もらった側のギフトの行（giftReceived）は当てない: 1回のギフトで、贈った行ともらった人数分の行が届くため、贈った側の1回で当てる（仕様書 §5-3）
            if (m.Origin != "live" || m.Message.Membership?.Type == "giftReceived") return false;
            return t.Kind switch
            {
                TriggerKind.Superchat => m.Message.Kind == MessageKinds.Superchat,
                TriggerKind.Sticker => m.Message.Kind == MessageKinds.Sticker,
                TriggerKind.Membership => m.Message.Kind == MessageKinds.Membership && m.Message.Membership?.Type is "join" or "milestone",
                TriggerKind.Gift => m.Message.Kind == MessageKinds.Membership && m.Message.Membership?.Type == "gift",
                TriggerKind.FirstComment => m.Marks.FirstComment == true,
                TriggerKind.ChannelFirst => m.Marks.ChannelVisit == "first",
                TriggerKind.ChannelReturning => m.Marks.ChannelVisit == "returning",
                TriggerKind.MainLane => LaneMatch(videoId, m.Lanes, l => l.Main, out laneIndex),
                TriggerKind.Lane => t.LaneName is { Length: > 0 } name && LaneMatch(videoId, m.Lanes, l => !l.Main && l.Name == name, out laneIndex),
                _ => false,
            };
        }
        switch (t.Kind)
        {
            case TriggerKind.Effect:
                // kind は見ない: YouTube の作りによって変わり、保証されないため（仕様書 §5-4）
                return ev.Type == EventTypes.ChatEffect;
            case TriggerKind.ShareArrived:
                // 自分が上げた共有（own）では当てない: 自分の操作で自分に鳴らない（仕様書 §5-5）
                return ev.Type == EventTypes.ShareArrived && !ev.GetData<ShareArrivedData>().Own;
            case TriggerKind.StreamStarted:
                return ev.Type == EventTypes.StreamStarted;
            case TriggerKind.StreamEnded:
                return ev.Type == EventTypes.StreamEnded;
            case TriggerKind.TestEvent:
                // Pyokomin の［テストを送る］。配信によらないので、テストの配信だけの決まりにはかからない（外枠に stream が無い）
                return ev.Type == EventTypes.Test;
            case TriggerKind.Viewers or TriggerKind.Likes or TriggerKind.Comments:
                foreach (var c in crossings)
                {
                    if (c.Metric != t.Kind || c.Before > t.Threshold || c.After <= t.Threshold) continue;
                    change = c.Change;
                    return true;
                }
                return false;
            default:
                return false;
        }
    }

    /// <summary>発言の合ったレーンのうち、条件に合うレーンがあるか。あれば、その配信のレーンの並びでの位置</summary>
    private bool LaneMatch(string videoId, IReadOnlyList<string> messageLanes, Func<Lane, bool> pick, out int index)
    {
        var lanes = _store.LanesOf(videoId);
        for (var i = 0; i < lanes.Count; i++)
        {
            if (!pick(lanes[i]) || !messageLanes.Contains(lanes[i].Id)) continue;
            index = i;
            return true;
        }
        index = int.MaxValue;
        return false;
    }

    /// <summary>写しの変化から、しきいを越えた数を拾う（当てるのは、同じイベントの EventReceived のとき）</summary>
    private void OnChanged(PropertyChange c)
    {
        switch (c.What)
        {
            case PropertyNames.All:
                // つないだ・つなぎ直した・読み直した: 写しの値で「最後に数えた値」を置き直すだけで、比べない（そのとき既に超えていても鳴らさない）。
                // 捨てると、properties で 100 → null → 101 のとき、101 と比べる値が無くなって当たらない
                _lastCounted.Clear();
                if (c.After is Properties p)
                {
                    foreach (var (videoId, state) in p.StreamState)
                    {
                        Seed(videoId, TriggerKind.Viewers, state.Youtube?.Viewers?.Value);
                        Seed(videoId, TriggerKind.Likes, state.Youtube?.Likes?.Value);
                        Seed(videoId, TriggerKind.Comments, state.Counters?.Comments.Total);
                    }
                }
                return;
            case PropertyNames.Streams when c.After is IReadOnlyList<StreamSummary> open:
                var ids = open.Select(s => s.VideoId).ToHashSet();
                foreach (var key in _lastCounted.Keys.Where(k => !ids.Contains(k.VideoId)).ToList()) _lastCounted.Remove(key);
                return;
            case PropertyNames.Counters when c.VideoId is { } v && c.Source is { } src:
                Count(src, c, v, TriggerKind.Comments, (c.Before as Counters)?.Comments.Total, (c.After as Counters)?.Comments.Total);
                return;
            case PropertyNames.Youtube when c.VideoId is { } v && c.Source is { } src:
                Count(src, c, v, TriggerKind.Viewers, (c.Before as YoutubeCounts)?.Viewers?.Value, (c.After as YoutubeCounts)?.Viewers?.Value);
                Count(src, c, v, TriggerKind.Likes, (c.Before as YoutubeCounts)?.Likes?.Value, (c.After as YoutubeCounts)?.Likes?.Value);
                return;
        }
    }

    private void Seed(string videoId, TriggerKind metric, long? value)
    {
        if (value is { } v) _lastCounted[(videoId, metric)] = v;
    }

    /// <summary>
    /// 数を1つ数える。今の値が null なら数えない（最後に数えた値はそのまま）。
    /// 前の値は写しの Before、それが null なら最後に数えた値。どちらも無ければ（初めて見えた配信）元の値にするだけ
    /// </summary>
    private void Count(PyokominEvent source, PropertyChange change, string videoId, TriggerKind metric, long? before, long? after)
    {
        if (after is not { } now) return;
        var key = (videoId, metric);
        var previous = before ?? (_lastCounted.TryGetValue(key, out var last) ? last : null);
        if (previous is { } p) _crossings.Add((source, metric, p, now, change));
        _lastCounted[key] = now;
    }
}
