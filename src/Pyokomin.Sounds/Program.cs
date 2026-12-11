using Pyokomin.Client;
using Pyokomin.Tray;

namespace Pyokomin.Sounds;

/// <summary>
/// 効果音のアプリ（解説 docs/sounds.md）。Pyokomin の出来事で、対応表の音を鳴らす。
/// 常駐の土台（Pyokomin.Tray）が持つプロパティの写しを、きっかけの部品（<see cref="SoundTriggers"/>）が聞き、
/// 決まった行の音を鳴らす所（<see cref="SoundPool"/>）へ渡す
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main() => TrayApp<SoundsSettings>.Run("Sounds", "Pyokomin の効果音", Setup);

    private static void Setup(TrayApp<SoundsSettings> app)
    {
        var pool = new SoundPool(MediaPlayerOutput.Start);
        var missingNoted = new HashSet<int>();
        SoundTriggers? triggers = null;
        // 止めているかは保存しない（起動したら鳴らす）。つなぎ直してきっかけの部品を作り直しても、止めたまま
        var paused = false;
        ToolStripMenuItem? pauseItem = null;
        pauseItem = app.AddMenuItem("音を止める", () =>
        {
            paused = !paused;
            if (triggers is not null) triggers.Paused = paused;
            pauseItem!.Text = paused ? "音を再開" : "音を止める";
            app.StatusNote = paused ? "止めています" : null;
            app.Log.Info(paused ? "音を止めた" : "音を再開した");
        });

        var page = new SoundsPage();
        app.SettingsWindow.AddPage("効果音", page);
        page.Fill(app.Settings.App);
        page.SetLaneLookup(name => triggers?.HasLane(app.Properties?.Focus, name) ?? false);

        void Play(SoundRule rule)
        {
            if (!File.Exists(rule.File))
            {
                // ファイルの名前も道も書かない（道に利用者の名前が入る）。行の番号だけ、1行につき1回
                var row = app.Settings.App.Rules.ToList().IndexOf(rule) + 1;
                if (missingNoted.Add(row)) app.Log.Warn(row > 0 ? $"音のファイルが見つからない行があった（{row} 行目）" : "試しに鳴らす音のファイルが見つからなかった");
                return;
            }
            if (!pool.TryPlay(rule.File, rule.Volume)) app.Log.Info("同時に鳴らせる数を超えたので1つ捨てた");
        }

        async Task<bool> SendSubscribeAsync(SubscribeOptions options)
        {
            if (app.Client is not { } client) return false;
            try
            {
                await client.SubscribeAsync(options);
                return true;
            }
            catch (PyokominRequestException e)
            {
                // つながっていない・断られた。印を残し、次に開いたときにまた送る（SubscriptionKeeper）
                app.Log.Warn($"購読できなかった（{e.Code}）");
                return false;
            }
        }

        var keeper = new SubscriptionKeeper(() => SoundTriggers.SubscriptionFor(app.Settings.App), SendSubscribeAsync);

        foreach (var row in app.Settings.App.SkippedRows)
        {
            // 知らない出来事の名前など。行の番号だけ書く（ほかの行とつなぐ先はそのまま使う）
            app.Log.Warn($"効果音の対応表の読めない行を飛ばした（{row} 行目）");
        }

        page.PlayRequested = Play;
        page.SaveRequested = settings =>
        {
            var ok = app.SaveApp(settings);
            triggers?.Apply(settings);
            missingNoted.Clear();
            page.RefreshStates();
            // 開いていなければ、次に開いたときに送る（つなぎ直しで前の購読が送り直されるだけにならないように）
            _ = keeper.OnRulesChanged(app.Client?.State ?? ClientState.Idle);
            return ok;
        };

        app.ClientCreated += client =>
        {
            // 写しは土台が作って持つ。アプリは写しを聞く（写しに当ててから流れるので、レーンの一覧はいつも新しい）
            var store = app.Properties!;
            triggers = new SoundTriggers(store);
            triggers.Apply(app.Settings.App);
            triggers.Paused = paused;
            triggers.Fired += Play;
            keeper.Reset();
            client.StatusChanged += status => _ = keeper.OnStatus(status.State);
            store.Changed += change =>
            {
                // レーンを選ぶ欄の一覧は写しから作る（開いている配信・焦点・レーンが変わったとき・切って空にしたとき）
                if (change.What is PropertyNames.All or PropertyNames.Streams or PropertyNames.Focus or PropertyNames.Lanes)
                {
                    page.SetLaneNames(store.LaneNames(), store.HasData);
                }
            };
        };
    }
}
