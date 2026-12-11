using Pyokomin.Triggers;

namespace Pyokomin.Sounds.Tests;

/// <summary>効果音の窓: 保存の見せ方を読み上げとそろえる（解説 docs/sounds.md の「設定」）</summary>
[TestClass]
public sealed class SoundsPageSaveTests
{
    private const int ColVolume = 4;

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 10, 9, 8, 7, TimeSpan.Zero);

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static readonly SoundsSettings TwoRows = new()
    {
        Rules = [new SoundRule { Event = TriggerKind.Superchat, Volume = 80 }, new SoundRule { Event = TriggerKind.Sticker, Volume = 50 }],
    };

    private static (Form Form, SoundsPage Page, DataGridView Grid) Open()
    {
        var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-5000, -5000), ClientSize = new Size(900, 500), ShowInTaskbar = false };
        var page = new SoundsPage { Dock = DockStyle.Fill, Time = new FixedTime() };
        form.Controls.Add(page);
        page.Fill(TwoRows);
        form.Show();
        Application.DoEvents();
        return (form, page, All(page).OfType<DataGridView>().Single());
    }

    [STATestMethod]
    public void 変えたら印_戻したら消える_足す消す上下とチェックも変更()
    {
        var (form, page, grid) = Open();
        using (form)
        {
            Assert.IsFalse(page.IsDirty, "入れたばかりは印なし");
            Assert.IsFalse(page.DirtyLabel.Visible);
            Assert.AreEqual(Pyokomin.Tray.SaveTexts.Dirty, page.DirtyLabel.Text, "読み上げと同じ文（1か所）");

            grid.Rows[0].Cells[ColVolume].Value = "60";
            Assert.IsTrue(page.IsDirty, "欄を変えたら印");
            Assert.IsTrue(page.DirtyLabel.Visible);
            grid.Rows[0].Cells[ColVolume].Value = "80";
            Assert.IsFalse(page.IsDirty, "同じに戻したら消える");

            var testOnly = All(page).OfType<CheckBox>().Single(c => c.Text.StartsWith("テストの配信が開いている間は", StringComparison.Ordinal));
            testOnly.Checked = !testOnly.Checked;
            Assert.IsTrue(page.IsDirty, "チェックを変えても印");
            testOnly.Checked = !testOnly.Checked;
            Assert.IsFalse(page.IsDirty);

            Button("足す", page).PerformClick();
            Assert.IsTrue(page.IsDirty, "足したら印");
            grid.CurrentCell = grid.Rows[2].Cells[0];
            Button("消す", page).PerformClick();
            Assert.IsFalse(page.IsDirty, "足した行を消したら元どおり");

            grid.CurrentCell = grid.Rows[0].Cells[0];
            Button("下へ", page).PerformClick();
            Assert.IsTrue(page.IsDirty, "並びを変えたら印");
            Button("上へ", page).PerformClick();
            Assert.IsFalse(page.IsDirty, "並びを戻したら消える");
            form.Close();
        }
    }

    [STATestMethod]
    public void 保存したら印が消えて時刻と効く時を出す()
    {
        var (form, page, grid) = Open();
        using (form)
        {
            SoundsSettings? saved = null;
            page.SaveRequested = s =>
            {
                saved = s;
                return true;
            };
            grid.Rows[1].Cells[ColVolume].Value = "40";
            Button("効果音を保存", page).PerformClick();
            Assert.AreEqual(40, saved!.Rules[1].Volume);
            Assert.IsFalse(page.IsDirty, "保存したら消える");
            Assert.AreEqual("保存しました（09:08:07）。次に鳴らす出来事から新しい設定で鳴らします", SoundsPage.SavedText(new FixedTime().GetLocalNow()));
            Assert.IsTrue(All(page).OfType<Label>().Any(l => l.Text == SoundsPage.SavedText(new FixedTime().GetLocalNow())));
            grid.Rows[1].Cells[ColVolume].Value = "50";
            Assert.IsTrue(page.IsDirty, "保存した値と比べる（入れたときの値ではない）");
            form.Close();
        }
    }

    [STATestMethod]
    public void 読めない行では保存せず_印は残る()
    {
        var (form, page, grid) = Open();
        using (form)
        {
            SoundsSettings? saved = null;
            page.SaveRequested = s =>
            {
                saved = s;
                return true;
            };
            grid.Rows[0].Cells[ColVolume].Value = "abc";
            Assert.IsTrue(page.IsDirty, "読めない値も変更");
            page.OnSave();
            Assert.IsNull(saved, "保存しない");
            Assert.IsTrue(page.IsDirty, "印は残る");
            Assert.IsTrue(page.DirtyLabel.Visible);
            Assert.IsTrue(All(page).OfType<Label>().Any(l => l.Text == "1 行目: 音量は 0〜100 の整数で入れてください"));
            form.Close();
        }
    }

    [STATestMethod]
    public void 保存は書きかけの欄を値にしてから読む()
    {
        var (form, page, grid) = Open();
        using (form)
        {
            SoundsSettings? saved = null;
            page.SaveRequested = s =>
            {
                saved = s;
                return true;
            };
            grid.CurrentCell = grid.Rows[0].Cells[ColVolume];
            Assert.IsTrue(grid.BeginEdit(true));
            grid.EditingControl!.Text = "55";
            // ボタンの PerformClick は前の欄を確かめて編集を確定させるので、確定の無い道（保存そのもの）を直接呼ぶ
            page.OnSave();
            Assert.AreEqual(55, saved!.Rules[0].Volume, "書きかけの欄の値で保存");
            Assert.IsFalse(page.IsDirty);
            form.Close();
        }
    }

    [TestMethod]
    public void すべてのレーンの出来事はすべてと呼ぶ()
    {
        Assert.AreEqual("発言が届いた（「すべて」のレーン・どの発言でも）", SoundsPage.EventNames.Single(e => e.Event == TriggerKind.MainLane).Text);
    }

    private static Button Button(string text, Control page) => All(page).OfType<Button>().Single(b => b.Text == text);

    private static IEnumerable<Control> All(Control c)
    {
        yield return c;
        foreach (Control x in c.Controls) foreach (var y in All(x)) yield return y;
    }
}
