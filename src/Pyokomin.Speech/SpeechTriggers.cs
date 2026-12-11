using Pyokomin.Client;
using Pyokomin.Triggers;

namespace Pyokomin.Speech;

/// <summary>
/// 読む1つ（どの発言を・何と・どのレーンの声で）。声・速さ・音量は持たず、読む直前に、その時の設定から <see cref="VoiceIn"/> で引く
/// （保存の前に並んでいた発言も、保存のあとは新しい声で読む・解説 docs/speech.md）
/// </summary>
/// <param name="LaneName">レーンの名前（null ならメインのレーン）</param>
/// <param name="Keep">追いつくために捨てない物か（スパチャ・ステッカー・メンバー。利用者が選んで読ませる物を足すときも true にする）</param>
public sealed record SpeechItem(string MessageId, string Text, string? LaneName, bool Keep = false)
{
    /// <summary>メインのレーンの分か</summary>
    public bool Main => LaneName is null;

    /// <summary>「読む」を外した行でも、その行の声で読むか（Pyokomin の［テストを送る］・メインの行の声）</summary>
    public bool IgnoreRead { get; init; }

    /// <summary>決めた声（［試しに読む］のまだ保存していない値）。あれば設定から引かない</summary>
    public LaneVoice? Voice { get; init; }

    /// <summary>
    /// いまの設定で、この分を読む声を引く。読まない（保存で行が消えた・「読む」を外した）なら null（読まずに飛ばす・数えない）
    /// </summary>
    public LaneVoice? VoiceIn(SpeechSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (Voice is not null) return Voice;
        var lane = settings.Lanes.FirstOrDefault(l => (Main ? l.Main : !l.Main && l.LaneName == LaneName) && (IgnoreRead || l.Read));
        // ［テストを送る］は、メインの行が無くても既定の声で読む（メインを読まない設定でも・design §4-3）
        return lane ?? (IgnoreRead && Main ? new LaneVoice { Main = true } : null);
    }
}

/// <summary>
/// 読み上げのきっかけ（解説 docs/speech.md）。どの発言をどのレーンの声で読むかは、きっかけの部品（<see cref="TriggerEngine{T}"/>）にまかせる。
/// 読む設定のレーンを行にし（メインは MainLane・ほかは名前の Lane）、並べ方は「合った行を全部」（All）。
/// 1つの発言が複数のレーンに合ったら、合ったレーンの数だけ、それぞれの声で読む（順はその配信のレーンの並び・design §4-3）。
/// 送り直し・リプレイ・テストの配信・もらった側のギフトの行で読まない決まりは、部品の1か所にある
/// </summary>
public sealed class SpeechTriggers
{
    private readonly TriggerEngine<LaneVoice> _engine;
    private readonly PropertiesStore _store;
    private readonly SpeechFilter _filter;
    private SpeechSettings _settings = new();

    /// <summary>写しを聞く部品を作る。絞り（<paramref name="filter"/>）はアプリが持ち回す（つなぎ直しても数を続ける）</summary>
    public SpeechTriggers(PropertiesStore store, TimeProvider? time = null, SpeechFilter? filter = null)
    {
        _store = store;
        _filter = filter ?? new SpeechFilter(time);
        _engine = new TriggerEngine<LaneVoice>(store, time) { Order = TriggerOrder.All };
        _engine.FiredAll += OnFired;
        store.EventReceived += ev =>
        {
            // 消えた発言は、まだ読んでいなければ待ち行列から外す（受け取っていない ID も混ざる・仕様書 §5-2）
            if (ev.Type == EventTypes.ChatDeleted) Deleted?.Invoke(ev.GetData<ChatDeletedData>().MessageIds);
        };
    }

    /// <summary>読む物が決まった（写しの EventReceived と同じ線で呼ばれる）</summary>
    public event Action<SpeechItem>? Ready;

    /// <summary>絞りで読まなかった（合わせた数）</summary>
    public event Action<int>? Filtered;

    /// <summary>発言が消えた（ID の並び）</summary>
    public event Action<IReadOnlyList<string>>? Deleted;

    /// <summary>購読の形（本文が要るので軽い形にしない・消えた発言も受け取る）</summary>
    public static SubscribeOptions Subscription { get; } = new()
    {
        Types = [EventTypes.ChatMessage, EventTypes.ChatDeleted],
        Origins = ["live"],
    };

    /// <summary>
    /// 設定を当てる。読む設定のレーンを行にする。間は 0（同じレーンの発言が続いても全部読む・待ち行列が順に読む）
    /// </summary>
    public void Apply(SpeechSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _engine.Rules =
        [
            .. settings.Lanes.Where(l => l.Read && (l.Main || l.LaneName is { Length: > 0 }))
                .Select(l => new TriggerRule<LaneVoice>(new Trigger(l.Main ? TriggerKind.MainLane : TriggerKind.Lane, l.Main ? null : l.LaneName), l, GapSeconds: 0)),
            // Pyokomin の［テストを送る］は、メインのレーンの行の声で読む（メインを読まない設定でも・design §4-3）
            .. settings.ReadTestEvent
                ? [new TriggerRule<LaneVoice>(new Trigger(TriggerKind.TestEvent), settings.Lanes.FirstOrDefault(l => l.Main) ?? new LaneVoice { Main = true }, GapSeconds: 0)]
                : Array.Empty<TriggerRule<LaneVoice>>(),
        ];
        _engine.IncludeTestStream = settings.PlayOnTestStream;
        _engine.TestStreamOnlyWhileOpen = settings.TestStreamOnlyWhileOpen;
    }

    /// <summary>その配信に、このレーンの設定に合うレーンがあるか（窓の「いまの配信にはありません」）</summary>
    public bool HasLane(string? videoId, LaneVoice lane) => lane.Main
        ? videoId is not null && _store.LanesOf(videoId).Any(l => l.Main)
        : lane.LaneName is { Length: > 0 } name && _engine.HasLane(videoId, name);

    private void OnFired(IReadOnlyList<TriggerMatch<LaneVoice>> matches)
    {
        var ev = matches[0].Event;
        if (ev.Type == EventTypes.Test)
        {
            // 文の型は通さず届いた文のまま（切る字数は効く）。利用者が押した物なので捨てない。声はメインの行（「読む」によらない）
            var test = TextBuilder.Cut(ev.GetData<TestEventData>().Message, _settings.MaxLength);
            if (test.Length > 0) Ready?.Invoke(new SpeechItem(ev.EventId, test, LaneName: null, Keep: true) { IgnoreRead = true });
            return;
        }
        var data = ev.GetData<ChatMessageData>();
        // 読む物の絞り（種類・読まない人・読まない言葉・続け投稿）は発言ごとに1回だけ見る（2つ目のレーンの分を続け投稿として捨てない）。
        // ［テストを送る］は絞りの外（つないだことの確かめなので）
        if (!_filter.Allows(data, _settings))
        {
            Filtered?.Invoke(_filter.Skipped);
            return;
        }
        var text = TextBuilder.Build(data, _settings);
        if (text is null) return;
        // スパチャ・ステッカー・メンバー（加入・継続・ギフト）は、追いつくときにも捨てない
        var keep = data.Message.Kind is MessageKinds.Superchat or MessageKinds.Sticker or MessageKinds.Membership;
        // 文は1回作り、合ったレーンの数だけ並べる（レーンの並びの順・同じレーンの行が2つあっても1回）
        foreach (var lane in matches.Select(m => m.Rule.Payload.Main ? null : m.Rule.Payload.LaneName).Distinct())
        {
            Ready?.Invoke(new SpeechItem(data.Message.Id, text, lane, keep));
        }
    }
}
