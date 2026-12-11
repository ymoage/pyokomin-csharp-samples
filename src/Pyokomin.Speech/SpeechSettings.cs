using System.Text.Json.Serialization;

namespace Pyokomin.Speech;

/// <summary>読み上げ先（解説 docs/speech.md）</summary>
[JsonConverter(typeof(JsonStringEnumConverter<EngineKind>))]
public enum EngineKind
{
    /// <summary>VOICEVOX と同じ口のエンジン（AivisSpeech なども）</summary>
    Voicevox,

    /// <summary>COEIROINK（v2 の口・実物では確かめていない）</summary>
    Coeiroink,

    /// <summary>棒読みちゃん（HTTP 連携の口・実物では確かめていない）。鳴らすのは棒読みちゃん</summary>
    Bouyomi,

    /// <summary>Windows の声</summary>
    Windows,
}

/// <summary>
/// 選んだ声（§4-2）。VOICEVOX と COEIROINK は話者の UUID とスタイルの名前で覚える（エンジンの版で番号が変わっても戻せるように）。
/// 棒読みちゃんは声の番号、Windows の声は声の Id を <see cref="Id"/> に入れる
/// </summary>
public sealed record VoiceRef
{
    public EngineKind Engine { get; init; } = EngineKind.Windows;

    public string? SpeakerUuid { get; init; }

    public string? StyleName { get; init; }

    public string? Id { get; init; }
}

/// <summary>
/// レーンごとの読み上げ（§4-3）。メインのレーンは <see cref="Main"/>、ほかのレーンは名前で覚える
/// （レーンの ID はチャンネルごとに別なので、ID で覚えると別のチャンネルの配信で何も読まなくなる）
/// </summary>
public sealed record LaneVoice
{
    /// <summary>メインのレーンの設定か</summary>
    public bool Main { get; init; }

    /// <summary>レーンの名前（<see cref="Main"/> でないとき）</summary>
    public string? LaneName { get; init; }

    /// <summary>このレーンの発言を読むか</summary>
    public bool Read { get; init; }

    public VoiceRef Voice { get; init; } = new();

    /// <summary>速さ（1 がふつう・0.5〜2）</summary>
    public double Speed { get; init; } = 1;

    /// <summary>音量（0〜100）</summary>
    public int Volume { get; init; } = 100;
}

/// <summary>種類ごとの文の型（§4-3）。差し込みは {名前}・{本文}・{金額}・{月数}・{ギフトの数}</summary>
public sealed record SpeechTemplates
{
    public string Normal { get; init; } = "{名前}さん、{本文}";

    public string Superchat { get; init; } = "{名前}さんから{金額}のスーパーチャット。{本文}";

    public string Sticker { get; init; } = "{名前}さんから{金額}のステッカー";

    public string Join { get; init; } = "{名前}さんがメンバーになりました";

    public string Milestone { get; init; } = "{名前}さん、メンバー{月数}か月。{本文}";

    public string Gift { get; init; } = "{名前}さんが{ギフトの数}人にメンバーシップを贈りました";

    /// <summary>「名前を読まない」ときの既定の組（名前の無い型・§4-4 の3）</summary>
    public static SpeechTemplates NoNameDefaults => new()
    {
        Normal = "{本文}",
        Superchat = "{金額}のスーパーチャット。{本文}",
        Sticker = "{金額}のステッカー",
        Join = "新しいメンバーです",
        Milestone = "メンバー{月数}か月。{本文}",
        Gift = "メンバーシップが{ギフトの数}人に贈られました",
    };
}

/// <summary>名前の読み方（§4-4 の3）</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SpeechNameMode>))]
public enum SpeechNameMode
{
    /// <summary>@ハンドル（頭の @ を外す・既定）</summary>
    Handle,

    /// <summary>呼び名があれば呼び名、無ければ @ハンドル（呼び名は、鍵で「呼び名を含める」を選んだときだけ届く）</summary>
    NicknameOrHandle,

    /// <summary>名前を読まない（名前の無い型の組 <see cref="SpeechSettings.NoNameTemplates"/> を使う）</summary>
    None,
}

/// <summary>種類ごとに読むか（§4-4 の2・既定はどれも読む）</summary>
public sealed record SpeechKinds
{
    public bool Normal { get; init; } = true;

    public bool Superchat { get; init; } = true;

    public bool Sticker { get; init; } = true;

    public bool Join { get; init; } = true;

    public bool Milestone { get; init; } = true;

    public bool Gift { get; init; } = true;
}

/// <summary>読み上げ先の番地</summary>
public sealed record EngineAddresses
{
    public string Voicevox { get; init; } = "http://127.0.0.1:50021";

    public string Coeiroink { get; init; } = "http://127.0.0.1:50032";

    public string Bouyomi { get; init; } = "http://127.0.0.1:50080";

    /// <summary>VOICEVOX と同じ口の番地の候補（設定の窓で選べる・名前を決め打ちしない）</summary>
    public static IReadOnlyList<string> VoicevoxCandidates { get; } = ["http://127.0.0.1:50021", "http://127.0.0.1:10101"];
}

/// <summary>読み上げのアプリの設定（settings.json の app の欄）</summary>
public sealed record SpeechSettings
{
    /// <summary>レーンごとの読み上げ。初めはメインのレーンだけ読む</summary>
    public IReadOnlyList<LaneVoice> Lanes { get; init; } = [new LaneVoice { Main = true, Read = true }];

    public SpeechTemplates Templates { get; init; } = new();

    /// <summary>名前の読み方（既定は @ハンドル）</summary>
    public SpeechNameMode NameMode { get; init; } = SpeechNameMode.Handle;

    /// <summary>「名前を読まない」ときに使う、名前の無い型の組</summary>
    public SpeechTemplates NoNameTemplates { get; init; } = SpeechTemplates.NoNameDefaults;

    public EngineAddresses Addresses { get; init; } = new();

    /// <summary>絵文字を名前で読むか（既定は読まない）</summary>
    public bool ReadEmoji { get; init; }

    /// <summary>リンクを「リンク」と読むか（既定は読む）</summary>
    public bool ReadLinks { get; init; } = true;

    /// <summary>この字数を超えたら切って「以下略」</summary>
    public int MaxLength { get; init; } = 80;

    /// <summary>
    /// 待ち行列の上限（読んでいる1つは数えない）。超えたら古い普通の発言から捨てて、追いつく（スパチャ・ステッカー・メンバーは捨てない）。
    /// 3 なのは、読み上げが遅れると、いまの画面とずれていくため（解説 docs/speech.md）
    /// </summary>
    public int QueueMax { get; init; } = 3;

    /// <summary>テストの配信のイベントでも読むか</summary>
    public bool PlayOnTestStream { get; init; } = true;

    /// <summary>
    /// Pyokomin の［テストを送る］（test イベント）を読むか。声はメインのレーンの行の声（メインを読まない設定でも）。
    /// 文の型は通さず、届いた文をそのまま読む（切る字数は効く）。利用者が押した物なので、追いつくときにも捨てない
    /// </summary>
    public bool ReadTestEvent { get; init; } = true;

    /// <summary>種類ごとに読むか（読む物の絞り・§4-4 の2）</summary>
    public SpeechKinds Kinds { get; init; } = new();

    /// <summary>読まない言葉（本文に含まれていたら、その発言を読まない・大文字小文字と全角半角を区別しない）</summary>
    public IReadOnlyList<string> MutedWords { get; init; } = [];

    /// <summary>読まない人（@ハンドル・頭の @ は有っても無くても同じ・大文字小文字を区別しない）</summary>
    public IReadOnlyList<string> MutedHandles { get; init; } = [];

    /// <summary>同じ人の同じ本文を、この秒数の間に2回目以降は読まない（普通の発言だけ・0 なら見ない）</summary>
    public int RepeatSeconds { get; init; } = 30;

    /// <summary>テストの配信が開いている間は、テストの配信だけで読むか（本物の配信と混ざって見比べられないため・解説 docs/triggers.md）</summary>
    public bool TestStreamOnlyWhileOpen { get; init; } = true;
}
