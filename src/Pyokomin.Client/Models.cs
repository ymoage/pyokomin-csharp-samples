using System.Text.Json;

namespace Pyokomin.Client;

// 仕様書（events-v1.md）の形を、そのまま C# の record に写した物。
// - 名前は仕様書の欄の名前（JSON は camelCase・C# は PascalCase）
// - 値の一覧が決まっている欄（kind・role など）も string で持つ。v1 の中で値が増えることがあり（仕様書 §12）、
//   enum にすると知らない値で読めなくなるため。使う値は下の *Names クラスの定数で比べる
// - 知らない欄は System.Text.Json が読み飛ばす（仕様書 §12「知らない欄は無視」）
// - 「分からない」「読めていない」が null の欄は、null を許す型にしてある

/// <summary>イベントの外枠（仕様書 §4-2）。中身は <see cref="Data"/>（種類ごとに <see cref="GetData{T}"/> で読む）</summary>
public sealed record PyokominEvent(
    string SpecVersion,
    string EventId,
    long Seq,
    string Type,
    DateTimeOffset OccurredAt,
    StreamRef? Stream,
    JsonElement Data,
    int? Dropped,
    bool? Resent,
    TestMark? Test)
{
    /// <summary>中身を型に読む。形が合わなければ例外</summary>
    public T GetData<T>() => Data.Deserialize<T>(PyokominJson.Options)
        ?? throw new JsonException($"{Type} の data が空です");

    /// <summary>テストモードの試しのイベントか（外枠に test がある・仕様書 §4-2・§14）</summary>
    public bool IsTest => Test is not null;
}

/// <summary>どの配信の出来事か</summary>
public sealed record StreamRef(string VideoId);

/// <summary>テストモードの印（仕様書 §4-2・1.1 から）。step は manual のとき null</summary>
public sealed record TestMark(string Scenario, int? Step, string Label);

// ---- 発言（§5-3） ----

/// <summary><c>chat.message</c> の data・履歴の1件（仕様書 §5-3・§9）</summary>
public sealed record ChatMessageData(string Origin, ChatMessage Message, Marks Marks, IReadOnlyList<string> Lanes);

/// <summary>発言の事実（仕様書 §5-3）。軽い形では Segments が null（§6-1）</summary>
public sealed record ChatMessage(
    string Id,
    DateTimeOffset PublishedAt,
    string Kind,
    IReadOnlyList<Segment>? Segments,
    Author Author,
    Superchat? Superchat,
    Sticker? Sticker,
    Membership? Membership);

/// <summary>本文の部品。Type が text・emoji・link（仕様書 §5-3）。知らない Type は無視する</summary>
public sealed record Segment(string Type, string? Text, string? Name, string? ImageUrl, bool? Custom, string? Url);

/// <summary>書いた人。軽い形では ChannelId・Handle・IconUrl・MemberBadgeUrl が null（§6-1）</summary>
public sealed record Author(string? ChannelId, string? Handle, string? IconUrl, string? MemberBadgeUrl, string Role, int? MemberMonths);

/// <summary>スパチャ。Amount は人に見せる文・Value は数</summary>
public sealed record Superchat(string Amount, decimal Value, string? Currency, int? Tier);

/// <summary>ステッカー。軽い形では ImageUrl・Alt が null</summary>
public sealed record Sticker(string Amount, decimal Value, string? Currency, string? ImageUrl, string? Alt);

/// <summary>メンバー。Type は join・milestone・gift・giftReceived</summary>
public sealed record Membership(string Type, int? Months, string? LevelName, int? GiftCount);

/// <summary>見立て（仕様書 §5-3）。FirstComment は true・false・null（分からない）。Nickname は 1.1 から</summary>
public sealed record Marks(bool? FirstComment, string? ChannelVisit, int? GapDays, bool Renamed, bool Own, string? Nickname);

// ---- そのほかのイベントの data（§5-1・§5-2） ----

/// <summary><c>chat.deleted</c>。受け取っていない ID も混ざる</summary>
public sealed record ChatDeletedData(IReadOnlyList<string> MessageIds);

/// <summary><c>chat.effect</c>。Kind と Raw の形は保証されない。軽い形では Raw が null</summary>
public sealed record ChatEffectData(string Key, DateTimeOffset At, string Kind, JsonElement? Raw);

/// <summary><c>share.arrived</c>。軽い形では Name が null</summary>
public sealed record ShareArrivedData(string Kind, string? Name, bool Own);

/// <summary><c>streams.changed</c></summary>
public sealed record StreamsChangedData(IReadOnlyList<StreamSummary> Streams);

/// <summary><c>focus.changed</c></summary>
public sealed record FocusChangedData(string? VideoId);

/// <summary><c>lanes.changed</c></summary>
public sealed record LanesChangedData(IReadOnlyList<Lane> Lanes);

/// <summary><c>stream.started</c></summary>
public sealed record StreamStartedData(DateTimeOffset? StartedAt);

/// <summary><c>test</c>（設定の「テストを送る」）</summary>
public sealed record TestEventData(string Message);

// ---- プロパティ（§7） ----

/// <summary>プロパティの全部（仕様書 §7）。<c>properties</c> イベントの data・<c>properties.get</c> の返事の data</summary>
public sealed record Properties(
    IReadOnlyList<StreamSummary> Streams,
    string? Focus,
    VersionInfo Version,
    IReadOnlyDictionary<string, IReadOnlyList<Lane>> Lanes,
    IReadOnlyDictionary<string, StreamState> StreamState);

/// <summary>開いている配信</summary>
public sealed record StreamSummary(string VideoId, string? Title, ChannelRef? Channel);

/// <summary>チャンネル</summary>
public sealed record ChannelRef(string? Id, string? Name);

/// <summary>Pyokomin の版と仕様の版</summary>
public sealed record VersionInfo(string App, string SpecVersion);

/// <summary>レーン（ID と名前・メインか）</summary>
public sealed record Lane(string Id, string Name, bool Main);

/// <summary>配信ごとの物（仕様書 §7-2）。まだ読めていない物は null</summary>
public sealed record StreamState(StreamInfo? Info, Counters? Counters, YoutubeCounts? Youtube, Pinned? Pinned, Poll? Poll);

/// <summary>配信の情報。Kind は upcoming・live・ended・null。Test は 1.1 から（テストの配信なら true）</summary>
public sealed record StreamInfo(
    string? Title,
    ChannelRef? Channel,
    string? Kind,
    bool? Premiere,
    DateTimeOffset? StartedAt,
    bool? Own,
    string? Restriction,
    bool? Test);

/// <summary>Pyokomin が数えた数（仕様書 §7-2）</summary>
public sealed record Counters(
    RoleCounts Comments,
    RoleCounts Commenters,
    int FirstCommenters,
    MoneyCounts Superchats,
    MoneyCounts Stickers,
    MembershipCounts Memberships,
    IReadOnlyDictionary<string, int> Lanes,
    DateTimeOffset? CountedFrom,
    bool Complete);

/// <summary>役割ごとの数</summary>
public sealed record RoleCounts(int Total, int Owner, int Moderator, int Member, int Viewer, int Unknown);

/// <summary>件数と通貨ごとの合計（通貨が分からない分は "unknown"・金額は小数のことがある）</summary>
public sealed record MoneyCounts(int Count, IReadOnlyDictionary<string, decimal> ByCurrency);

/// <summary>メンバーの数</summary>
public sealed record MembershipCounts(int Join, int Milestone, int Gift, int GiftReceived, int GiftsTotal);

/// <summary>YouTube が出している数。読めていない物は null</summary>
public sealed record YoutubeCounts(ReadValue? Viewers, ReadValue? Likes);

/// <summary>読んだ値と読んだ時刻</summary>
public sealed record ReadValue(long Value, DateTimeOffset ReadAt);

/// <summary>固定メッセージ。軽い形では Text が null</summary>
public sealed record Pinned(string? Text);

/// <summary>アンケート。軽い形では Question と選択肢の Text が null</summary>
public sealed record Poll(string? Question, IReadOnlyList<PollChoice> Choices, int? Votes, bool Ended);

/// <summary>アンケートの選択肢。Percent は YouTube が見せているときだけ</summary>
public sealed record PollChoice(string? Text, double? Percent);

// ---- 頼みの返事 ----

/// <summary><c>subscribed</c> の返事。Resume は resumeFrom を送ったときだけ（ok・gap）</summary>
public sealed record SubscribeReply(string? Resume);

/// <summary><c>history</c> の返事（仕様書 §9）。Messages は1ページの中で古い順。Next を次の before に入れる</summary>
public sealed record HistoryPage(StreamRef Stream, IReadOnlyList<ChatMessageData> Messages, string? Next, string Source, DateTimeOffset? CountedFrom);

// ---- 値の名前（仕様書の一覧。v1 の中で増えることがある） ----

/// <summary>イベントの種類の名前（仕様書 §5）</summary>
public static class EventTypes
{
    public const string Properties = "properties";
    public const string StreamsChanged = "streams.changed";
    public const string FocusChanged = "focus.changed";
    public const string LanesChanged = "lanes.changed";
    public const string InfoChanged = "info.changed";
    public const string CountersChanged = "counters.changed";
    public const string YoutubeChanged = "youtube.changed";
    public const string PinnedChanged = "pinned.changed";
    public const string PollChanged = "poll.changed";
    public const string StreamStarted = "stream.started";
    public const string StreamEnded = "stream.ended";
    public const string Test = "test";
    public const string ChatMessage = "chat.message";
    public const string ChatDeleted = "chat.deleted";
    public const string ChatEffect = "chat.effect";
    public const string ShareArrived = "share.arrived";
}

/// <summary>発言の kind（仕様書 §5-3）</summary>
public static class MessageKinds
{
    public const string Normal = "normal";
    public const string Superchat = "superchat";
    public const string Sticker = "sticker";
    public const string Membership = "membership";
}

/// <summary>購読の marks に入れる名前（仕様書 §6）</summary>
public static class MarkNames
{
    public const string FirstComment = "firstComment";
    public const string ChannelFirst = "channelFirst";
    public const string ChannelReturning = "channelReturning";
    public const string Renamed = "renamed";
    public const string Own = "own";
}

/// <summary>鍵の見せる範囲（仕様書 §2）</summary>
public static class Scopes
{
    public const string Counts = "counts";
    public const string Text = "text";
}

/// <summary>JSON の読み書きの設定（camelCase・知らない欄は読み飛ばす・書くときは null の欄を省く）</summary>
public static class PyokominJson
{
    /// <summary>この見本の JSON の設定（全部の読み書きで同じ物を使う）</summary>
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        // 日本語を \uXXXX にせずそのまま書く（やり取りの記録を読めるように）。HTML に入れる物ではない
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All),
    };
}
