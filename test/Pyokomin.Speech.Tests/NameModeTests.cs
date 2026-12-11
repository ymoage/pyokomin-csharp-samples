using System.Text.Json;
using Pyokomin.Client;

namespace Pyokomin.Speech.Tests;

/// <summary>名前の読み方（解説 docs/speech.md）</summary>
[TestClass]
public sealed class NameModeTests
{
    [TestMethod]
    public void ハンドルは頭の記号を外して読む_既定()
    {
        Assert.AreEqual(SpeechNameMode.Handle, new SpeechSettings().NameMode);
        Assert.AreEqual("umiさん、こんにちは", TextBuilder.Build(Ev.Data(nickname: "うみちゃん"), new SpeechSettings()), "既定では呼び名が届いていても @ハンドル");
    }

    [TestMethod]
    public void 呼び名があれば呼び名_無ければハンドル()
    {
        var s = new SpeechSettings { NameMode = SpeechNameMode.NicknameOrHandle };
        Assert.AreEqual("うみちゃんさん、こんにちは", TextBuilder.Build(Ev.Data(nickname: "うみちゃん"), s));
        Assert.AreEqual("umiさん、こんにちは", TextBuilder.Build(Ev.Data(nickname: null), s), "鍵が呼び名を含めないと null で、@ハンドルで読む");
        Assert.AreEqual("umiさん、こんにちは", TextBuilder.Build(Ev.Data(nickname: "  "), s), "空の呼び名は無いのと同じ");
    }

    [TestMethod]
    public void 名前を読まないときは名前の無い型の組を使う()
    {
        var s = new SpeechSettings { NameMode = SpeechNameMode.None };
        Assert.AreEqual("こんにちは", TextBuilder.Build(Ev.Data(nickname: "うみちゃん"), s));
        Assert.AreEqual("¥500のスーパーチャット。こんにちは", TextBuilder.Build(Ev.Data(kind: "superchat", amount: "¥500"), s));
        Assert.AreEqual("¥200のステッカー", TextBuilder.Build(Ev.Data(kind: "sticker", amount: "¥200", segments: "[]"), s));
        Assert.AreEqual("新しいメンバーです", TextBuilder.Build(Ev.Data(kind: "membership", membershipType: "join"), s));
        Assert.AreEqual("メンバー3か月。こんにちは", TextBuilder.Build(Ev.Data(kind: "membership", membershipType: "milestone", months: 3), s));
        Assert.AreEqual("メンバーシップが5人に贈られました", TextBuilder.Build(Ev.Data(kind: "membership", membershipType: "gift", giftCount: 5), s));
        // 書き換えた組を使う。{名前} を書いていても、空で読む
        Assert.AreEqual("ようこそ", TextBuilder.Build(Ev.Data(), s with { NoNameTemplates = new SpeechTemplates { Normal = "{名前}ようこそ" } }));
    }

    [TestMethod]
    public void 設定の保存は読み方の名前で_前の設定は既定で読む()
    {
        var json = JsonSerializer.Serialize(new SpeechSettings { NameMode = SpeechNameMode.NicknameOrHandle }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        StringAssert.Contains(json, "\"nameMode\":\"NicknameOrHandle\"");
        var old = JsonSerializer.Deserialize<SpeechSettings>("""{"queueMax":3}""", new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.AreEqual(SpeechNameMode.Handle, old.NameMode);
        Assert.AreEqual("{本文}", old.NoNameTemplates.Normal, "名前の無い組は既定で入る");
    }

    [TestMethod]
    public void 呼び名が届かないわけは呼び名を選んでいて鍵が含めないときだけ()
    {
        Assert.IsTrue(SpeechPage.ShowNicknameHint(SpeechNameMode.NicknameOrHandle, false));
        Assert.IsFalse(SpeechPage.ShowNicknameHint(SpeechNameMode.NicknameOrHandle, true));
        Assert.IsFalse(SpeechPage.ShowNicknameHint(SpeechNameMode.NicknameOrHandle, null), "つないでいなければ分からないので出さない");
        Assert.IsFalse(SpeechPage.ShowNicknameHint(SpeechNameMode.Handle, false));
        Assert.IsFalse(SpeechPage.ShowNicknameHint(SpeechNameMode.None, false));
        StringAssert.Contains(SpeechPage.NicknameMissingText, "呼び名を含める");
    }

    [STATestMethod]
    public void 窓は読み方を替えても2つの組をどちらも残して保存する()
    {
        using var page = new SpeechPage();
        SpeechSettings? saved = null;
        page.SaveRequested = s =>
        {
            saved = s;
            return true;
        };
        var named = new SpeechTemplates { Normal = "名前あり {名前}" };
        var noName = new SpeechTemplates { Normal = "名前なし" };
        page.Fill(new SpeechSettings { Templates = named, NoNameTemplates = noName });
        var combo = All(page).OfType<ComboBox>().Single(c => c.Items.Contains("名前を読まない"));
        All(page).OfType<TextBox>().First(t => t.Text == "名前あり {名前}").Text = "名前あり 書き換え {名前}";
        combo.SelectedIndex = SpeechPage.NameModeNames.ToList().FindIndex(n => n.Mode == SpeechNameMode.None);
        var normalBox = All(page).OfType<TextBox>().First(t => t.Text == "名前なし");
        normalBox.Text = "書き換えた";
        combo.SelectedIndex = 0;
        Assert.IsTrue(All(page).OfType<TextBox>().Any(t => t.Text == "名前あり 書き換え {名前}"), "名前を読むときの組に、書き換えたまま戻る");
        Assert.IsFalse(All(page).OfType<TextBox>().Any(t => t.Text == "書き換えた"), "名前の無い組は隠れる");
        combo.SelectedIndex = SpeechPage.NameModeNames.ToList().FindIndex(n => n.Mode == SpeechNameMode.None);
        All(page).OfType<Button>().Single(b => b.Text == "読み上げを保存").PerformClick();
        Assert.IsNotNull(saved);
        Assert.AreEqual(SpeechNameMode.None, saved.NameMode);
        Assert.AreEqual("書き換えた", saved.NoNameTemplates.Normal);
        Assert.AreEqual("名前あり 書き換え {名前}", saved.Templates.Normal, "見せていない組も、書き換えたまま残す");
    }

    [STATestMethod]
    public void いまの様子が変わっても窓は勝手にスクロールしない_様子の欄の高さは変わらない()
    {
        using var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-5000, -5000), ClientSize = new Size(820, 500), ShowInTaskbar = false };
        var page = new SpeechPage { Dock = DockStyle.Fill };
        form.Controls.Add(page);
        page.Fill(new SpeechSettings());
        form.Show();
        Application.DoEvents();
        // 上の方の欄を選んでから、下の欄を見る（勝手に上へ戻るのを見つけた手順）
        form.ActiveControl = All(page).OfType<TextBox>().First();
        page.ScrollArea.AutoScrollPosition = new Point(0, 100000);
        Application.DoEvents();
        var before = page.ScrollArea.AutoScrollPosition;
        Assert.IsLessThan(0, before.Y, "下へスクロールできている");
        var status = All(page).OfType<Label>().Single(l => l.Text == "まだ読んでいません");
        var height = status.Height;
        page.SetStatus("読み上げています");
        Application.DoEvents();
        page.SetStatus("読み上げています" + Environment.NewLine + "読み切れずに捨てた発言: 3 件" + Environment.NewLine + "絞りで読まなかった発言: 2 件");
        Application.DoEvents();
        Assert.AreEqual(before, page.ScrollArea.AutoScrollPosition, "様子が変わっても、見ている所は動かない");
        Assert.AreEqual(height, status.Height, "様子の欄の高さは変わらない");
        form.Close();
    }

    private static IEnumerable<Control> All(Control c)
    {
        yield return c;
        foreach (Control x in c.Controls) foreach (var y in All(x)) yield return y;
    }
}
