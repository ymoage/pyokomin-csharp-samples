namespace Pyokomin.Speech;

/// <summary>
/// 追いつくために捨てた数の記録を、1分に1回までにする（解説 docs/speech.md）。
/// 捨てるのは混んでいるときに続けて起きるので、1件ごとに書くと記録が埋まる。書くのは数だけ（文・名前は書かない）
/// </summary>
/// <param name="time">時計（試験で差し替える）</param>
/// <param name="what">記録の行の頭（既定は「読み切れずに捨てた」）</param>
public sealed class DropLog(TimeProvider? time = null, string what = "読み切れずに捨てた")
{
    /// <summary>記録の間</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private DateTimeOffset? _last;

    /// <summary>捨てた数（合わせて）が変わった。書いてよければ記録の1行を返す（前の行から1分たっていなければ null）</summary>
    public string? Note(int total)
    {
        var now = _time.GetUtcNow();
        if (_last is { } last && now - last < Interval) return null;
        _last = now;
        return $"{what}（合わせて {total} 件）";
    }
}
