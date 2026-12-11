using Pyokomin.Client;
using Pyokomin.Tray;

namespace Pyokomin.Speech;

/// <summary>
/// 読み上げのアプリ（解説 docs/speech.md）。Pyokomin の発言を、レーンごとの声で読む。
/// 常駐の土台（Pyokomin.Tray）が持つプロパティの写しを、きっかけの部品（<see cref="SpeechTriggers"/>）が聞き、待ち行列（<see cref="SpeechQueue"/>）・
/// 読み上げ先（<see cref="ISpeechEngine"/>）を載せる
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main() => TrayApp<SpeechSettings>.Run("Speech", "Pyokomin の読み上げ", Setup);

    private static void Setup(TrayApp<SpeechSettings> app)
    {
        var ui = SynchronizationContext.Current!;
        // アプリが終わるまで使う（終わるときにプロセスごと片付く）
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var windows = new WindowsVoiceEngine();
        SpeechTriggers? triggers = null;
        var voiceMissing = false;
        var lastFailure = "";
        var scopeWarning = "";

        ISpeechEngine EngineOf(EngineKind kind, EngineAddresses a) => kind switch
        {
            EngineKind.Voicevox => new VoicevoxEngine(http, Base(a.Voicevox)),
            EngineKind.Coeiroink => new CoeiroinkEngine(http, Base(a.Coeiroink)),
            EngineKind.Bouyomi => new BouyomiEngine(http, Base(a.Bouyomi)),
            _ => windows,
        };

        var page = new SpeechPage();
        app.SettingsWindow.AddPage("読み上げ", page);
        page.Fill(app.Settings.App);
        page.SetLaneLookup(lane => triggers?.HasLane(app.Properties?.Focus, lane) ?? false);
        page.VoicesRequested = (kind, a) => EngineOf(kind, a).GetVoicesAsync(CancellationToken.None);
        page.PolicyRequested = (voice, a) => EngineOf(voice.Engine, a).GetPolicyAsync(voice, CancellationToken.None);
        page.CreditsRequested = async s =>
        {
            try
            {
                return await Credits.BuildAsync(s.Lanes, kind => EngineOf(kind, s.Addresses));
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or UriFormatException)
            {
                // 作れなかった（null）と、要る声が無い（空）を分ける。窓には、つながらないことが分かる言葉を出す
                app.Log.Warn("クレジットを作るのに読み上げ先へつながらなかった");
                return null;
            }
        };
        app.SettingsWindow.VisibleChanged += (_, _) =>
        {
            // 窓を開くたびに声の一覧を聞き直す（エンジンを新しくして声が増えても、そのまま選べる）
            if (app.SettingsWindow.Visible) _ = page.ReloadVoicesAsync();
        };

        SpeechQueue? queue = null;
        // 読む物の絞りはアプリが1つ持つ（つなぎ直しても読まなかった数を続ける）
        var filter = new SpeechFilter();
        var filterLog = new DropLog(what: "絞りで読まなかった");

        void ShowStatus()
        {
            var parts = new List<string>();
            if (queue?.IsPaused == true) parts.Add("読み上げを止めています（トレイのメニューで再開）");
            if (scopeWarning.Length > 0) parts.Add(scopeWarning);
            if (voiceMissing) parts.Add("選んでいた声が見つかりません（一覧の最初の声で読んでいます）");
            if (queue?.Dropped is > 0 and var dropped) parts.Add($"読み切れずに捨てた発言: {dropped} 件");
            if (filter.Skipped > 0) parts.Add($"絞りで読まなかった発言: {filter.Skipped} 件");
            if (lastFailure.Length > 0) parts.Add(lastFailure);
            page.SetStatus(parts.Count == 0 ? "読み上げています" : string.Join(Environment.NewLine, parts));
        }

        queue = new SpeechQueue(async (item, ct) =>
        {
            // 声・速さ・音量は読む直前に、その時の設定から引く（保存の前に並んでいた発言も、保存のあとは新しい声で読む）。
            // 保存で行が消えた・「読む」を外したレーンの分は、読まずに飛ばす（失敗にも捨てた数にも数えない）
            var settings = app.Settings.App;
            if (item.VoiceIn(settings) is not { } lane) return;
            var kind = lane.Voice.Engine;
            SpeakResult result;
            try
            {
                result = await EngineOf(kind, settings.Addresses).SpeakAsync(item.Text, lane.Voice, lane.Speed, lane.Volume, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                throw new SpeechEngineException(kind, e);
            }
            if (result.VoiceMissing != voiceMissing || lastFailure.Length > 0)
            {
                voiceMissing = result.VoiceMissing;
                lastFailure = "";
                ui.Post(_ => ShowStatus(), null);
            }
            // 棒読みちゃんは渡したら終わり（鳴らすのも並べるのも棒読みちゃん）
            if (result.Wav is { } wav) await WavPlayer.PlayAsync(wav, ct);
        }, app.Settings.App.QueueMax);
        queue.Failed += e =>
        {
            // 記録には先の種類と HTTP の番号だけ（文・名前・声の名前は書かない）
            var kind = e is SpeechEngineException se ? se.Kind : EngineKind.Windows;
            var inner = e is SpeechEngineException { InnerException: { } i } ? i : e;
            lastFailure = inner is HttpRequestException or TaskCanceledException
                ? "読み上げ先につながりません。起動しているか見てください"
                : "読めなかった発言がありました";
            app.Log.Warn(EngineErrors.Describe(kind, inner));
            ui.Post(_ => ShowStatus(), null);
        };
        var dropLog = new DropLog();
        queue.DroppedChanged += n =>
        {
            // 記録は数だけを1分に1回まで（窓の数は毎回変える）
            if (dropLog.Note(n) is { } line) app.Log.Info(line);
            ui.Post(_ => ShowStatus(), null);
        };
        queue.Start();
        ShowStatus();

        // トレイの手元の操作（§4-4 の1）。止めているかは保存しない（起動したら読む）
        ToolStripMenuItem? pauseItem = null;
        pauseItem = app.AddMenuItem("読み上げを止める", () =>
        {
            if (queue.IsPaused) queue.Resume();
            else queue.Pause();
            pauseItem!.Text = queue.IsPaused ? "読み上げを再開" : "読み上げを止める";
            app.StatusNote = queue.IsPaused ? "止めています" : null;
            app.Log.Info(queue.IsPaused ? "読み上げを止めた" : "読み上げを再開した");
            ShowStatus();
        });
        app.AddMenuItem("いま読んでいるのを飛ばす", queue.Skip);
        app.AddMenuItem("待ちを空にする", () => queue.Clear());

        page.TryRequested = (lane, text) =>
        {
            // まだ保存していない行の値で読む（声を決めて持つ・引き直さない）。待ちの先頭・捨てない。つないでいなくても読む
            if (queue.IsPaused) return SpeechPage.PausedTryText;
            queue.EnqueueFirst(new SpeechItem("try-" + Guid.NewGuid().ToString("N"), text, lane.Main ? null : lane.LaneName, Keep: true) { Voice = lane });
            return "試しに読みます。";
        };
        page.SaveRequested = settings =>
        {
            var ok = app.SaveApp(settings);
            queue.Max = settings.QueueMax;
            triggers?.Apply(settings);
            page.RefreshStates();
            return ok;
        };

        // 購読は本文の要る形（読み上げは中身が要る）。鍵が「数と状態だけ」なら送らない
        var subscriptions = new SubscriptionKeeper(() => scopeWarning.Length > 0 ? null : SpeechTriggers.Subscription, SendSubscribeAsync);

        app.ClientCreated += client =>
        {
            // 写しは土台が作って持つ。アプリは写しを聞く（写しに当ててから流れるので、発言のレーンは直前の lanes.changed まで入った写しで引ける）
            var store = app.Properties!;
            triggers = new SpeechTriggers(store, filter: filter);
            triggers.Filtered += n =>
            {
                // 記録は数だけを1分に1回まで（窓の数は毎回変える）
                if (filterLog.Note(n) is { } line) app.Log.Info(line);
                ShowStatus();
            };
            triggers.Apply(app.Settings.App);
            triggers.Ready += queue.Enqueue;
            triggers.Deleted += ids => queue.Remove(ids);
            store.Changed += change =>
            {
                // レーンを選ぶ欄の一覧は写しから作る（開いている配信・焦点・レーンが変わったとき・切って空にしたとき）
                if (change.What is PropertyNames.All or PropertyNames.Streams or PropertyNames.Focus or PropertyNames.Lanes)
                {
                    page.SetLaneNames(store.LaneNames(), store.HasData);
                }
            };
            subscriptions.Reset();
            client.StatusChanged += status =>
            {
                // 呼び名が届くかは、つないだ鍵で決まる（auth.ok の nickname・古い Pyokomin で無ければ届かないとみなす）。切れている間は分からない
                page.SetNicknameIncluded(status.State == ClientState.Open ? client.Nickname ?? false : null);
                if (status.State != ClientState.Open) return;
                scopeWarning = client.Scope == Scopes.Counts
                    ? "この鍵では本文が届かないので読めません。Pyokomin の設定の「連携」で「コメントの本文まで」の鍵を作ってください"
                    : "";
                ShowStatus();
                if (scopeWarning.Length > 0)
                {
                    app.Log.Warn("鍵が「数と状態だけ」なので読まない");
                    return;
                }
                // 購読は最初に開いたときに送る（つなぎ直しでは、つなぐ部品が resumeFrom を付けて送り直す）。
                // 印は送れてから下ろすので、最初の1回が断られても、次に開いたときにまた送る（SubscriptionKeeper）
                _ = subscriptions.OnStatus(status.State);
            };
        };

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
                app.Log.Warn($"購読できなかった（{e.Code}）");
                return false;
            }
        }
    }

    /// <summary>番地の末尾に / を足して、相対の道を正しくつなぐ</summary>
    private static Uri Base(string address) => new(address.EndsWith('/') ? address : address + "/");
}
