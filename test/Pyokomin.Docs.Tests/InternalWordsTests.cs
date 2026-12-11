using System.Text.RegularExpressions;

namespace Pyokomin.Docs.Tests;

/// <summary>
/// 公開する見本に、作るときの内側の言葉を残さない網。コード・解説・台本・プロジェクトのファイルに、
/// 公開していない設計書の名前・作業の番号・作った人の名前・前の作りの名前・手元の道が無いこと。
/// 探す言葉はこのファイル自身に引っかからないよう、組み立てて作る
/// </summary>
public sealed partial class DocsTests
{
    /// <summary>少なくともこれだけのファイルは見るはず（下回ったら、拾い方が壊れている）</summary>
    private const int MinFiles = 60;

    private static readonly string[] Extensions = [".cs", ".md", ".ps1", ".csproj", ".slnx"];

    /// <summary>見ない場所（組んだ物・試験の結果・道具の置き場）</summary>
    private static readonly string[] SkipDirs = ["bin", "obj", ".git", ".vs", "dist", "TestResults"];

    private static readonly Regex InternalWords = new(string.Join("|",
        Regex.Escape("de" + "sign-"),
        "指" + "示[0-9]",
        "奈" + "美",
        "正" + "美",
        "由" + "真",
        "山" + "崎",
        "Flut" + "ter",
        Regex.Escape("D" + ":\\"),
        Regex.Escape("C" + ":\\Users")), RegexOptions.CultureInvariant);

    [TestMethod]
    public void 公開する見本に内側の言葉が無い()
    {
        var hits = new List<string>();
        var files = 0;
        foreach (var file in SampleFiles())
        {
            files++;
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (InternalWords.IsMatch(lines[i])) hits.Add($"{Path.GetRelativePath(Root, file)}:{i + 1}: {lines[i].Trim()}");
            }
        }
        Assert.IsGreaterThanOrEqualTo(MinFiles, files, $"見たファイルが少なすぎる（{files}）");
        Assert.IsEmpty(hits, "内側の言葉が残っている:" + Environment.NewLine + string.Join(Environment.NewLine, hits));
    }

    [TestMethod]
    public void 内側の言葉の網は組み立てた言葉を拾う()
    {
        Assert.IsTrue(InternalWords.IsMatch("（" + "de" + "sign-csharp-samples §5）"));
        Assert.IsTrue(InternalWords.IsMatch("指" + "示858"));
        Assert.IsTrue(InternalWords.IsMatch("前の Flut" + "ter の形"));
        Assert.IsTrue(InternalWords.IsMatch("D" + ":\\source"));
        Assert.IsFalse(InternalWords.IsMatch("仕様書 §7-2 のとおり"), "仕様書の節は残す");
        Assert.IsFalse(InternalWords.IsMatch("%APPDATA%\\Pyokomin.Samples"), "環境の変数の形の道はよい");
    }

    private static IEnumerable<string> SampleFiles()
    {
        var stack = new Stack<string>();
        stack.Push(Root);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            foreach (var sub in Directory.GetDirectories(dir))
            {
                if (!SkipDirs.Contains(Path.GetFileName(sub))) stack.Push(sub);
            }
            foreach (var file in Directory.GetFiles(dir))
            {
                if (Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) yield return file;
            }
        }
    }
}
