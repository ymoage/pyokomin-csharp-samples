namespace Pyokomin.Speech.Tests;

/// <summary>読み上げの窓: 設定がいつ効くかを見せる（解説 docs/speech.md の「設定」）</summary>
[TestClass]
public sealed class SpeechPageTests
{
    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 7, 9, 8, 7, TimeSpan.Zero);

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    [STATestMethod]
    public void 欄を変えたら変更の印_同じに戻したら消える_保存したら消えて時刻と効く時を出す()
    {
        using var page = new SpeechPage { Time = new FixedTime() };
        SpeechSettings? saved = null;
        page.SaveRequested = s =>
        {
            saved = s;
            return true;
        };
        page.Fill(new SpeechSettings());
        Assert.IsFalse(page.IsDirty, "入れたばかりは印なし");
        var emoji = All(page).OfType<CheckBox>().Single(c => c.Text == "絵文字を名前で読む");
        emoji.Checked = !emoji.Checked;
        Assert.IsTrue(page.IsDirty, "欄を変えたら印");
        emoji.Checked = !emoji.Checked;
        Assert.IsFalse(page.IsDirty, "同じに戻したら消える");
        var grid = All(page).OfType<DataGridView>().Single();
        grid.Rows[0].Cells[4].Value = "1.5";
        Assert.IsTrue(page.IsDirty, "表の欄を変えても印");
        All(page).OfType<Button>().Single(b => b.Text == "読み上げを保存").PerformClick();
        Assert.IsFalse(page.IsDirty, "保存したら消える");
        Assert.AreEqual(1.5, saved!.Lanes[0].Speed);
        Assert.IsTrue(All(page).OfType<Label>().Any(l => l.Text == "保存しました（09:08:07）。次に読む発言から新しい設定で読みます"));
    }

    [STATestMethod]
    public void 速さと音量の見出しに範囲_範囲の外は欄に印と帯の文()
    {
        using var page = new SpeechPage();
        page.Fill(new SpeechSettings());
        var grid = All(page).OfType<DataGridView>().Single();
        Assert.AreEqual("速さ\n(0.5〜2)", grid.Columns[4].HeaderText, "見出しは名前と範囲の2行");
        Assert.AreEqual("音量\n(0〜100)", grid.Columns[5].HeaderText);
        var speed = grid.Rows[0].Cells[4];
        speed.Value = "3";
        page.CheckLevelCell(speed);
        Assert.AreEqual("速さは 0.5〜2 で入れてください", speed.ErrorText);
        Assert.IsTrue(All(page).OfType<Label>().Any(l => l.Text == "1 行目: 速さは 0.5〜2 で入れてください"));
        speed.Value = "2";
        page.CheckLevelCell(speed);
        Assert.AreEqual("", speed.ErrorText, "直したら印を外す");
        var volume = grid.Rows[0].Cells[5];
        volume.Value = "abc";
        page.CheckLevelCell(volume);
        Assert.AreEqual("音量は 0〜100 の整数で入れてください", volume.ErrorText);
        Assert.IsNull(SpeechPage.SpeedError("0.5"));
        Assert.IsNotNull(SpeechPage.SpeedError("0.4"));
        Assert.IsNull(SpeechPage.VolumeError("0"));
        Assert.IsNotNull(SpeechPage.VolumeError("101"));
    }

    [STATestMethod]
    public void 試しに読むは選んだ行のまだ保存していない値で読む()
    {
        using var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-5000, -5000), ClientSize = new Size(820, 500), ShowInTaskbar = false };
        var page = new SpeechPage { Dock = DockStyle.Fill };
        form.Controls.Add(page);
        page.Fill(new SpeechSettings { Lanes = [new LaneVoice { Main = true, Read = true, Speed = 1 }, new LaneVoice { LaneName = "質問", Read = false }] });
        form.Show();
        Application.DoEvents();
        (LaneVoice Lane, string Text)? asked = null;
        page.TryRequested = (lane, text) =>
        {
            asked = (lane, text);
            return "試しに読みます。";
        };
        var grid = All(page).OfType<DataGridView>().Single();
        grid.Rows[0].Cells[4].Value = "0.7";
        grid.CurrentCell = grid.Rows[0].Cells[0];
        var button = All(page).OfType<Button>().Single(b => b.Text == "試しに読む");
        button.PerformClick();
        Assert.AreEqual(0.7, asked!.Value.Lane.Speed, "保存していない速さ");
        Assert.AreEqual("「すべて」のレーンの声の試しです。", asked.Value.Text);
        Assert.IsTrue(All(page).OfType<Label>().Any(l => l.Text == "試しに読みます。"), "返した言葉を帯に出す");
        grid.CurrentCell = grid.Rows[1].Cells[1];
        button.PerformClick();
        Assert.AreEqual("質問の声の試しです。", asked.Value.Text, "読むを外した行でも試せる");
        grid.Rows[1].Cells[5].Value = "200";
        asked = null;
        button.PerformClick();
        Assert.IsNull(asked, "値が読めなければ読まない");
        Assert.IsTrue(All(page).OfType<Label>().Any(l => l.Text == "2 行目: 音量は 0〜100 の整数で入れてください"));
        form.Close();
    }

    [TestMethod]
    public void 保存の帯はスクロールしない所_説明は合ったレーン全部で読む()
    {
        using var page = new SpeechPage();
        var save = All(page).OfType<Button>().Single(b => b.Text == "読み上げを保存");
        Assert.IsFalse(IsInside(save, page.ScrollArea), "保存のボタンはスクロールする所の外");
        Assert.AreEqual(DockStyle.Bottom, save.Parent!.Dock);
        StringAssert.Contains(SpeechPage.LaneNote, "合ったレーンの数だけ");
        Assert.IsTrue(All(page).OfType<Label>().Any(l => l.Text == SpeechPage.LaneNote));
    }

    [STATestMethod]
    public void メインの行の注意は表のすぐ上にいつも出て_窓の幅で折り返す()
    {
        StringAssert.Contains(SpeechPage.MainReadNote, "「すべて」の行の「読む」を外してください");
        StringAssert.Contains(SpeechPage.MainReadNote, "2回読みます");
        using var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-5000, -5000), ClientSize = new Size(420, 500), ShowInTaskbar = false };
        var page = new SpeechPage { Dock = DockStyle.Fill };
        form.Controls.Add(page);
        page.Fill(new SpeechSettings());
        form.Show();
        Application.DoEvents();
        var note = page.MainNoteLabel;
        var grid = All(page).OfType<DataGridView>().Single();
        Assert.AreEqual(SpeechPage.MainReadNote, note.Text);
        Assert.AreSame(grid.Parent, note.Parent, "表と同じ枠の中");
        Assert.AreEqual(note.Parent!.Controls.GetChildIndex(note) + 1, note.Parent.Controls.GetChildIndex(grid), "表のすぐ上");
        Assert.IsTrue(note.Visible, "状態によらず出す");
        Assert.IsTrue(note.Right <= note.Parent.ClientSize.Width, "枠からはみ出さない");
        Assert.IsTrue(note.Height > note.Font.Height * 1.5, "狭い窓では折り返す");
        page.SaveRequested = _ => true;
        All(page).OfType<Button>().Single(b => b.Text == "読み上げを保存").PerformClick();
        Assert.AreEqual(SpeechPage.MainReadNote, note.Text, "帯の文で上書きされない");
        form.Close();
    }

    [STATestMethod]
    public void 保存は書きかけの欄を値にしてから読む()
    {
        using var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-5000, -5000), ClientSize = new Size(820, 500), ShowInTaskbar = false };
        var page = new SpeechPage { Dock = DockStyle.Fill };
        form.Controls.Add(page);
        page.Fill(new SpeechSettings());
        form.Show();
        Application.DoEvents();
        SpeechSettings? saved = null;
        page.SaveRequested = s =>
        {
            saved = s;
            return true;
        };
        var grid = All(page).OfType<DataGridView>().Single();
        grid.CurrentCell = grid.Rows[0].Cells[4];
        Assert.IsTrue(grid.BeginEdit(true));
        grid.EditingControl!.Text = "1.7";
        // ボタンの PerformClick は前の欄を確かめて編集を確定させるので、確定の無い道（保存そのもの）を直接呼ぶ
        page.OnSave();
        Assert.AreEqual(1.7, saved!.Lanes[0].Speed, "書きかけの欄の値で保存");
        form.Close();
    }

    private static bool IsInside(Control c, Control parent)
    {
        for (var p = c.Parent; p is not null; p = p.Parent)
        {
            if (p == parent) return true;
        }
        return false;
    }

    private static IEnumerable<Control> All(Control c)
    {
        yield return c;
        foreach (Control x in c.Controls) foreach (var y in All(x)) yield return y;
    }
}
