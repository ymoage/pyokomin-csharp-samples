using System.Text;

namespace Pyokomin.Docs.Tests;

/// <summary>
/// 見本の画面に出す文（src の文字列）の網（解説 docs/speech.md の「レーンの覚え方」）。
/// Pyokomin の画面では全部の発言が入るレーンを「すべて」と呼ぶので、見本の画面でも「メイン」と書かない。
/// コメントと識別子（MainLane・LaneVoice.Main など仕様書の main に合わせた名前）は見ない
/// </summary>
public sealed partial class DocsTests
{
    /// <summary>src の文字列を、少なくともこれだけは見るはず（下回ったら、拾い方が壊れている）</summary>
    private const int MinLiterals = 300;

    [TestMethod]
    public void 見本の画面の文にメインと書かない()
    {
        var hits = new List<string>();
        var literals = 0;
        foreach (var file in Directory.GetFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            var parts = file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (parts.Contains("bin") || parts.Contains("obj")) continue;
            foreach (var text in StringLiterals(File.ReadAllText(file)))
            {
                literals++;
                if (text.Contains("メイン", StringComparison.Ordinal)) hits.Add($"{Path.GetFileName(file)}: {text}");
            }
        }
        Assert.IsGreaterThanOrEqualTo(MinLiterals, literals, $"文字列を見た数が少なすぎる（{literals}）");
        Assert.IsEmpty(hits, "画面の文に「メイン」がある（「すべて」のレーンと書く）:" + Environment.NewLine + string.Join(Environment.NewLine, hits));
    }

    [TestMethod]
    public void 文の網は文字列の中だけ見て_コメントと識別子は見ない()
    {
        CollectionAssert.AreEqual(new[] { "a//b", "メイン" }, StringLiterals("f(\"a//b\", \"メイン\"); // \"コメント\"").ToArray(), "行の終わりのコメントは見ない・文字列の中の // はコメントではない");
        Assert.IsEmpty(StringLiterals("/// <summary>メインのレーン</summary>\nvar MainLane = 1; /* \"メイン\" */"), "コメントと識別子は見ない");
        Assert.IsTrue(StringLiterals("$\"  ・{lane.Name}{(lane.Main ? \"（メイン）\" : \"\")}: 件\"").Any(t => t.Contains("メイン", StringComparison.Ordinal)), "補間の穴の中の文字列も見る");
        Assert.IsTrue(StringLiterals("x = '\"'; y = \"メイン\";").Contains("メイン"), "文字の '\"' を文字列の頭と取り違えない");
        CollectionAssert.AreEqual(new[] { "a\\", "メイン" }, StringLiterals("x = @\"a\\\"; y = \"メイン\";").ToArray(), "@\"…\" の中の \\ は逃がしではない");
        CollectionAssert.AreEqual(new[] { "b\"c", "メイン" }, StringLiterals("x = @\"b\"\"c\"; y = \"メイン\";").ToArray(), "@\"…\" の中の \"\" は引用符");
        Assert.IsTrue(StringLiterals("x = \"a\\\"b\"; y = \"メイン\";").Contains("メイン"), "\"…\" の中の \\\" は引用符");
    }

    /// <summary>C# の文字列の中身を全部取り出す（コメント・文字の '…' は飛ばす・補間の穴の中の文字列も取る）</summary>
    internal static List<string> StringLiterals(string code)
    {
        var found = new List<string>();
        var i = 0;
        ScanCode(code, ref i, found, stopAtBrace: false);
        return found;
    }

    private static bool At(string s, int i, char c) => i < s.Length && s[i] == c;

    /// <summary>コードを読み、文字列を found へ足す。stopAtBrace なら、対応する } で止まる（補間の穴）</summary>
    private static void ScanCode(string s, ref int i, List<string> found, bool stopAtBrace)
    {
        var depth = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '/' && At(s, i + 1, '/'))
            {
                while (i < s.Length && s[i] != '\n') i++;
                continue;
            }
            if (c == '/' && At(s, i + 1, '*'))
            {
                var end = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? s.Length : end + 2;
                continue;
            }
            if (c == '\'')
            {
                i++;
                if (At(s, i, '\\')) i++;
                i++;
                while (i < s.Length && s[i] != '\'') i++;
                i++;
                continue;
            }
            if (c == '{')
            {
                depth++;
                i++;
                continue;
            }
            if (c == '}')
            {
                i++;
                if (stopAtBrace && depth == 0) return;
                depth--;
                continue;
            }
            var j = i;
            var interpolated = false;
            var verbatim = false;
            while (j < s.Length && (s[j] == '$' || s[j] == '@'))
            {
                if (s[j] == '$') interpolated = true;
                else verbatim = true;
                j++;
            }
            if (At(s, j, '"'))
            {
                i = j;
                found.Add(ReadString(s, ref i, interpolated, verbatim, found));
                continue;
            }
            i++;
        }
    }

    /// <summary>" から読み、閉じる " の次へ進める。中身（補間の穴は穴のまま）を返す</summary>
    private static string ReadString(string s, ref int i, bool interpolated, bool verbatim, List<string> found)
    {
        var quotes = 0;
        while (At(s, i + quotes, '"')) quotes++;
        if (quotes == 2)
        {
            i += 2;
            return "";
        }
        if (quotes >= 3)
        {
            // 生の文字列（"""…"""）: 同じ数の " まで
            var close = new string('"', quotes);
            var start = i + quotes;
            var end = s.IndexOf(close, start, StringComparison.Ordinal);
            i = end < 0 ? s.Length : end + quotes;
            return end < 0 ? s[start..] : s[start..end];
        }
        i++;
        var sb = new StringBuilder();
        while (i < s.Length)
        {
            var c = s[i];
            if (verbatim && c == '"')
            {
                if (At(s, i + 1, '"'))
                {
                    sb.Append('"');
                    i += 2;
                    continue;
                }
                i++;
                return sb.ToString();
            }
            if (!verbatim && c == '\\')
            {
                sb.Append(c);
                if (i + 1 < s.Length) sb.Append(s[i + 1]);
                i += 2;
                continue;
            }
            if (!verbatim && c == '"')
            {
                i++;
                return sb.ToString();
            }
            if (interpolated && c == '{')
            {
                if (At(s, i + 1, '{'))
                {
                    sb.Append("{{");
                    i += 2;
                    continue;
                }
                // 穴: 中のコードの文字列も拾い、穴は印だけ残す
                i++;
                ScanCode(s, ref i, found, stopAtBrace: true);
                sb.Append("{…}");
                continue;
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }
}
