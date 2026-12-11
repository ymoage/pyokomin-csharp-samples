namespace Pyokomin.Tray;

/// <summary>
/// レーンを選ぶ欄の選び肢（レーンは手で打たず一覧から選ぶ・解説 docs/speech.md と docs/sounds.md）。
/// 一覧の名前は写しの <c>PropertiesStore.LaneNames</c> から作る。ここは、いま選んでいる値を消さないための足し方だけ
/// </summary>
public static class LaneChoices
{
    /// <summary>
    /// 一覧の名前に、いま選んでいる名前（一覧に無ければ先頭に）を足した物。
    /// 保存した名前がいまの配信に無くても、その名前を選べるまま残す（窓には「いまの配信にはありません」の印）
    /// </summary>
    public static IReadOnlyList<string> With(IReadOnlyList<string> names, string? current)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (string.IsNullOrEmpty(current) || names.Contains(current)) return names;
        return [current, .. names];
    }
}
