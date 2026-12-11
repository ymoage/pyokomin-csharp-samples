using System.Globalization;
using System.Text;
using Pyokomin.Client;

namespace Pyokomin.Tray;

/// <summary>
/// 「Pyokomin の様子」の欄の文（解説 docs/events-and-properties.md）。プロパティの写しを、人が読める文にするだけ（仕様書 §7 の欄の読み方の見本）
/// </summary>
/// <remarks>題名・チャンネル名・固定メッセージ・アンケートは誰でも書ける文字。窓の中で文字として出すだけで、記録には書かない</remarks>
public static class PropertiesText
{
    /// <summary>写しを文にする（まだ無ければ「つないでいません」）</summary>
    public static string Format(Properties? p)
    {
        if (p is null) return "つないでいません。つなぐと、Pyokomin の様子（開いている配信・数・レーン など）がここに出ます。";
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"Pyokomin {p.Version.App}（仕様の版 {p.Version.SpecVersion}）");
        sb.AppendLine();
        sb.AppendLine("■ 開いている配信（streams・§7-1）");
        if (p.Streams.Count == 0) sb.AppendLine("  開いている配信はありません");
        foreach (var s in p.Streams)
        {
            var info = p.StreamState.TryGetValue(s.VideoId, out var st) ? st.Info : null;
            var marks = new List<string>();
            if (s.VideoId == p.Focus) marks.Add("焦点");
            marks.Add(KindText(info?.Kind));
            if (info?.Test == true) marks.Add("テストの配信");
            if (info?.Own == true) marks.Add("自分の配信");
            sb.AppendLine(CultureInfo.InvariantCulture, $"  ・{s.Title ?? info?.Title ?? s.VideoId}（{s.Channel?.Name ?? info?.Channel?.Name ?? "チャンネル不明"}）［{string.Join("・", marks)}］");
        }

        if (p.Focus is not { } focus || !p.StreamState.TryGetValue(focus, out var state))
        {
            sb.AppendLine();
            sb.AppendLine("（焦点の配信がありません）");
            return sb.ToString();
        }
        sb.AppendLine();
        sb.AppendLine("■ 焦点の配信の数（streamState・§7-2）");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  同時視聴者数: {Num(state.Youtube?.Viewers?.Value)}　高評価: {Num(state.Youtube?.Likes?.Value)}");
        if (state.Counters is { } c)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"  コメント数: {c.Comments.Total}　書いた人: {c.Commenters.Total}　初コメの人: {c.FirstCommenters}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"  スパチャ: {c.Superchats.Count} 件　ステッカー: {c.Stickers.Count} 件　メンバー加入: {c.Memberships.Join}");
        }
        else
        {
            sb.AppendLine("  Pyokomin が数えた数: まだ読めていません");
        }

        sb.AppendLine();
        sb.AppendLine("■ レーン（lanes・§7-1）と件数");
        var lanes = p.Lanes.TryGetValue(focus, out var l) ? l : [];
        if (lanes.Count == 0) sb.AppendLine("  レーンはありません");
        foreach (var lane in lanes)
        {
            var count = state.Counters?.Lanes.TryGetValue(lane.Id, out var n) == true ? n.ToString(CultureInfo.InvariantCulture) : "-";
            sb.AppendLine(CultureInfo.InvariantCulture, $"  ・{lane.Name}: {count} 件");
        }

        sb.AppendLine();
        sb.AppendLine("■ 固定メッセージ（pinned）");
        sb.AppendLine(state.Pinned is null ? "  ありません" : $"  {state.Pinned.Text ?? "（この鍵では文字が届きません）"}");
        sb.AppendLine();
        sb.AppendLine("■ アンケート（poll）");
        if (state.Poll is not { } poll)
        {
            sb.AppendLine("  ありません");
        }
        else
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"  {poll.Question ?? "（この鍵では文字が届きません）"}{(poll.Ended ? "（終わりました）" : "")}　票: {Num(poll.Votes)}");
            foreach (var choice in poll.Choices)
            {
                var percent = choice.Percent is { } x ? x.ToString("0.#", CultureInfo.InvariantCulture) + "%" : "-";
                sb.AppendLine(CultureInfo.InvariantCulture, $"  ・{choice.Text ?? "（文字なし）"}: {percent}");
            }
        }
        return sb.ToString();
    }

    private static string KindText(string? kind) => kind switch
    {
        "live" => "配信中",
        "upcoming" => "待機所",
        "ended" => "終わった",
        _ => "様子不明",
    };

    private static string Num(long? v) => v?.ToString("N0", CultureInfo.InvariantCulture) ?? "まだ読めていません";
}
