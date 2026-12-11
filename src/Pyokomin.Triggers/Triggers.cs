using System.Text.Json.Serialization;
using Pyokomin.Client;

namespace Pyokomin.Triggers;

/// <summary>
/// きっかけの種類（仕様書の値だけで見分ける）。
/// <b>新しい種類を足すときは、ここに足す</b>（そのあと <see cref="TriggerEngine{T}"/> の見分け〔MatchesEvent〕と
/// <see cref="TriggerKinds"/>・<see cref="TriggerEngine{T}.SubscriptionFor"/>・試験に足す。手順は docs/triggers.md）
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<TriggerKind>))]
public enum TriggerKind
{
    /// <summary>スパチャ（chat.message の kind: superchat・仕様書 §5-3）</summary>
    Superchat,

    /// <summary>ステッカー（kind: sticker）</summary>
    Sticker,

    /// <summary>メンバー加入（membership.type が join か milestone）</summary>
    Membership,

    /// <summary>メンバーシップのギフト（membership.type が gift。もらった側の giftReceived では当てない）</summary>
    Gift,

    /// <summary>初コメ（marks.firstComment が true）</summary>
    FirstComment,

    /// <summary>チャンネル初（marks.channelVisit が first）</summary>
    ChannelFirst,

    /// <summary>おひさしぶり（marks.channelVisit が returning）</summary>
    ChannelReturning,

    /// <summary>メインのレーンに入った発言（main が true のレーン）</summary>
    MainLane,

    /// <summary>このレーンに入った発言（<see cref="Trigger.LaneName"/> の名前で選ぶ。レーンの ID はチャンネルごとに別のため）</summary>
    Lane,

    /// <summary>ギフトなどの演出の行（chat.effect・仕様書 §5-4。kind は保証されないので全部で1つ）</summary>
    Effect,

    /// <summary>ファイル共有が届いた（share.arrived・仕様書 §5-5。自分が上げた物〔own〕では当てない）</summary>
    ShareArrived,

    /// <summary>配信が始まった（stream.started・仕様書 §5-1）</summary>
    StreamStarted,

    /// <summary>配信が終わった（stream.ended）</summary>
    StreamEnded,

    /// <summary>同時視聴者数が <see cref="Trigger.Threshold"/> を超えた（youtube.viewers.value・仕様書 §7-2）</summary>
    Viewers,

    /// <summary>高評価が <see cref="Trigger.Threshold"/> を超えた（youtube.likes.value）</summary>
    Likes,

    /// <summary>コメント数が <see cref="Trigger.Threshold"/> を超えた（counters.comments.total）</summary>
    Comments,

    /// <summary>
    /// Pyokomin の［テストを送る］（test・仕様書 §5-1）。購読によらず届き、配信によらない（テストの配信だけの決まりにはかからない）。
    /// つないだことを確かめる一番手軽な道
    /// </summary>
    TestEvent,
}

/// <summary>種類の分け方（<b>新しい種類を足したら、ここにも足す</b>）</summary>
public static class TriggerKinds
{
    /// <summary>発言（chat.message）で当たる種類</summary>
    public static bool IsMessage(TriggerKind kind) => kind is TriggerKind.Superchat or TriggerKind.Sticker or TriggerKind.Membership
        or TriggerKind.Gift or TriggerKind.FirstComment or TriggerKind.ChannelFirst or TriggerKind.ChannelReturning
        or TriggerKind.MainLane or TriggerKind.Lane;

    /// <summary>プロパティの変化（Before と After）で当たる種類</summary>
    public static bool IsThreshold(TriggerKind kind) => kind is TriggerKind.Viewers or TriggerKind.Likes or TriggerKind.Comments;

    // TestEvent は発言でもしきいでもない（誰にでも届くイベント。購読も要らない・SubscriptionFor に足す物は無い）
}

/// <summary>きっかけ（種類と、レーンの名前・しきい）</summary>
public sealed record Trigger(TriggerKind Kind, string? LaneName = null, long Threshold = 0);

/// <summary>対応表の1行。Payload は使う側が決める物（音・声など）。GapSeconds は同じ行が続けて当たらない間（秒）</summary>
public sealed record TriggerRule<T>(Trigger When, T Payload, double GapSeconds = 1);

/// <summary>当たり。Change は、しきいで当たったときの写しの変化（Before と After）</summary>
public sealed record TriggerMatch<T>(TriggerRule<T> Rule, PyokominEvent Event, PropertyChange? Change);

/// <summary>合う行が複数あったときの選び方</summary>
public enum TriggerOrder
{
    /// <summary>対応表の上の行が勝つ（効果音）</summary>
    RuleOrder,

    /// <summary>その配信のレーンの並びで先のレーンの行が勝つ（読み上げ）。レーンでない行は、レーンの行のあとに表の順</summary>
    LaneOrder,

    /// <summary>
    /// 合った行を全部（その配信のレーンの並び → 表の順）。間の中の行だけ外す（読み上げ: 合ったレーン全部で、それぞれの声で読む）。
    /// この並べ方では <see cref="TriggerEngine{T}.FiredAll"/> だけが出て、<see cref="TriggerEngine{T}.Fired"/> は出ない
    /// </summary>
    All,
}
