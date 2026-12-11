using System.Text;
using Pyokomin.Client;

namespace Pyokomin.Speech;

/// <summary>
/// 読む物の絞り（解説 docs/speech.md）。読み上げの決まり（使う側）に置き、きっかけの部品には入れない。
/// 見る順: 種類 → 読まない人 → 読まない言葉 → 同じ人の同じ文の続け投稿（普通の発言だけ）。
/// 読まない人と読まない言葉は、どの種類にもかける（スパチャでも読まない）。
/// 効果音で同じことをしたいときは、このクラスを写して、SoundTriggers の Fired の前で呼べばよい（docs/speech.md）
/// </summary>
public sealed class SpeechFilter(TimeProvider? time = null)
{
    /// <summary>続け投稿の覚えの上限（多くても 500 人）</summary>
    public const int MaxRemembered = 500;

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<string, (string Text, DateTimeOffset At)> _last = [];

    /// <summary>絞りで読まなかった数（始めてから）</summary>
    public int Skipped { get; private set; }

    /// <summary>覚えている人の数（試験用）</summary>
    public int Remembered => _last.Count;

    /// <summary>読んでよいか。読まないなら <see cref="Skipped"/> を1つ増やして false</summary>
    public bool Allows(ChatMessageData data, SpeechSettings settings)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(settings);
        if (Check(data, settings)) return true;
        Skipped++;
        return false;
    }

    private bool Check(ChatMessageData data, SpeechSettings settings)
    {
        var m = data.Message;
        if (!KindAllowed(m, settings.Kinds)) return false;

        // 読まない人（@ハンドル）: どの種類にもかける
        if (m.Author.Handle is { Length: > 0 } handle && settings.MutedHandles.Count > 0)
        {
            var h = HandleKey(handle);
            if (settings.MutedHandles.Any(x => HandleKey(x) == h && h.Length > 0)) return false;
        }

        // 読まない言葉: 本文の部品の文字（文字・リンクの文字・絵文字の名前）をつないだ物で見る（どの種類にもかける）
        var text = TextOf(m.Segments);
        if (settings.MutedWords.Count > 0)
        {
            var body = Normalize(text);
            foreach (var w in settings.MutedWords)
            {
                var word = Normalize(w.Trim());
                if (word.Length > 0 && body.Contains(word, StringComparison.Ordinal)) return false;
            }
        }

        // 同じ人の同じ文の続け投稿: 普通の発言だけ。人は author.channelId（無ければ handle）で見る
        if (settings.RepeatSeconds > 0 && m.Kind == MessageKinds.Normal && (m.Author.ChannelId ?? m.Author.Handle) is { Length: > 0 } who)
        {
            var now = _time.GetUtcNow();
            var window = TimeSpan.FromSeconds(settings.RepeatSeconds);
            Forget(now, window);
            var key = Normalize(text);
            if (_last.TryGetValue(who, out var last) && last.Text == key && now - last.At < window) return false;
            _last[who] = (key, now);
            if (_last.Count > MaxRemembered)
            {
                // 多すぎたら、いちばん古い物から捨てる
                foreach (var old in _last.OrderBy(kv => kv.Value.At).Take(_last.Count - MaxRemembered).Select(kv => kv.Key).ToList()) _last.Remove(old);
            }
        }
        return true;
    }

    /// <summary>期限を過ぎた覚えを捨てる</summary>
    private void Forget(DateTimeOffset now, TimeSpan window)
    {
        foreach (var key in _last.Where(kv => now - kv.Value.At >= window).Select(kv => kv.Key).ToList()) _last.Remove(key);
    }

    private static bool KindAllowed(ChatMessage m, SpeechKinds k) => m.Kind switch
    {
        MessageKinds.Superchat => k.Superchat,
        MessageKinds.Sticker => k.Sticker,
        MessageKinds.Membership => m.Membership?.Type switch
        {
            "join" => k.Join,
            "milestone" => k.Milestone,
            "gift" => k.Gift,
            _ => true, // giftReceived などは文の型の側で読まない（絞りの数には入れない）
        },
        _ => k.Normal,
    };

    /// <summary>本文の部品の文字をつなぐ（文字・リンクの文字・絵文字の名前）</summary>
    internal static string TextOf(IReadOnlyList<Segment>? segments)
    {
        if (segments is null) return "";
        var sb = new StringBuilder();
        foreach (var s in segments)
        {
            switch (s.Type)
            {
                case "text":
                case "link":
                    sb.Append(s.Text);
                    break;
                case "emoji":
                    sb.Append(s.Name);
                    break;
            }
        }
        return sb.ToString();
    }

    /// <summary>大文字小文字と全角半角をそろえる（NFKC にして小文字）</summary>
    internal static string Normalize(string text) => text.Normalize(NormalizationForm.FormKC).ToLowerInvariant();

    private static string HandleKey(string handle)
    {
        var h = handle.Trim();
        if (h.StartsWith('@') || h.StartsWith('＠')) h = h[1..];
        return Normalize(h);
    }
}
