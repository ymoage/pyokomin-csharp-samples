using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using Pyokomin.FakeServer;
using Server = Pyokomin.FakeServer.FakeServer;

namespace Pyokomin.Client.Tests;

/// <summary>つなぐ部品を仮のサーバー相手に（仕様書 §3〜§14）</summary>
[TestClass]
public sealed class ClientTests
{
    // ---- 名乗り（§3） ----

    [TestMethod]
    public async Task 名乗り_通るとOpenと見せる範囲とプロパティの全部が届く()
    {
        await using var h = await Harness.CreateAsync();
        await h.ConnectAsync();
        Assert.AreEqual(Scopes.Text, h.Client.Scope);
        Assert.IsFalse(h.Client.Nickname);
        var props = h.OfType(EventTypes.Properties).Single().GetData<Properties>();
        Assert.AreEqual("1.1", props.Version.SpecVersion);
        Assert.AreEqual(Server.MainVideoId, props.Focus);
        Assert.AreEqual("すべて", props.Lanes[Server.MainVideoId].Single(l => l.Main).Name);
        Assert.AreEqual("upcoming", props.StreamState[Server.MainVideoId].Info!.Kind);
    }

    [TestMethod]
    public async Task 名乗り_やり取りの記録に秘密も印も出さない()
    {
        await using var h = await Harness.CreateAsync();
        await h.ConnectAsync();
        var token = Server.FakeToken("text");
        var secretPart = token.Split('.')[2];
        var auth = h.Raw.Single(r => r.Outgoing && r.Text.Contains("\"auth\"", StringComparison.Ordinal));
        Assert.Contains("（伏せた）", auth.Text);
        Assert.IsFalse(h.Raw.Any(r => r.Text.Contains(secretPart, StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task 名乗り_秘密が違うと4401で止まりつなぎ直さない()
    {
        var wrong = "pyk1.fedcba9876543210." + System.Buffers.Text.Base64Url.EncodeToString(new byte[32]);
        await using var h = await Harness.CreateAsync(token: wrong);
        h.Client.Connect();
        await Harness.WaitUntil(() => h.Client.State == ClientState.Stopped);
        var stopped = h.Statuses.Last();
        Assert.AreEqual(4401, stopped.Code);
        Assert.Contains("鍵が違う", stopped.Reason!);
        await Task.Delay(300);
        Assert.AreEqual(1, h.Statuses.Count(s => s.State == ClientState.Connecting));
    }

    [TestMethod]
    public async Task 名乗り_鍵を取り消すと4409で止まる()
    {
        await using var h = await Harness.CreateAsync();
        await h.ConnectAsync();
        h.Server.Revoke("fedcba9876543210");
        await Harness.WaitUntil(() => h.Client.State == ClientState.Stopped);
        Assert.AreEqual(4409, h.Statuses.Last().Code);
    }

    [TestMethod]
    public async Task 名乗り_形の違う鍵ではつながずに止まる()
    {
        await using var h = await Harness.CreateAsync(token: "これは鍵ではない");
        h.Client.Connect();
        Assert.AreEqual(ClientState.Stopped, h.Client.State);
        Assert.IsFalse(h.Statuses.Any(s => s.State == ClientState.Connecting));
    }

    [TestMethod]
    public async Task 名乗り_呼び名を含める鍵ではnicknameが届く()
    {
        await using var withNick = await Harness.CreateAsync(token: Server.FakeToken("text", nickname: true));
        await withNick.ConnectAsync();
        Assert.IsTrue(withNick.Client.Nickname);
        await withNick.Client.SubscribeAsync(new SubscribeOptions());
        await using var without = await Harness.CreateAsync();
        await without.ConnectAsync();
        await without.Client.SubscribeAsync(new SubscribeOptions());

        // 呼び名は @hoshi にだけ付いている。8 人に1回なので 8 件流す（2つのサーバーは別々）
        for (var i = 0; i < 8; i++)
        {
            withNick.Server.PublishMessage();
            without.Server.PublishMessage();
        }
        await Harness.WaitUntil(() => withNick.OfType(EventTypes.ChatMessage).Count() == 8 && without.OfType(EventTypes.ChatMessage).Count() == 8);
        var a = withNick.OfType(EventTypes.ChatMessage).Select(e => e.GetData<ChatMessageData>()).Single(m => m.Message.Author.Handle == "@hoshi");
        Assert.AreEqual("ほしさん", a.Marks.Nickname);
        Assert.IsTrue(without.OfType(EventTypes.ChatMessage).All(e => e.GetData<ChatMessageData>().Marks.Nickname is null));
    }

    // ---- 頼みと返事（§4-3） ----

    [TestMethod]
    public async Task 頼み_idとreplyToで結ぶ_知らない頼みはunsupportedで線は切れない()
    {
        await using var h = await Harness.CreateAsync();
        await h.ConnectAsync();
        var ex = await Assert.ThrowsExactlyAsync<PyokominRequestException>(() => h.Client.RequestAsync("nothing.here"));
        Assert.AreEqual("unsupported", ex.Code);
        Assert.AreEqual(ClientState.Open, h.Client.State);

        // 返事は頼んだ順とは限らない。いくつも並べて、それぞれが自分の返事を受け取る
        var history = h.Client.GetHistoryAsync(Server.MainVideoId, limit: 3);
        var props = h.Client.GetPropertiesAsync();
        var page = await history;
        Assert.HasCount(3, page.Messages);
        Assert.AreEqual(Server.MainVideoId, (await props).Focus);
        var ids = h.Raw.Where(r => r.Outgoing && r.Text.StartsWith("{\"id\":", StringComparison.Ordinal)).Select(r => r.Text[7..r.Text.IndexOf('"', 7)]).ToList();
        Assert.AreEqual(ids.Count, ids.Distinct().Count());
    }

    [TestMethod]
    public async Task 頼み_つながっていなければnotOpen()
    {
        await using var h = await Harness.CreateAsync();
        var ex = await Assert.ThrowsExactlyAsync<PyokominRequestException>(() => h.Client.GetPropertiesAsync());
        Assert.AreEqual("notOpen", ex.Code);
    }

    // ---- 回数の上限（§11） ----

    [TestMethod]
    public async Task 回数の上限_12回続けてもrateLimitedにならず_上限を超えた分は窓が空くまで待って送る()
    {
        var window = TimeSpan.FromMilliseconds(600);
        await using var h = await Harness.CreateAsync(
            serverOptions: new FakeServerOptions { RateWindow = window },
            clientOptions: o => o with { RateWindow = window });
        await h.ConnectAsync();
        var sw = Stopwatch.StartNew();
        var all = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => h.Client.GetPropertiesAsync()));
        Assert.HasCount(12, all);
        Assert.IsGreaterThanOrEqualTo(window.TotalMilliseconds - 50, sw.Elapsed.TotalMilliseconds);
    }

    [TestMethod]
    public async Task 回数の上限_部品が守らなければサーバーはrateLimitedで断る()
    {
        // 部品の上限を緩め、サーバーの上限（10 回）だけが効くようにする
        await using var h = await Harness.CreateAsync(clientOptions: o => o with { MaxRequests = 100 });
        await h.ConnectAsync();
        var results = await Task.WhenAll(Enumerable.Range(0, 11).Select(async _ =>
        {
            try
            {
                await h.Client.GetPropertiesAsync();
                return "ok";
            }
            catch (PyokominRequestException e)
            {
                return e.Code;
            }
        }));
        Assert.AreEqual(10, results.Count(r => r == "ok"));
        Assert.AreEqual(1, results.Count(r => r == "rateLimited"));
    }

    // ---- 購読（§6）と軽い形（§6-1） ----

    [TestMethod]
    public async Task 購読_するまで発言は届かず_したら届き最後のeventIdを覚え_kindsで絞れる()
    {
        await using var h = await Harness.CreateAsync();
        await h.ConnectAsync();
        h.Server.PublishMessage();
        await Task.Delay(200);
        Assert.IsFalse(h.OfType(EventTypes.ChatMessage).Any());

        var reply = await h.Client.SubscribeAsync(new SubscribeOptions { Kinds = [MessageKinds.Superchat] });
        Assert.IsNotNull(reply);
        Assert.IsNull(reply.Resume);
        h.Server.PublishMessage();
        var sc = h.Server.PublishMessage(MessageKinds.Superchat);
        await Harness.WaitUntil(() => h.OfType(EventTypes.ChatMessage).Any());
        await Task.Delay(100);
        var got = h.OfType(EventTypes.ChatMessage).Single().GetData<ChatMessageData>();
        Assert.AreEqual(MessageKinds.Superchat, got.Message.Kind);
        Assert.AreEqual(500m, got.Message.Superchat!.Value);
        Assert.AreEqual(sc["eventId"]!.GetValue<string>(), h.Client.LastEventId);
    }

    [TestMethod]
    public async Task 購読_openの聞き手の中で購読しても_最初の接続で1回_つなぎ直しで1回だけ出る()
    {
        await using var h = await Harness.CreateAsync();
        var first = 1;
        h.Client.StatusChanged += s =>
        {
            if (s.State == ClientState.Open && Interlocked.Exchange(ref first, 0) == 1) _ = h.Client.SubscribeAsync(new SubscribeOptions());
        };
        await h.ConnectAsync();
        await Harness.WaitUntil(() => h.Raw.Count(IsSubscribe) == 1);
        await Task.Delay(100);
        Assert.AreEqual(1, h.Raw.Count(IsSubscribe), "最初の接続では1回");
        Assert.DoesNotContain("resumeFrom", h.Raw.Single(IsSubscribe).Text);
        h.Server.PublishMessage();
        await Harness.WaitUntil(() => h.Client.LastEventId is not null);

        h.Server.DropAll(4000);
        await Harness.WaitUntil(() => h.Raw.Count(IsSubscribe) >= 2);
        await Task.Delay(100);
        Assert.AreEqual(2, h.Raw.Count(IsSubscribe), "つなぎ直しで1回");
        Assert.Contains("resumeFrom", h.Raw.Where(IsSubscribe).Last().Text);

        static bool IsSubscribe(RawMessage r) => r.Outgoing && r.Text.Contains("\"type\":\"subscribe\"", StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task 軽い形_数と状態だけの鍵では本文と名前が無い()
    {
        await using var h = await Harness.CreateAsync(token: Server.FakeToken("counts"));
        await h.ConnectAsync();
        Assert.AreEqual(Scopes.Counts, h.Client.Scope);
        await h.Client.SubscribeAsync(new SubscribeOptions());
        for (var i = 0; i < 8; i++) h.Server.PublishMessage();
        await Harness.WaitUntil(() => h.OfType(EventTypes.ChatMessage).Count() == 8);
        foreach (var m in h.OfType(EventTypes.ChatMessage).Select(e => e.GetData<ChatMessageData>()))
        {
            Assert.IsNull(m.Message.Segments);
            Assert.IsNull(m.Message.Author.Handle);
            Assert.IsNull(m.Message.Author.ChannelId);
            Assert.IsNull(m.Marks.Nickname);
            Assert.IsFalse(string.IsNullOrEmpty(m.Message.Author.Role));
        }
    }

    // ---- つなぎ直しと取りこぼし（§8） ----

    [TestMethod]
    public async Task つなぎ直し_切れたら間を空けてつなぎ直し_続きからで抜けた分がresentで届く()
    {
        await using var h = await Harness.CreateAsync();
        await h.ConnectAsync();
        await h.Client.SubscribeAsync(new SubscribeOptions());
        h.Server.PublishMessage();
        await Harness.WaitUntil(() => h.OfType(EventTypes.ChatMessage).Count() == 1);

        h.Server.DropAll(4000);
        await Harness.WaitUntil(() => h.Client.State != ClientState.Open);
        var missed = Enumerable.Range(0, 3).Select(_ => h.Server.PublishMessage()["eventId"]!.GetValue<string>()).ToList();

        await Harness.WaitUntil(() => h.Resumes.Contains("ok"));
        await Harness.WaitUntil(() => h.Events.Count(e => e.Resent == true) == 3);
        CollectionAssert.AreEqual(missed, h.Events.Where(e => e.Resent == true).Select(e => e.EventId).ToList());
        var waiting = h.Statuses.First(s => s.State == ClientState.Waiting);
        Assert.AreEqual(4000, waiting.Code);
        Assert.Contains("口を閉じました", waiting.Reason!);
    }

    [TestMethod]
    public async Task つなぎ直し_続きからの窓に無ければgapを知らせる()
    {
        await using var h = await Harness.CreateAsync();
        await h.ConnectAsync();
        await h.Client.SubscribeAsync(new SubscribeOptions());
        h.Server.PublishMessage();
        await Harness.WaitUntil(() => h.OfType(EventTypes.ChatMessage).Any());
        h.Server.ForgetKept();
        h.Server.DropAll(4000);
        await Harness.WaitUntil(() => h.Resumes.Contains("gap"));
    }

    [TestMethod]
    public async Task 仮のサーバーの筋書きは配信が終わったら間をおいて新しい配信でくり返す()
    {
        // 時計で回る筋書きを手で進める（1歩 = 1 秒）
        await using var quiet = new Server(new FakeServerOptions { Port = 0, Scenario = false });
        for (var i = 0; i < Server.CycleEndTick; i++) quiet.Tick();
        Assert.AreEqual(Server.MainVideoId, quiet.CurrentVideoId, "終わった直後はまだ同じ配信");
        for (var i = 0; i < Server.CycleGapTicks; i++) quiet.Tick();
        Assert.AreEqual("sampleVideo02", quiet.CurrentVideoId, "間をおいて次の配信");

        // つないでいる線には、前の配信が外れて新しい配信が入り、焦点とレーンが届く。数はその配信の始まりから
        await using var h = await Harness.CreateAsync();
        await h.ConnectAsync();
        await h.Client.SubscribeAsync(new SubscribeOptions());
        h.Server.PublishMessage();
        await Harness.WaitUntil(() => h.OfType(EventTypes.ChatMessage).Any());
        h.Server.NextCycle();
        var next = h.Server.CurrentVideoId;
        Assert.AreNotEqual(Server.MainVideoId, next);
        await Harness.WaitUntil(() => h.OfType(EventTypes.LanesChanged).Any(e => e.Stream?.VideoId == next));
        var streams = h.OfType(EventTypes.StreamsChanged).Last().GetData<StreamsChangedData>().Streams.Select(s => s.VideoId).ToArray();
        CollectionAssert.AreEqual(new[] { next }, streams);
        Assert.AreEqual(next, h.OfType(EventTypes.FocusChanged).Last().GetData<FocusChangedData>().VideoId);
        h.Server.PublishMessage();
        await Harness.WaitUntil(() => h.OfType(EventTypes.ChatMessage).Any(e => e.Stream?.VideoId == next));
        var props = await h.Client.GetPropertiesAsync();
        Assert.AreEqual(next, props.Focus);
        Assert.IsFalse(props.StreamState.ContainsKey(Server.MainVideoId), "前の配信は閉じた");
        Assert.AreEqual(1, props.StreamState[next].Counters!.Comments.Total, "数はその配信の始まりから");
    }

    [TestMethod]
    public async Task つなぎ直し_最後がつないだときのプロパティでも続きからになる()
    {
        // つないだあと何も届かないまま切れると、最後の eventId はその線だけの properties（仕様書 §8）
        await using var h = await Harness.CreateAsync();
        await h.ConnectAsync();
        await h.Client.SubscribeAsync(new SubscribeOptions());
        Assert.AreEqual(EventTypes.Properties, h.Events.Last().Type);
        h.Server.DropAll(4000);
        await Harness.WaitUntil(() => h.Resumes.Contains("ok"));
        Assert.IsFalse(h.Resumes.Contains("gap"));
    }

    [TestMethod]
    public async Task つなぎ直し_購読の返事が形の外れた物でも投げっぱなしにせず知らせて続ける()
    {
        await using var h = await Harness.CreateAsync();
        await h.ConnectAsync();
        await h.Client.SubscribeAsync(new SubscribeOptions());
        h.Server.PublishMessage();
        await Harness.WaitUntil(() => h.OfType(EventTypes.ChatMessage).Any());
        h.Server.BreakNextResumeReply();
        h.Server.DropAll(4000);
        await Harness.WaitUntil(() => h.Failures.Any(e => e is System.Text.Json.JsonException));
        // 部品は止まらない: 購読は生きていて発言が届き、次のつなぎ直しでは続きからに戻る
        var before = h.OfType(EventTypes.ChatMessage).Count();
        h.Server.PublishMessage();
        await Harness.WaitUntil(() => h.OfType(EventTypes.ChatMessage).Count() > before);
        h.Server.DropAll(4000);
        await Harness.WaitUntil(() => h.Resumes.Contains("ok"));
        Assert.AreEqual(ClientState.Open, h.Client.State);
    }

    [TestMethod]
    public async Task つなぎ直し_間は倍ずつ延ばし上限で止める()
    {
        // 誰も待っていない番号へ
        var free = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        free.Start();
        var port = ((System.Net.IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();
        await using var client = new PyokominClient(new PyokominClientOptions
        {
            Url = new Uri($"ws://127.0.0.1:{port}/api/v1/events"),
            Token = Server.FakeToken(),
            RetryFirst = TimeSpan.FromMilliseconds(30),
            RetryMax = TimeSpan.FromMilliseconds(120),
        });
        var waits = new System.Collections.Concurrent.ConcurrentQueue<ClientStatus>();
        client.StatusChanged += s =>
        {
            if (s.State == ClientState.Waiting) waits.Enqueue(s);
        };
        client.Connect();
        await Harness.WaitUntil(() => waits.Count >= 4);
        await client.CloseAsync();
        CollectionAssert.AreEqual(new[] { 30, 60, 120, 120 }, waits.Take(4).Select(s => (int)s.RetryIn!.Value.TotalMilliseconds).ToArray());
        Assert.AreEqual(0, waits.First().Code);
        Assert.Contains("つなげませんでした", waits.First().Reason!);
    }

    [TestMethod]
    public async Task 取りこぼし_droppedが付いたイベントが届いたら知らせる()
    {
        await using var h = await Harness.CreateAsync();
        await h.ConnectAsync();
        await h.Client.SubscribeAsync(new SubscribeOptions());
        h.Server.SimulateDrops(3);
        for (var i = 0; i < 4; i++) h.Server.PublishMessage();
        await Harness.WaitUntil(() => h.Drops.Contains(3));
        var ev = h.OfType(EventTypes.ChatMessage).Single();
        Assert.AreEqual(3, ev.Dropped);
    }

    // ---- 履歴（§9） ----

    [TestMethod]
    public async Task 履歴_いちばん新しい所から古い順のページ_nextで前へ_最後はnull()
    {
        await using var h = await Harness.CreateAsync();
        await h.ConnectAsync();
        var first = await h.Client.GetHistoryAsync(Server.MainVideoId);
        Assert.HasCount(100, first.Messages);
        Assert.AreEqual("record", first.Source);
        Assert.IsNotNull(first.CountedFrom);
        Assert.IsTrue(first.Messages.Zip(first.Messages.Skip(1)).All(p => p.First.Message.PublishedAt <= p.Second.Message.PublishedAt));
        Assert.IsNotNull(first.Next);

        var second = await h.Client.GetHistoryAsync(Server.MainVideoId, first.Next);
        Assert.HasCount(50, second.Messages);
        Assert.IsNull(second.Next);
        Assert.IsLessThan(first.Messages[0].Message.PublishedAt, second.Messages[^1].Message.PublishedAt);
        Assert.AreEqual(first.CountedFrom, second.CountedFrom);
    }

    [TestMethod]
    public async Task 履歴_開いていない配信はunknownStream_読めない印はbadCursor()
    {
        await using var h = await Harness.CreateAsync();
        await h.ConnectAsync();
        var a = await Assert.ThrowsExactlyAsync<PyokominRequestException>(() => h.Client.GetHistoryAsync("notOpenVideo"));
        Assert.AreEqual("unknownStream", a.Code);
        var b = await Assert.ThrowsExactlyAsync<PyokominRequestException>(() => h.Client.GetHistoryAsync(Server.MainVideoId, "zzz"));
        Assert.AreEqual("badCursor", b.Code);
    }

    // ---- 互換（§12） ----

    [TestMethod]
    public async Task 互換_知らない種類と知らない欄と知らない値は無視して落ちない()
    {
        await using var h = await Harness.CreateAsync();
        await h.ConnectAsync();
        await h.Client.SubscribeAsync(new SubscribeOptions());
        var typed = new List<ChatMessageData>();
        var failures = new List<Exception>();
        h.Client.HandlerFailed += failures.Add;
        using var _ = h.Client.On<ChatMessageData>(EventTypes.ChatMessage, (_, m) => typed.Add(m));
        h.Server.PublishUnknown();
        h.Server.PublishMessage();
        await Harness.WaitUntil(() => typed.Count == 2);
        Assert.IsTrue(h.Events.Any(e => e.Type == "future.thing"));
        Assert.AreEqual("futureKind", typed[0].Message.Kind);
        Assert.IsEmpty(failures);
        Assert.AreEqual(ClientState.Open, h.Client.State);
    }

    [TestMethod]
    public async Task 聞き手_Disposeで外れ_聞き手の例外で部品は止まらない()
    {
        await using var h = await Harness.CreateAsync();
        await h.ConnectAsync();
        await h.Client.SubscribeAsync(new SubscribeOptions());
        var count = 0;
        var failures = 0;
        h.Client.HandlerFailed += _ => Interlocked.Increment(ref failures);
        using var thrower = h.Client.On(EventTypes.ChatMessage, _ => throw new InvalidOperationException("試し"));
        var counter = h.Client.On(EventTypes.ChatMessage, _ => Interlocked.Increment(ref count));
        h.Server.PublishMessage();
        await Harness.WaitUntil(() => count == 1 && failures == 1);
        counter.Dispose();
        h.Server.PublishMessage();
        await Harness.WaitUntil(() => h.OfType(EventTypes.ChatMessage).Count() == 2);
        Assert.AreEqual(1, count);
    }

    // ---- テストモード（§14） ----

    [TestMethod]
    public async Task テストモード_外枠のtestと配信のinfo_testを読める()
    {
        await using var h = await Harness.CreateAsync();
        await h.ConnectAsync();
        await h.Client.SubscribeAsync(new SubscribeOptions());
        h.Server.StartTestMode();
        h.Server.PublishTestMessage("basic", 5, "消された発言");
        h.Server.PublishTestMessage();
        await Harness.WaitUntil(() => h.OfType(EventTypes.ChatMessage).Count() == 2);

        var msgs = h.OfType(EventTypes.ChatMessage).ToList();
        Assert.IsTrue(msgs.All(e => e.IsTest && e.Stream!.VideoId == Server.TestVideoId));
        Assert.AreEqual(new TestMark("basic", 5, "消された発言"), msgs[0].Test);
        Assert.AreEqual("manual", msgs[1].Test!.Scenario);
        Assert.IsNull(msgs[1].Test!.Step);

        var streams = h.OfType(EventTypes.StreamsChanged).Last().GetData<StreamsChangedData>();
        Assert.IsTrue(streams.Streams.Any(s => s.VideoId == Server.TestVideoId));
        var props = await h.Client.GetPropertiesAsync();
        Assert.IsTrue(props.StreamState[Server.TestVideoId].Info!.Test);
        Assert.IsNull(props.StreamState[Server.MainVideoId].Info!.Test);

        // 本物の配信のイベントには test が付かない
        h.Server.PublishMessage();
        await Harness.WaitUntil(() => h.OfType(EventTypes.ChatMessage).Count() == 3);
        Assert.IsFalse(h.OfType(EventTypes.ChatMessage).Last().IsTest);
    }

    // ---- 切る ----

    [TestMethod]
    public async Task 切る_返事を待っている頼みはclosedで終わりつなぎ直さない()
    {
        await using var h = await Harness.CreateAsync();
        await h.ConnectAsync();
        await h.Client.CloseAsync();
        Assert.AreEqual(ClientState.Closed, h.Client.State);
        await Task.Delay(200);
        Assert.AreEqual(1, h.Statuses.Count(s => s.State == ClientState.Connecting));
    }

    // ---- 仮のサーバーそのもの（§10） ----

    [TestMethod]
    public async Task 仮のサーバー_名乗りの前に別の物4400_名乗らない4408_4KBを超える4413()
    {
        await using var server = new Server(new FakeServerOptions { Port = 0, Scenario = false, AuthTimeout = TimeSpan.FromMilliseconds(300) });
        await server.StartAsync();

        Assert.AreEqual(4400, await CloseCodeAfter(server.Url, "{\"id\":\"x\",\"type\":\"properties.get\"}"));
        Assert.AreEqual(4408, await CloseCodeAfter(server.Url, null));
        Assert.AreEqual(4413, await CloseCodeAfter(server.Url, "{\"type\":\"auth\",\"keyId\":\"" + new string('a', 5000) + "\"}"));
    }

    [TestMethod]
    public async Task 仮のサーバー_名乗りの失敗が続くと429で断る()
    {
        await using var server = new Server(new FakeServerOptions { Port = 0, Scenario = false, MaxAuthFailuresPerMinute = 2 });
        await server.StartAsync();
        const string bad = "{\"type\":\"auth\",\"keyId\":\"nope\",\"signature\":\"x\"}";
        Assert.AreEqual(4401, await CloseCodeAfter(server.Url, bad));
        Assert.AreEqual(4401, await CloseCodeAfter(server.Url, bad));

        await using var client = new PyokominClient(new PyokominClientOptions { Url = server.Url, Token = Server.FakeToken(), RetryFirst = TimeSpan.FromSeconds(5) });
        var statuses = new System.Collections.Concurrent.ConcurrentQueue<ClientStatus>();
        client.StatusChanged += statuses.Enqueue;
        client.Connect();
        await Harness.WaitUntil(() => statuses.Any(s => s.State == ClientState.Waiting));
        Assert.Contains("名乗りの失敗が続いた", statuses.First(s => s.State == ClientState.Waiting).Reason!);
    }

    /// <summary>素の WebSocket でつなぎ、text を送って（null なら何もせず）閉じる番号を返す</summary>
    private static async Task<int> CloseCodeAfter(Uri url, string? text)
    {
        using var ws = new ClientWebSocket();
        using var timeout = new CancellationTokenSource(Harness.Timeout);
        await ws.ConnectAsync(url, timeout.Token);
        if (text is not null) await ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, timeout.Token);
        var buf = new byte[8192];
        while (true)
        {
            var r = await ws.ReceiveAsync(buf, timeout.Token);
            if (r.MessageType == WebSocketMessageType.Close) return (int)ws.CloseStatus!.Value;
        }
    }
}
