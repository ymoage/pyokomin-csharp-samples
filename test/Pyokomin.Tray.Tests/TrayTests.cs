using System.Text;
using Pyokomin.Client;

namespace Pyokomin.Tray.Tests;

/// <summary>試験ごとの仮のフォルダ（終わったら消す）</summary>
internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pyokomin-tray-test-" + Guid.NewGuid().ToString("N"));

    public TempFolder() => Directory.CreateDirectory(Path);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>試験用のアプリごとの設定</summary>
public sealed record SampleAppSettings
{
    public string Voice { get; init; } = "既定";

    public int Volume { get; init; } = 80;
}

[TestClass]
public sealed class AppPathsTests
{
    [TestMethod]
    public void 置き場所は設定と記録で分ける()
    {
        var p = new AppPaths("Sounds", roaming: @"C:\r", local: @"C:\l");
        Assert.AreEqual(@"C:\r\Pyokomin.Samples\Sounds\settings.json", p.SettingsFile);
        Assert.AreEqual(@"C:\r\Pyokomin.Samples\Sounds\key.bin", p.KeyFile);
        Assert.AreEqual(@"C:\l\Pyokomin.Samples\Sounds\logs", p.LogFolder);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(" ")]
    [DataRow(@"a\b")]
    [DataRow("a/b")]
    [DataRow("a:b")]
    public void フォルダの名前に使えない名前は断る(string name)
    {
        Assert.ThrowsExactly<ArgumentException>(() => new AppPaths(name, @"C:\r", @"C:\l"));
    }
}

[TestClass]
public sealed class SettingsStoreTests
{
    [TestMethod]
    public void ファイルが無ければ既定の値()
    {
        using var t = new TempFolder();
        var s = new SettingsStore<SampleAppSettings>(Path.Combine(t.Path, "settings.json")).Load();
        Assert.AreEqual("", s.Connection.Url);
        Assert.IsTrue(s.Connection.ConnectOnStart);
        Assert.AreEqual(80, s.App.Volume);
    }

    [TestMethod]
    public void 書いて読むと同じ_日本語はそのまま_書きかけのファイルは残らない()
    {
        using var t = new TempFolder();
        var file = Path.Combine(t.Path, "sub", "settings.json");
        var store = new SettingsStore<SampleAppSettings>(file);
        var settings = new TraySettings<SampleAppSettings>
        {
            Connection = new ConnectionSettings { Url = "ws://127.0.0.1:18080/api/v1/events", ConnectOnStart = false },
            App = new SampleAppSettings { Voice = "ずんだ", Volume = 55 },
        };
        Assert.IsTrue(store.TrySave(settings));
        Assert.AreEqual(settings, store.Load());
        StringAssert.Contains(File.ReadAllText(file), "ずんだ");
        Assert.IsFalse(File.Exists(file + ".tmp"));
    }

    [TestMethod]
    public void 読めないファイルは既定の値で始め_元はbrokenに残して記録する()
    {
        using var t = new TempFolder();
        var file = Path.Combine(t.Path, "settings.json");
        File.WriteAllText(file, "{ こわれた");
        var log = new AppLog(Path.Combine(t.Path, "logs"));
        var s = new SettingsStore<SampleAppSettings>(file, log).Load();
        Assert.AreEqual(new ConnectionSettings(), s.Connection);
        Assert.AreEqual("{ こわれた", File.ReadAllText(file + ".broken"));
        StringAssert.Contains(File.ReadAllText(log.CurrentFile), "settings.json.broken");
    }

    [TestMethod]
    public void 開けないファイルでも落ちずに既定の値で始めて記録する()
    {
        using var t = new TempFolder();
        var file = Path.Combine(t.Path, "settings.json");
        File.WriteAllText(file, """{"connection":{"url":"ws://127.0.0.1:1/api/v1/events"}}""");
        var log = new AppLog(Path.Combine(t.Path, "logs"));
        // ほかの人がつかんでいて開けない形
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var s = new SettingsStore<SampleAppSettings>(file, log).Load();
            Assert.AreEqual(new ConnectionSettings(), s.Connection);
        }
        StringAssert.Contains(File.ReadAllText(log.CurrentFile), "設定のファイルを開けなかった");
    }

    [TestMethod]
    public void brokenへ写せなくても落ちずに既定の値で始める()
    {
        using var t = new TempFolder();
        var file = Path.Combine(t.Path, "settings.json");
        File.WriteAllText(file, "{ こわれた");
        Directory.CreateDirectory(file + ".broken"); // 同じ名前のフォルダがあって写せない
        var log = new AppLog(Path.Combine(t.Path, "logs"));
        var s = new SettingsStore<SampleAppSettings>(file, log).Load();
        Assert.AreEqual(new ConnectionSettings(), s.Connection);
        StringAssert.Contains(File.ReadAllText(log.CurrentFile), "settings.json.broken に残せなかった");
    }

    [TestMethod]
    [DataRow("""{"connection":null,"app":null}""")]
    [DataRow("""{"connection":{"url":null},"app":null}""")]
    [DataRow("null")]
    public void nullの欄は既定の値に戻す(string json)
    {
        using var t = new TempFolder();
        var file = Path.Combine(t.Path, "settings.json");
        File.WriteAllText(file, json);
        var s = new SettingsStore<SampleAppSettings>(file).Load();
        Assert.AreEqual("", s.Connection.Url);
        Assert.IsFalse(s.Connection.TryGetUri(out _));
        Assert.AreEqual(new SampleAppSettings(), s.App);
    }

    [TestMethod]
    public void 書けないときは落ちずにfalseで記録する_前の設定は残る()
    {
        using var t = new TempFolder();
        var file = Path.Combine(t.Path, "settings.json");
        var log = new AppLog(Path.Combine(t.Path, "logs"));
        var store = new SettingsStore<SampleAppSettings>(file, log);
        Assert.IsTrue(store.TrySave(new TraySettings<SampleAppSettings> { App = new SampleAppSettings { Volume = 10 } }));
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.IsFalse(store.TrySave(new TraySettings<SampleAppSettings> { App = new SampleAppSettings { Volume = 99 } }));
        }
        Assert.AreEqual(10, store.Load().App.Volume);
        StringAssert.Contains(File.ReadAllText(log.CurrentFile), "設定を保存できなかった");
    }

    [TestMethod]
    [DataRow("ws://127.0.0.1:18080/api/v1/events", true)]
    [DataRow("  wss://127.0.0.1:18080/api/v1/events  ", true)]
    [DataRow("http://127.0.0.1:18080/api/v1/events", false)]
    [DataRow("127.0.0.1:18080", false)]
    [DataRow("", false)]
    public void つなぐ先はwsかwssのURLだけ(string url, bool ok)
    {
        Assert.AreEqual(ok, new ConnectionSettings { Url = url }.TryGetUri(out _));
    }
}

[TestClass]
public sealed class KeyVaultTests
{
    [TestMethod]
    public void 消すのはフォルダが無くても投げない_書きかけのtmpも消す()
    {
        using var t = new TempFolder();
        new KeyVault(Path.Combine(t.Path, "まだ無いフォルダ", "key.bin")).Delete();
        var file = Path.Combine(t.Path, "key.bin");
        var vault = new KeyVault(file);
        Assert.AreEqual(KeySaveResult.Saved, vault.Save(Token));
        File.WriteAllBytes(file + ".tmp", [1, 2, 3]);
        vault.Delete();
        Assert.IsFalse(File.Exists(file));
        Assert.IsFalse(File.Exists(file + ".tmp"), "保存の書きかけで残った物も消す");
        vault.Delete();
    }

    // 試しの鍵（本物の鍵ではない）
    private const string Token = "pyk1.0123456789abcdef.AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8";

    [TestMethod]
    public void 保存して読むと同じ_前後の空白は外す()
    {
        using var t = new TempFolder();
        var vault = new KeyVault(Path.Combine(t.Path, "key.bin"));
        Assert.IsFalse(vault.HasKey);
        Assert.IsNull(vault.Load());
        Assert.AreEqual(KeySaveResult.Saved, vault.Save("  " + Token + "\r\n"));
        Assert.IsTrue(vault.HasKey);
        Assert.AreEqual(Token, vault.Load());
    }

    [TestMethod]
    public void ファイルには鍵の文字がそのまま入らない()
    {
        using var t = new TempFolder();
        var file = Path.Combine(t.Path, "key.bin");
        Assert.AreEqual(KeySaveResult.Saved, new KeyVault(file).Save(Token));
        var bytes = File.ReadAllBytes(file);
        foreach (var part in new[] { "pyk1", "0123456789abcdef", "AAECAwQFBgcICQoL" })
        {
            Assert.IsFalse(Encoding.UTF8.GetString(bytes).Contains(part, StringComparison.Ordinal), part);
            Assert.IsFalse(Encoding.Unicode.GetString(bytes).Contains(part, StringComparison.Ordinal), part);
        }
        Assert.IsFalse(File.Exists(file + ".tmp"));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("pyk1.abc")]
    [DataRow("pyk2.0123456789abcdef.AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8")]
    public void 形の違う鍵は保存しない_前の鍵は残る(string bad)
    {
        using var t = new TempFolder();
        var vault = new KeyVault(Path.Combine(t.Path, "key.bin"));
        Assert.AreEqual(KeySaveResult.Saved, vault.Save(Token));
        Assert.AreEqual(KeySaveResult.BadForm, vault.Save(bad));
        Assert.AreEqual(Token, vault.Load());
    }

    [TestMethod]
    public void 開けないファイルはnull()
    {
        using var t = new TempFolder();
        var file = Path.Combine(t.Path, "key.bin");
        File.WriteAllBytes(file, [1, 2, 3, 4, 5]);
        var vault = new KeyVault(file);
        Assert.IsTrue(vault.HasKey);
        Assert.IsNull(vault.Load());
    }

    [TestMethod]
    public void 書けないときは落ちずにFailedで記録する_前の鍵は残る()
    {
        using var t = new TempFolder();
        var file = Path.Combine(t.Path, "key.bin");
        var log = new AppLog(Path.Combine(t.Path, "logs"));
        var vault = new KeyVault(file, log);
        Assert.AreEqual(KeySaveResult.Saved, vault.Save(Token));
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.AreEqual(KeySaveResult.Failed, vault.Save(Token));
        }
        Assert.AreEqual(Token, vault.Load());
        var text = File.ReadAllText(log.CurrentFile);
        StringAssert.Contains(text, "鍵を保存できなかった");
        Assert.IsFalse(text.Contains("AAECAwQF", StringComparison.Ordinal));
    }

    [TestMethod]
    public void 読めないときは落ちずにnullで記録する()
    {
        using var t = new TempFolder();
        var file = Path.Combine(t.Path, "key.bin");
        var log = new AppLog(Path.Combine(t.Path, "logs"));
        var vault = new KeyVault(file, log);
        Assert.AreEqual(KeySaveResult.Saved, vault.Save(Token));
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.IsNull(vault.Load());
        }
        Assert.AreEqual(Token, vault.Load(), "放されたら読める");
        StringAssert.Contains(File.ReadAllText(log.CurrentFile), "鍵のファイルを読めなかった");
    }

    [TestMethod]
    public void 消すと無くなる_無くても消せる()
    {
        using var t = new TempFolder();
        var vault = new KeyVault(Path.Combine(t.Path, "key.bin"));
        vault.Delete();
        Assert.AreEqual(KeySaveResult.Saved, vault.Save(Token));
        vault.Delete();
        Assert.IsFalse(vault.HasKey);
    }
}

[TestClass]
public sealed class AppLogTests
{
    private static readonly DateTimeOffset Day = new(2026, 12, 6, 9, 30, 0, TimeSpan.FromHours(9));

    [TestMethod]
    public void 日付のファイルに1行ずつ足す()
    {
        using var t = new TempFolder();
        var log = new AppLog(t.Path, () => Day);
        log.Info("起動した");
        log.Warn("気をつける");
        Assert.AreEqual(Path.Combine(t.Path, "2026-12-06.log"), log.CurrentFile);
        var lines = File.ReadAllLines(log.CurrentFile);
        CollectionAssert.AreEqual(new[] { "09:30:00.000 情報 起動した", "09:30:00.000 注意 気をつける" }, lines);
    }

    [TestMethod]
    public void 鍵の形は伏せる()
    {
        using var t = new TempFolder();
        var log = new AppLog(t.Path, () => Day);
        log.Info("まちがって pyk1.0123456789abcdef.AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8= を書いた");
        var text = File.ReadAllText(log.CurrentFile);
        Assert.IsFalse(text.Contains("AAECAwQF", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("0123456789abcdef", StringComparison.Ordinal));
        StringAssert.Contains(text, "pyk1.(伏せた) を書いた");
    }

    [TestMethod]
    public void 例外は型の名前だけで文は書かない()
    {
        using var t = new TempFolder();
        var log = new AppLog(t.Path, () => Day);
        log.Error("読めなかった", new InvalidOperationException("コメントの本文 こんにちは"));
        var text = File.ReadAllText(log.CurrentFile);
        StringAssert.Contains(text, "失敗 読めなかった（InvalidOperationException）");
        Assert.IsFalse(text.Contains("こんにちは", StringComparison.Ordinal));
    }

    [TestMethod]
    public void 七日より古いファイルは消し_ほかのファイルは触らない()
    {
        using var t = new TempFolder();
        for (var i = 0; i <= 9; i++)
        {
            File.WriteAllText(Path.Combine(t.Path, Day.AddDays(-i).ToString("yyyy-MM-dd") + ".log"), "x");
        }
        File.WriteAllText(Path.Combine(t.Path, "memo.txt"), "x");
        new AppLog(t.Path, () => Day).Info("起動した");
        var names = Directory.GetFiles(t.Path).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();
        CollectionAssert.AreEqual(
            new[] { "2026-11-30.log", "2026-12-01.log", "2026-12-02.log", "2026-12-03.log", "2026-12-04.log", "2026-12-05.log", "2026-12-06.log", "memo.txt" },
            names);
    }
}

[TestClass]
public sealed class SingleInstanceTests
{
    [TestMethod]
    public void 二つ目は一つ目に合図を送って終わる_一つ目を閉じればまた始められる()
    {
        var name = "Test" + Guid.NewGuid().ToString("N");
        using var activated = new ManualResetEventSlim();
        var first = SingleInstance.TryStart(name, activated.Set);
        Assert.IsNotNull(first);
        Assert.IsNull(SingleInstance.TryStart(name, () => Assert.Fail("二つ目の合図は呼ばれない")));
        Assert.IsTrue(activated.Wait(TimeSpan.FromSeconds(5)), "一つ目に合図が届く");
        first.Dispose();
        using var again = SingleInstance.TryStart(name, () => { });
        Assert.IsNotNull(again);
    }

    [TestMethod]
    public void 名前はアプリごと_Localの中()
    {
        Assert.AreEqual(@"Local\Pyokomin.Samples.Sounds", SingleInstance.MutexName("Sounds"));
        Assert.AreEqual(@"Local\Pyokomin.Samples.Sounds.Activate", SingleInstance.SignalName("Sounds"));
    }
}

[TestClass]
public sealed class StatusTextTests
{
    [TestMethod]
    public void 様子を人の言葉に()
    {
        Assert.AreEqual("つながっています", TrayApp<SampleAppSettings>.StatusText(new ClientStatus(ClientState.Open)));
        Assert.AreEqual("切れました。2 秒後につなぎ直します",
            TrayApp<SampleAppSettings>.StatusText(new ClientStatus(ClientState.Waiting, RetryIn: TimeSpan.FromMilliseconds(1500))));
        Assert.AreEqual("鍵が取り消されました", TrayApp<SampleAppSettings>.StatusText(new ClientStatus(ClientState.Stopped, Reason: "鍵が取り消されました")));
    }

    [TestMethod]
    public void トレイの説明は127文字まで()
    {
        Assert.AreEqual("短い", TrayApp<SampleAppSettings>.Fit("短い"));
        var fitted = TrayApp<SampleAppSettings>.Fit(new string('あ', 200));
        Assert.AreEqual(127, fitted.Length);
        Assert.IsTrue(fitted.EndsWith('…'));
    }
}
