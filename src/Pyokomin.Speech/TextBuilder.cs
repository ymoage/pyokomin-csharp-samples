using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Pyokomin.Client;

namespace Pyokomin.Speech;

/// <summary>
/// 発言から読む文を組み立てる（解説 docs/speech.md）。ここで作るのは文字だけで、読み上げ先には文字として渡す
/// </summary>
/// <remarks>
/// 名前の読み方は設定で選ぶ（<see cref="SpeechNameMode"/>・§4-4 の3）。「@ハンドル」は頭の @ を外して読む。
/// 「呼び名があれば呼び名」は <c>marks.nickname</c> を読む。呼び名は、Pyokomin の設定の「連携」で
/// 鍵に「呼び名を含める」を選んだときだけ届く（選んでいなければ、いつも null で、@ハンドルで読む）。
/// 「名前を読まない」は、名前の無い型の組（<see cref="SpeechSettings.NoNameTemplates"/>）を使う
/// </remarks>
public static partial class TextBuilder
{
    [GeneratedRegex(@"\{(名前|本文|金額|月数|ギフトの数)\}")]
    private static partial Regex Placeholder();

    /// <summary>handle が無いときの名前</summary>
    public const string Someone = "だれか";

    /// <summary>切ったときに足す言葉</summary>
    public const string Omitted = "以下略";

    /// <summary>読む文を作る。読まない発言（giftReceived・型が空）なら null</summary>
    public static string? Build(ChatMessageData data, SpeechSettings settings)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(settings);
        var m = data.Message;
        var t = settings.NameMode == SpeechNameMode.None ? settings.NoNameTemplates : settings.Templates;
        var template = m.Kind switch
        {
            MessageKinds.Superchat => t.Superchat,
            MessageKinds.Sticker => t.Sticker,
            MessageKinds.Membership => m.Membership?.Type switch
            {
                "join" => t.Join,
                "milestone" => t.Milestone,
                "gift" => t.Gift,
                _ => null, // giftReceived（もらった側の行）と知らない種類は読まない
            },
            _ => t.Normal,
        };
        if (string.IsNullOrWhiteSpace(template)) return null;

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["名前"] = settings.NameMode == SpeechNameMode.None ? "" : NameOf(data, settings.NameMode),
            ["本文"] = BodyOf(m.Segments, settings),
            ["金額"] = m.Superchat?.Amount ?? m.Sticker?.Amount ?? "",
            ["月数"] = m.Membership?.Months?.ToString(CultureInfo.InvariantCulture) ?? "",
            ["ギフトの数"] = m.Membership?.GiftCount?.ToString(CultureInfo.InvariantCulture) ?? "",
        };
        // 型の差し込みを1回で置き換える（順に置き換えると、本文や名前に書かれた「{金額}」まで置き換わるため）
        var text = Placeholder().Replace(template, match => values[match.Groups[1].Value]).Trim();
        // 本文が空のとき「。」などの区切りが残るので、後ろの区切りは外す
        text = text.TrimEnd('。', '、', ' ', '　');
        if (text.Length == 0) return null;
        return Cut(text, settings.MaxLength);
    }

    /// <summary>読む名前（読み方を選んで）。呼び名を選んでいて呼び名が届いていれば呼び名、ほかは @ハンドル</summary>
    public static string NameOf(ChatMessageData data, SpeechNameMode mode)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (mode == SpeechNameMode.NicknameOrHandle && data.Marks.Nickname?.Trim() is { Length: > 0 } nickname) return nickname;
        return NameOf(data);
    }

    /// <summary>読む名前: handle の頭の @ を外した物（無ければ「だれか」）</summary>
    public static string NameOf(ChatMessageData data)
    {
        var handle = data.Message.Author.Handle;
        if (string.IsNullOrWhiteSpace(handle)) return Someone;
        var name = handle.StartsWith('@') ? handle[1..] : handle;
        return name.Length == 0 ? Someone : name;
    }

    /// <summary>本文: 文字はそのまま・絵文字は名前（飾りの : を外す）か読まない・リンクは「リンク」か読まない。知らない部品は読まない</summary>
    public static string BodyOf(IReadOnlyList<Segment>? segments, SpeechSettings settings)
    {
        if (segments is null) return "";
        var sb = new StringBuilder();
        foreach (var s in segments)
        {
            switch (s.Type)
            {
                case "text":
                    sb.Append(s.Text);
                    break;
                case "emoji" when settings.ReadEmoji && s.Name is { Length: > 0 } name:
                    sb.Append(name.Trim(':'));
                    break;
                case "link" when settings.ReadLinks:
                    sb.Append(" リンク ");
                    break;
            }
        }
        return sb.ToString().Trim();
    }

    /// <summary>字数を超えたら切って「以下略」を足す（0 以下なら切らない）。サロゲートの組は割らない</summary>
    public static string Cut(string text, int max)
    {
        if (max <= 0) return text;
        var info = new StringInfo(text);
        if (info.LengthInTextElements <= max) return text;
        return info.SubstringByTextElements(0, max) + "、" + Omitted;
    }
}
