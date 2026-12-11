using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Pyokomin.Tray;

/// <summary>
/// 記録（解説 docs/tray.md）。<c>logs\&lt;日付&gt;.log</c> に1行ずつ足し、7 日より古いファイルは消す。
/// </summary>
/// <remarks>
/// 書いてよいのは様子・種類・数だけ。鍵・本文・名前・ID は書かない（呼ぶ側の決まり）。
/// 念のため、鍵の形の文字列は書く前に伏せる。例外は型の名前だけを書く（例外の文には中身が入りうるため）
/// </remarks>
public sealed partial class AppLog
{
    /// <summary>記録を残す日数</summary>
    public const int KeepDays = 7;

    private readonly string _folder;
    private readonly Func<DateTimeOffset> _now;
    private readonly Lock _gate = new();
    private string? _cleanedFor;

    /// <param name="folder">記録のフォルダ（<see cref="AppPaths.LogFolder"/>）</param>
    /// <param name="now">いまの時刻（試験で替える）</param>
    public AppLog(string folder, Func<DateTimeOffset>? now = null)
    {
        _folder = folder;
        _now = now ?? (() => DateTimeOffset.Now);
    }

    /// <summary>様子を1行書く</summary>
    public void Info(string what) => Write("情報", what);

    /// <summary>気にしておく事を1行書く</summary>
    public void Warn(string what) => Write("注意", what);

    /// <summary>失敗を1行書く。例外は型の名前だけ（文は書かない）</summary>
    public void Error(string what, Exception? e = null) =>
        Write("失敗", e is null ? what : $"{what}（{e.GetType().Name}）");

    /// <summary>いま書いているファイル</summary>
    public string CurrentFile => Path.Combine(_folder, FileName(_now()));

    private void Write(string level, string what)
    {
        var now = _now();
        var line = $"{now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)} {level} {Mask(what)}{Environment.NewLine}";
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(_folder);
                File.AppendAllText(Path.Combine(_folder, FileName(now)), line, Encoding.UTF8);
                CleanOnceADay(now);
            }
            catch (IOException)
            {
                // 記録が書けなくてもアプリは止めない（記録の失敗は記録できない）
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>鍵の形（pyk1.〈ID〉.〈秘密〉）を伏せる</summary>
    internal static string Mask(string text) => KeyPattern().Replace(text, "pyk1.(伏せた)");

    [GeneratedRegex(@"pyk1\.[^\s.]*\.[A-Za-z0-9_\-=]+")]
    private static partial Regex KeyPattern();

    private static string FileName(DateTimeOffset day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log";

    /// <summary>日が替わって最初に書いたときに、残す日数より古いファイルを消す</summary>
    private void CleanOnceADay(DateTimeOffset now)
    {
        var today = FileName(now);
        if (_cleanedFor == today) return;
        _cleanedFor = today;
        var oldest = FileName(now.AddDays(-(KeepDays - 1)));
        foreach (var file in Directory.EnumerateFiles(_folder, "????-??-??.log"))
        {
            // 名前が日付なので、文字の順で比べられる
            if (string.CompareOrdinal(Path.GetFileName(file), oldest) < 0) File.Delete(file);
        }
    }
}
