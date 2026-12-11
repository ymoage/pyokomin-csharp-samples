using System.Reflection;
using System.Text.RegularExpressions;

namespace Pyokomin.Docs.Tests;

/// <summary>
/// 解説（docs/*.md）の `…` の中を見る網。コードの名前を変えて解説を直し忘れたら落ちる。
/// <list type="bullet">
/// <item>ファイルの道（src/・test/・tools/・docs/ で始まる物）: その場所にあるか</item>
/// <item>型名らしい物（大文字で始まる名前・型名.メンバー）: この見本の型か .NET の型に、本当にあるか</item>
/// </list>
/// 見た数も数え、少なすぎたら落ちる（網が空振りしていないか）。コードの囲み（```）の中は見ない
/// </summary>
[TestClass]
public sealed partial class DocsTests
{
    /// <summary>1つの解説で、少なくともこれだけは見るはず（下回ったら、拾い方が壊れている）</summary>
    private const int MinPerFile = 3;

    /// <summary>全部で少なくともこれだけは見るはず</summary>
    private const int MinTypes = 80;

    private const int MinPaths = 20;

    private static readonly string Root = FindRoot();

    private static readonly Lazy<ILookup<string, Type>> Types = new(BuildTypeIndex);

    [TestMethod]
    public void 解説の中の型名と関数名とファイルの道は本当にある()
    {
        var files = Directory.GetFiles(Path.Combine(Root, "docs"), "*.md");
        Assert.IsGreaterThanOrEqualTo(7, files.Length, "解説のファイルが見つからない");
        var missing = new List<string>();
        int types = 0, paths = 0;
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            var seen = 0;
            foreach (var token in InlineCode(File.ReadAllText(file)))
            {
                switch (Classify(token))
                {
                    case Kind.Path:
                        paths++;
                        seen++;
                        if (!File.Exists(Path.Combine(Root, token)) && !Directory.Exists(Path.Combine(Root, token))) missing.Add($"{name}: 道 {token}");
                        break;
                    case Kind.Type:
                        types++;
                        seen++;
                        if (!TypeExists(token)) missing.Add($"{name}: 型 {token}");
                        break;
                }
            }
            Assert.IsGreaterThanOrEqualTo(MinPerFile, seen, $"{name} で見た数が少なすぎる（{seen}）");
        }
        Assert.IsEmpty(missing, "解説にあるのにコードに無い:" + Environment.NewLine + string.Join(Environment.NewLine, missing));
        Assert.IsGreaterThanOrEqualTo(MinTypes, types, $"型名を見た数が少なすぎる（{types}）");
        Assert.IsGreaterThanOrEqualTo(MinPaths, paths, $"道を見た数が少なすぎる（{paths}）");
    }

    [TestMethod]
    public void イベントとプロパティの一覧に仕様書の全部のイベントの種類がある()
    {
        var text = File.ReadAllText(Path.Combine(Root, "docs", "events-and-properties.md"));
        var types = typeof(Pyokomin.Client.EventTypes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral)
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();
        Assert.IsGreaterThanOrEqualTo(16, types.Count, "EventTypes を読めていない");
        var missing = types.Where(t => !text.Contains($"| `{t}` |", StringComparison.Ordinal)).ToList();
        Assert.IsEmpty(missing, "一覧の表に無い種類: " + string.Join("・", missing));
        StringAssert.Contains(text, "(triggers.md)", "きっかけの解説へ案内する");
    }

    [TestMethod]
    public void 網は無い名前と無い道を落とす()
    {
        Assert.AreEqual(Kind.Type, Classify("PyokominClient.Connect"));
        Assert.IsTrue(TypeExists("PyokominClient.Connect"));
        Assert.IsTrue(TypeExists("TrayApp.Run"), "型を引数に取る型も、名前で引ける");
        Assert.IsTrue(TypeExists("ClientWebSocket"), ".NET の型も引ける");
        Assert.IsTrue(TypeExists("SpeechSynthesizer.SynthesizeTextToStreamAsync"), "Windows の型も引ける");
        Assert.IsFalse(TypeExists("PyokominClient.ConnectNow"), "無いメンバー");
        Assert.IsFalse(TypeExists("PyokominClien"), "無い型");
        Assert.AreEqual(Kind.Path, Classify("src/Pyokomin.Client/NoSuchFile.cs"));
        Assert.IsFalse(File.Exists(Path.Combine(Root, "src/Pyokomin.Client/NoSuchFile.cs")));
        Assert.AreEqual(Kind.Skip, Classify("chat.message"), "仕様書の種類の名前は見ない");
        Assert.AreEqual(Kind.Skip, Classify("{名前}"));
        Assert.AreEqual(Kind.Skip, Classify("ws://127.0.0.1:18080/api/v1/events"));
        CollectionAssert.AreEqual(new[] { "A", "B" }, InlineCode("`A` と `B`\n```\n`C`\n```").ToArray(), "囲みの中は見ない");
    }

    internal enum Kind
    {
        Skip,
        Path,
        Type,
    }

    internal static Kind Classify(string token)
    {
        if (token.Contains("://", StringComparison.Ordinal)) return Kind.Skip;
        if (PathPattern().IsMatch(token)) return Kind.Path;
        if (TypePattern().IsMatch(token)) return Kind.Type;
        return Kind.Skip;
    }

    /// <summary>`…` の中を取り出す（``` の囲みの中は除く）</summary>
    internal static IEnumerable<string> InlineCode(string markdown)
    {
        var withoutBlocks = FencePattern().Replace(markdown, "");
        return InlinePattern().Matches(withoutBlocks).Select(m => m.Groups[1].Value);
    }

    /// <summary>型名・型名.メンバー が、この見本か .NET の型にあるか</summary>
    internal static bool TypeExists(string token)
    {
        var parts = token.Split('.').Select(p => GenericPattern().Replace(p, "")).ToArray();
        var candidates = Types.Value[parts[0]].ToList();
        if (candidates.Count == 0) return false;
        if (parts.Length == 1) return true;
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;
        return candidates.Any(t => HasMember(t, parts[1], all));
    }

    private static bool HasMember(Type type, string name, BindingFlags flags)
    {
        if (type.GetMember(name, flags).Length > 0) return true;
        // 型を足し合わせたインターフェイスのメンバー（FlattenHierarchy はインターフェイスをたどらない）
        return type.GetInterfaces().Any(i => i.GetMember(name, flags).Length > 0);
    }

    private static ILookup<string, Type> BuildTypeIndex()
    {
        Type[] anchors =
        [
            typeof(Pyokomin.Client.PyokominClient),
            typeof(Pyokomin.Tray.TrayApp<>),
            typeof(Pyokomin.Triggers.TriggerEngine<>),
            typeof(Pyokomin.Sounds.SoundTriggers),
            typeof(Pyokomin.Speech.SpeechTriggers),
            typeof(FakeServer.FakeServer),
            typeof(object),
            typeof(Uri),
            typeof(System.Net.WebSockets.ClientWebSocket),
            typeof(System.Net.Http.HttpClient),
            typeof(System.Security.Cryptography.HMACSHA256),
            typeof(System.Text.Json.Nodes.JsonObject),
            typeof(System.Windows.Forms.UserControl),
            typeof(Windows.Media.Playback.MediaPlayer),
            typeof(Windows.Media.SpeechSynthesis.SpeechSynthesizer),
        ];
        return anchors.Select(t => t.Assembly).Distinct().SelectMany(SafeTypes)
            .ToLookup(t => GenericArity().Replace(t.Name, ""), StringComparer.Ordinal);
    }

    private static IEnumerable<Type> SafeTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            return e.Types.OfType<Type>();
        }
    }

    /// <summary>リポジトリのフォルダ。組んだ物の置き場所から上へ探し、無ければこの試験のソースの置き場所から上へ探す（別のフォルダへ組んだときのため）</summary>
    private static string FindRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(SourceFile()) ?? "" })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "PyokominSamples.slnx"))) return dir.FullName;
            }
        }
        throw new InvalidOperationException("リポジトリのフォルダが見つからない");
    }

    private static string SourceFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

    [GeneratedRegex(@"^(src|test|tools|docs)/[A-Za-z0-9_./\-]+$")]
    private static partial Regex PathPattern();

    // 大文字で始まる名前（型名を引数に取る <…> も可）を、点でつないだ物
    [GeneratedRegex(@"^[A-Z][A-Za-z0-9]*(<[A-Za-z, ]+>)?(\.[A-Z][A-Za-z0-9]*(<[A-Za-z, ]+>)?)*$")]
    private static partial Regex TypePattern();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex GenericPattern();

    [GeneratedRegex(@"`\d+$")]
    private static partial Regex GenericArity();

    [GeneratedRegex(@"```.*?```", RegexOptions.Singleline)]
    private static partial Regex FencePattern();

    [GeneratedRegex(@"`([^`\n]+)`")]
    private static partial Regex InlinePattern();
}
