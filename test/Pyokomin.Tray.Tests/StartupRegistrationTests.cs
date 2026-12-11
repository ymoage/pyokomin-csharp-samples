using System.Security;

namespace Pyokomin.Tray.Tests;

/// <summary>登録を差し替える物（本物の Run には触らない）</summary>
internal sealed class FakeRegistry : IStartupRegistry
{
    public Dictionary<string, string> Values { get; } = [];

    /// <summary>書いたのに読み戻すと違う値になる（ほかの物が書き換えた など）</summary>
    public string? CorruptOnWrite { get; set; }

    /// <summary>読み書きで投げる例外</summary>
    public Exception? Throw { get; set; }

    public int Writes { get; private set; }

    public string? Read(string name)
    {
        if (Throw is not null) throw Throw;
        return Values.TryGetValue(name, out var v) ? v : null;
    }

    public void Write(string name, string value)
    {
        if (Throw is not null) throw Throw;
        Writes++;
        Values[name] = CorruptOnWrite ?? value;
    }

    public void Delete(string name)
    {
        if (Throw is not null) throw Throw;
        Values.Remove(name);
    }
}

[TestClass]
public sealed class StartupRegistrationTests
{
    private const string Exe = @"C:\Program Files\見本\Pyokomin.Speech.exe";

    [TestMethod]
    public void 入れると自分の名前の値を1つ_道を引用符で囲んで書く_同じなら書かない()
    {
        var reg = new FakeRegistry();
        var s = new StartupRegistration(reg, "Speech", Exe);
        Assert.AreEqual(StartupResult.Written, s.Apply(true));
        Assert.AreEqual("Pyokomin.Samples.Speech", s.ValueName);
        Assert.AreEqual("\"" + Exe + "\"", reg.Values["Pyokomin.Samples.Speech"], "空白のある道でも起動できるように囲む");
        Assert.HasCount(1, reg.Values);
        Assert.AreEqual(StartupResult.Unchanged, s.Apply(true));
        Assert.AreEqual(1, reg.Writes, "同じなら書かない");
    }

    [TestMethod]
    public void 読み戻した値が違えば失敗()
    {
        var reg = new FakeRegistry { CorruptOnWrite = "\"C:\\ほか.exe\"" };
        var s = new StartupRegistration(reg, "Speech", Exe);
        Assert.AreEqual(StartupResult.Failed, s.Apply(true));
        Assert.IsNotNull(s.LastFailure);
        Assert.DoesNotContain("Program Files", s.LastFailure!, "失敗の文に道を入れない");
    }

    [TestMethod]
    public void 外すと自分の値だけ消え_ほかの値は残る_無ければ何もしない()
    {
        var reg = new FakeRegistry();
        reg.Values["OneDrive"] = "\"C:\\OneDrive.exe\" /background";
        reg.Values["Pyokomin.Samples.Sounds"] = "\"C:\\Sounds.exe\"";
        var s = new StartupRegistration(reg, "Speech", Exe);
        s.Apply(true);
        Assert.AreEqual(StartupResult.Removed, s.Apply(false));
        CollectionAssert.AreEquivalent(new[] { "OneDrive", "Pyokomin.Samples.Sounds" }, reg.Values.Keys.ToArray(), "ほかのアプリと、もう1つの見本の値は残る");
        Assert.AreEqual(StartupResult.Unchanged, s.Apply(false), "無ければ何もしない");
    }

    [TestMethod]
    public void 起動のときに合わせる_道が違えば書き直す_切ってあって残っていれば消す()
    {
        var reg = new FakeRegistry();
        reg.Values["Pyokomin.Samples.Speech"] = "\"X:\\前の場所\\Pyokomin.Speech.exe\"";
        Assert.AreEqual(StartupResult.Written, new StartupRegistration(reg, "Speech", Exe).Apply(true), "exe を動かしたら書き直す");
        Assert.AreEqual("\"" + Exe + "\"", reg.Values["Pyokomin.Samples.Speech"]);
        Assert.AreEqual(StartupResult.Removed, new StartupRegistration(reg, "Speech", Exe).Apply(false), "切ってあって値が残っていれば消す");
        Assert.IsEmpty(reg.Values);
    }

    [TestMethod]
    public void 登録の失敗は投げずにFailed_権限と守りと入出力()
    {
        foreach (var e in new Exception[] { new UnauthorizedAccessException(), new SecurityException(), new IOException() })
        {
            var s = new StartupRegistration(new FakeRegistry { Throw = e }, "Speech", Exe);
            Assert.AreEqual(StartupResult.Failed, s.Apply(true), e.GetType().Name);
            Assert.AreEqual(e.GetType().Name, s.LastFailure);
            Assert.AreEqual(StartupResult.Failed, s.Apply(false), e.GetType().Name);
        }
    }

    [TestMethod]
    public void 本物の登録はHKCUのRunだけを開く()
    {
        // 本物には触らずに、開く場所の文字だけを見る（書く所は今のユーザーの Run だけ）
        var src = File.ReadAllText(Path.Combine(Root(), "src", "Pyokomin.Tray", "StartupRegistration.cs"));
        Assert.Contains("""public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";""", src);
        Assert.AreEqual(3, src.Split("Registry.CurrentUser.").Length - 1, "開くのは今のユーザーの Run だけ（読む・書く・消すの3か所）");
        Assert.DoesNotContain("LocalMachine", src);
        Assert.DoesNotContain("GetValueNames", src, "ほかの値は読まない");
    }

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
}
