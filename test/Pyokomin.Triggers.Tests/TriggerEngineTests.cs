using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pyokomin.Client;

namespace Pyokomin.Triggers.Tests;

/// <summary>手で進める時計</summary>
internal sealed class ManualTime : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 6, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>イベントを仕様書の形の JSON から作る</summary>
internal static class Ev
{
    private static long _seq;

    public static PyokominEvent Make(string type, string data, string? stream = "v1", bool resent = false, bool test = false)
    {
        var obj = new JsonObject
        {
            ["specVersion"] = "1.1",
            ["eventId"] = "e" + ++_seq,
            ["seq"] = _seq,
            ["type"] = type,
            ["occurredAt"] = "2026-12-06T00:00:00Z",
            ["data"] = JsonNode.Parse(data),
        };
        if (stream is not null) obj["stream"] = new JsonObject { ["videoId"] = stream };
        if (resent) obj["resent"] = true;
        if (test) obj["test"] = new JsonObject { ["scenario"] = "manual", ["step"] = null, ["label"] = "試し" };
        return obj.Deserialize<PyokominEvent>(PyokominJson.Options)!;
    }

    public static PyokominEvent Message(string kind = "normal", string origin = "live", string? membershipType = null,
        bool? firstComment = false, string? channelVisit = null, string lanes = "[]", string stream = "v1", bool resent = false, bool test = false)
    {
        var data = new JsonObject
        {
            ["origin"] = origin,
            ["message"] = new JsonObject
            {
                ["id"] = "m" + _seq,
                ["publishedAt"] = "2026-12-06T00:00:00Z",
                ["kind"] = kind,
                ["segments"] = null,
                ["author"] = new JsonObject { ["channelId"] = null, ["handle"] = null, ["iconUrl"] = null, ["memberBadgeUrl"] = null, ["role"] = "viewer", ["memberMonths"] = null },
                ["superchat"] = null,
                ["sticker"] = null,
                ["membership"] = membershipType is null ? null : new JsonObject { ["type"] = membershipType, ["months"] = null, ["levelName"] = null, ["giftCount"] = null },
            },
            ["marks"] = new JsonObject { ["firstComment"] = firstComment, ["channelVisit"] = channelVisit, ["gapDays"] = null, ["renamed"] = false, ["own"] = false, ["nickname"] = null },
            ["lanes"] = JsonNode.Parse(lanes),
        };
        return Make(EventTypes.ChatMessage, data.ToJsonString(), stream, resent, test);
    }

    public const string Lanes = """{"v1":[{"id":"a-main","name":"すべて","main":true},{"id":"a-sc","name":"スパチャ","main":false},{"id":"a-q","name":"質問","main":false},{"id":"a-q2","name":"質問","main":false}],"v2":[{"id":"b-x","name":"ほか","main":false}]}""";

    public static PyokominEvent Properties(string streamState = "{ }", string lanes = Lanes) => Make(EventTypes.Properties, $$"""
        {"streams":[{"videoId":"v1","title":null,"channel":null},{"videoId":"v2","title":null,"channel":null}],"focus":"v1",
         "version":{"app":"0","specVersion":"1.1"},"lanes":{{lanes}},"streamState":{{streamState}} }
        """, stream: null);

    public static PyokominEvent Youtube(long? viewers, long? likes = null, string stream = "v1") => Make(EventTypes.YoutubeChanged,
        $$"""{"viewers":{{Read(viewers)}},"likes":{{Read(likes)}} }""", stream);

    public static PyokominEvent Comments(int total, string stream = "v1") => Make(EventTypes.CountersChanged, $$"""
        {"comments":{"total":{{total}},"owner":0,"moderator":0,"member":0,"viewer":{{total}},"unknown":0},
         "commenters":{"total":0,"owner":0,"moderator":0,"member":0,"viewer":0,"unknown":0},"firstCommenters":0,
         "superchats":{"count":0,"byCurrency":{ } },"stickers":{"count":0,"byCurrency":{ } },
         "memberships":{"join":0,"milestone":0,"gift":0,"giftReceived":0,"giftsTotal":0},"lanes":{ },"countedFrom":null,"complete":true}
        """, stream);

    public static PyokominEvent StreamsChanged(params string[] ids) => Make(EventTypes.StreamsChanged,
        "{\"streams\":[" + string.Join(",", ids.Select(id => $$"""{"videoId":"{{id}}","title":null,"channel":null}""")) + "]}", stream: null);

    private static string Read(long? v) => v is null ? "null" : $$"""{"value":{{v}},"readAt":"2026-12-06T00:00:00Z"}""";
}

/// <summary>写しと部品をつないだ形（アプリと同じ: 写しにイベントを渡し、部品が当てる）</summary>
internal sealed class Flow
{
    public Flow(TimeProvider? time = null)
    {
        Engine = new TriggerEngine<string>(Store, time ?? new ManualTime());
        Engine.Fired += m => Fired.Add(m);
    }

    public PropertiesStore Store { get; } = new();

    public TriggerEngine<string> Engine { get; }

    public List<TriggerMatch<string>> Fired { get; } = [];

    public Flow With(params TriggerRule<string>[] rules)
    {
        Engine.Rules = rules;
        return this;
    }

    /// <summary>1通渡して、当たった行の Payload（当たらなければ null）</summary>
    public string? Send(PyokominEvent ev)
    {
        var before = Fired.Count;
        Store.Receive(ev);
        Assert.IsLessThanOrEqualTo(before + 1, Fired.Count, "1つのイベントで当てるのは多くても1行");
        return Fired.Count > before ? Fired[^1].Rule.Payload : null;
    }

    public static TriggerRule<string> R(TriggerKind kind, string? lane = null, long threshold = 0, double gap = 1, string? name = null) =>
        new(new Trigger(kind, lane, threshold), name ?? kind.ToString(), gap);
}

[TestClass]
public sealed class TriggerEngineTests
{
    private static TriggerRule<string> R(TriggerKind kind, string? lane = null, long threshold = 0, double gap = 1, string? name = null) =>
        Flow.R(kind, lane, threshold, gap, name);

    [TestMethod]
    public void 発言の種類と印を仕様書の値だけで見分ける()
    {
        var cases = new (TriggerKind Rule, PyokominEvent Hit, PyokominEvent Miss)[]
        {
            (TriggerKind.Superchat, Ev.Message(kind: "superchat"), Ev.Message(kind: "sticker")),
            (TriggerKind.Sticker, Ev.Message(kind: "sticker"), Ev.Message(kind: "superchat")),
            (TriggerKind.Membership, Ev.Message(kind: "membership", membershipType: "join"), Ev.Message(kind: "membership", membershipType: "gift")),
            (TriggerKind.Membership, Ev.Message(kind: "membership", membershipType: "milestone"), Ev.Message(kind: "membership", membershipType: "giftReceived")),
            (TriggerKind.Gift, Ev.Message(kind: "membership", membershipType: "gift"), Ev.Message(kind: "membership", membershipType: "giftReceived")),
            (TriggerKind.FirstComment, Ev.Message(firstComment: true), Ev.Message(firstComment: null)),
            (TriggerKind.ChannelFirst, Ev.Message(channelVisit: "first"), Ev.Message(channelVisit: "returning")),
            (TriggerKind.ChannelReturning, Ev.Message(channelVisit: "returning"), Ev.Message(channelVisit: null)),
        };
        foreach (var (rule, hit, miss) in cases)
        {
            var f = new Flow().With(R(rule));
            Assert.IsNull(f.Send(miss), $"{rule} に合わない");
            Assert.AreEqual(rule.ToString(), f.Send(hit), $"{rule} に合う");
        }
    }

    [TestMethod]
    public void リプレイともらった側のギフトの行では当てない()
    {
        var f = new Flow().With(R(TriggerKind.Superchat, gap: 0), R(TriggerKind.MainLane, gap: 0));
        f.Send(Ev.Properties());
        Assert.IsNull(f.Send(Ev.Message(kind: "superchat", origin: "replay", lanes: """["a-main"]""")));
        Assert.IsNull(f.Send(Ev.Message(kind: "membership", membershipType: "giftReceived", lanes: """["a-main"]""")), "レーンの行でも当てない");
    }

    [TestMethod]
    public void レーンは名前で選び写しのその配信の一覧でIDを引く()
    {
        var f = new Flow().With(R(TriggerKind.Lane, lane: "スパチャ", gap: 0));
        f.Send(Ev.Properties());
        Assert.IsTrue(f.Engine.HasLane("v1", "スパチャ"));
        Assert.IsFalse(f.Engine.HasLane("v2", "スパチャ"));
        Assert.IsFalse(f.Engine.HasLane("v1", "すべて"), "メインは名前では選ばない");
        Assert.IsNull(f.Send(Ev.Message(lanes: """["a-main"]""")));
        Assert.IsNotNull(f.Send(Ev.Message(lanes: """["a-sc"]""")));
        Assert.IsNull(f.Send(Ev.Message(lanes: """["b-x"]""", stream: "v2")), "ほかの配信に同じ名前のレーンが無い");
        f.Send(Ev.Make(EventTypes.LanesChanged, """{"lanes":[{"id":"b-sc","name":"スパチャ","main":false}]}""", "v2"));
        Assert.IsNotNull(f.Send(Ev.Message(lanes: """["b-sc"]""", stream: "v2")), "写しに当てたあとで見分けるので、直前の lanes.changed が効く");
    }

    [TestMethod]
    public void 演出は全部で1つ_共有は自分の物では当てない_配信の始まりと終わり()
    {
        var f = new Flow().With(R(TriggerKind.Effect), R(TriggerKind.ShareArrived), R(TriggerKind.StreamStarted), R(TriggerKind.StreamEnded));
        f.Send(Ev.Properties());
        Assert.AreEqual("Effect", f.Send(Ev.Make(EventTypes.ChatEffect, """{"key":"fx-1","at":"2026-12-06T00:00:00Z","kind":"何でも","raw":null}""")));
        Assert.IsNull(f.Send(Ev.Make(EventTypes.ShareArrived, """{"kind":"file","name":null,"own":true}""")));
        Assert.AreEqual("ShareArrived", f.Send(Ev.Make(EventTypes.ShareArrived, """{"kind":"file","name":null,"own":false}""")));
        Assert.AreEqual("StreamStarted", f.Send(Ev.Make(EventTypes.StreamStarted, """{"startedAt":null}""")));
        Assert.AreEqual("StreamEnded", f.Send(Ev.Make(EventTypes.StreamEnded, "{}")));
    }

    [TestMethod]
    public void 合う行が複数なら一番上だけ_一番上が間の中なら下へ回さない_間が過ぎたらまた当たる()
    {
        var time = new ManualTime();
        var f = new Flow(time).With(R(TriggerKind.Superchat, gap: 2, name: "上"), R(TriggerKind.FirstComment, gap: 0, name: "下"));
        var both = () => Ev.Message(kind: "superchat", firstComment: true);
        Assert.AreEqual("上", f.Send(both()));
        time.Now += TimeSpan.FromSeconds(1);
        Assert.IsNull(f.Send(both()), "一番上が間の中");
        Assert.AreEqual("下", f.Send(Ev.Message(firstComment: true)), "一番上に合わなければ下の行");
        time.Now += TimeSpan.FromSeconds(1);
        Assert.AreEqual("上", f.Send(both()), "間が過ぎた");
    }

    [TestMethod]
    public void 送り直しでは当てない_テストの配信は選べる()
    {
        var f = new Flow().With(R(TriggerKind.Superchat, gap: 0));
        Assert.IsNull(f.Send(Ev.Message(kind: "superchat", resent: true)));
        Assert.IsNotNull(f.Send(Ev.Message(kind: "superchat", test: true)), "既定は当てる");
        f.Engine.IncludeTestStream = false;
        Assert.IsNull(f.Send(Ev.Message(kind: "superchat", test: true)));
        Assert.IsNotNull(f.Send(Ev.Message(kind: "superchat")), "本物の配信は当たる");
    }

    [TestMethod]
    public void しきい_つないだときの値を元にし_超えたときに1回_戻ったらまた_nullは数えない()
    {
        var f = new Flow().With(R(TriggerKind.Viewers, threshold: 100, gap: 0));
        Assert.IsNull(f.Send(Ev.Properties("""{"v1":{"info":null,"counters":null,"youtube":{"viewers":{"value":150,"readAt":"2026-12-06T00:00:00Z"},"likes":null},"pinned":null,"poll":null}}""")), "つないだときに超えていても当てない");
        Assert.IsNull(f.Send(Ev.Youtube(160)), "超えたまま");
        Assert.IsNull(f.Send(Ev.Youtube(100)), "N 以下に戻った");
        Assert.IsNull(f.Send(Ev.Youtube(null)), "null は数えない");
        var hit = f.Send(Ev.Youtube(101));
        Assert.IsNotNull(hit, "null をまたいで、最後に数えた 100 から超えた");
        var change = f.Fired[^1].Change!;
        Assert.AreEqual(PropertyNames.Youtube, change.What);
        Assert.IsNull(f.Send(Ev.Youtube(120)));
    }

    [TestMethod]
    public void しきい_propertiesの値で最後に数えた値を置き直す_そこからnullをまたいでも比べる()
    {
        var f = new Flow().With(R(TriggerKind.Viewers, threshold: 100, gap: 0));
        Assert.IsNull(f.Send(Ev.Properties("""{"v1":{"info":null,"counters":null,"youtube":{"viewers":{"value":100,"readAt":"2026-12-06T00:00:00Z"},"likes":null},"pinned":null,"poll":null}}""")), "置き直すだけで比べない");
        Assert.IsNull(f.Send(Ev.Youtube(null)), "null は数えない");
        Assert.IsNotNull(f.Send(Ev.Youtube(101)), "properties の 100 から、null をまたいで 101 で超えた");
    }

    [TestMethod]
    public void しきい_初めて見えた配信の最初の値は元にするだけ_配信ごと_閉じたら忘れる()
    {
        var f = new Flow().With(R(TriggerKind.Likes, threshold: 10, gap: 0));
        f.Send(Ev.Properties());
        Assert.IsNull(f.Send(Ev.Youtube(null, likes: 50, stream: "v2")), "初めて見えた値");
        Assert.IsNull(f.Send(Ev.Youtube(null, likes: 5, stream: "v3")));
        Assert.IsNotNull(f.Send(Ev.Youtube(null, likes: 11, stream: "v3")), "v3 だけ超えた");
        f.Send(Ev.StreamsChanged("v1", "v2")); // v3 を閉じた
        Assert.IsNull(f.Send(Ev.Youtube(null, likes: 3, stream: "v3")), "また開いた v3 は初めて見えた配信");
        Assert.IsNotNull(f.Send(Ev.Youtube(null, likes: 20, stream: "v3")));
    }

    [TestMethod]
    public void しきい_コメント数はcountersから_1回で2つ超えても当てるのは上の1行()
    {
        var f = new Flow().With(R(TriggerKind.Comments, threshold: 1000, gap: 0, name: "千"), R(TriggerKind.Comments, threshold: 500, gap: 0, name: "五百"));
        f.Send(Ev.Properties());
        Assert.IsNull(f.Send(Ev.Comments(400)), "元の値");
        Assert.AreEqual("千", f.Send(Ev.Comments(1001)));
    }

    [TestMethod]
    public void レーンの並びで先_LaneOrderはその配信のレーンの並びで選ぶ()
    {
        var rules = new[] { R(TriggerKind.Lane, lane: "スパチャ", gap: 0), R(TriggerKind.MainLane, gap: 0) };
        var byRule = new Flow().With(rules);
        byRule.Send(Ev.Properties());
        Assert.AreEqual("Lane", byRule.Send(Ev.Message(lanes: """["a-sc","a-main"]""")), "上の行が勝つ");
        var byLane = new Flow().With(rules);
        byLane.Engine.Order = TriggerOrder.LaneOrder;
        byLane.Send(Ev.Properties());
        Assert.AreEqual("MainLane", byLane.Send(Ev.Message(lanes: """["a-sc","a-main"]""")), "その配信の並びでメインが先");
        Assert.AreEqual("Lane", byLane.Send(Ev.Message(lanes: """["a-sc"]""")));
    }

    [TestMethod]
    public void Allは合った行を全部_レーンの並びの順で1回の知らせ_Firedは出さない()
    {
        var f = new Flow().With(R(TriggerKind.Lane, lane: "スパチャ", gap: 0), R(TriggerKind.MainLane, gap: 0), R(TriggerKind.Superchat, gap: 0));
        f.Engine.Order = TriggerOrder.All;
        var all = new List<IReadOnlyList<TriggerMatch<string>>>();
        f.Engine.FiredAll += all.Add;
        f.Send(Ev.Properties());
        f.Send(Ev.Message(kind: "superchat", lanes: """["a-sc","a-main"]"""));
        Assert.HasCount(1, all, "1つのイベントで1回");
        CollectionAssert.AreEqual(new[] { "MainLane", "Lane", "Superchat" }, all[0].Select(m => m.Rule.Payload).ToArray(), "その配信のレーンの並び → レーンでない行は表の順");
        Assert.IsEmpty(f.Fired, "All のときは Fired を出さない");
        f.Send(Ev.Message(lanes: """["a-q"]"""));
        Assert.HasCount(1, all, "合う行が無ければ知らせない");
    }

    [TestMethod]
    public void Allは間の中の行だけ外す_当てない決まりは同じ1か所()
    {
        var time = new ManualTime();
        var f = new Flow(time).With(R(TriggerKind.MainLane, gap: 10), R(TriggerKind.Lane, lane: "スパチャ", gap: 0));
        f.Engine.Order = TriggerOrder.All;
        var all = new List<IReadOnlyList<TriggerMatch<string>>>();
        f.Engine.FiredAll += all.Add;
        f.Send(Ev.Properties());
        f.Send(Ev.Message(lanes: """["a-main","a-sc"]"""));
        time.Now += TimeSpan.FromSeconds(1);
        f.Send(Ev.Message(lanes: """["a-main","a-sc"]"""));
        Assert.HasCount(2, all);
        CollectionAssert.AreEqual(new[] { "Lane" }, all[1].Select(m => m.Rule.Payload).ToArray(), "メインの行は間の中なので外し、ほかは返す");
        f.Send(Ev.Message(lanes: """["a-sc"]""", resent: true));
        f.Send(Ev.Message(lanes: """["a-sc"]""", origin: "replay"));
        Assert.HasCount(2, all, "送り直しとリプレイでは当てない");
    }

    [TestMethod]
    public void 並べ方の取り違えは投げる_ほかの並べ方ではFiredAllが出ない()
    {
        var f = new Flow().With(R(TriggerKind.MainLane, gap: 0));
        var all = 0;
        f.Engine.FiredAll += _ => all++;
        f.Send(Ev.Properties());
        Assert.AreEqual("MainLane", f.Send(Ev.Message(lanes: """["a-main"]""")));
        Assert.AreEqual(0, all, "RuleOrder では FiredAll を出さない");
        Assert.ThrowsExactly<InvalidOperationException>(() => f.Engine.EvaluateAll(Ev.Message(lanes: """["a-main"]""")));
        f.Engine.Order = TriggerOrder.All;
        Assert.ThrowsExactly<InvalidOperationException>(() => f.Engine.Evaluate(Ev.Message(lanes: """["a-main"]""")));
    }

    [TestMethod]
    public void 読み上げの形_間0の同じレーンの発言は続けて当たる_同じ名前のレーンは並びで先()
    {
        var f = new Flow().With(R(TriggerKind.Lane, lane: "質問", gap: 0));
        f.Engine.Order = TriggerOrder.LaneOrder;
        f.Send(Ev.Properties());
        Assert.IsNotNull(f.Send(Ev.Message(lanes: """["a-q"]""")));
        Assert.IsNotNull(f.Send(Ev.Message(lanes: """["a-q"]""")), "続けても読む");
        Assert.IsNotNull(f.Send(Ev.Message(lanes: """["a-q2"]""")), "同じ名前の2つ目のレーン");
        Assert.HasCount(3, f.Fired);
    }

    private static PyokominEvent WithTestStream() => Ev.Make(EventTypes.Properties, """
        {"streams":[{"videoId":"v1","title":null,"channel":null},{"videoId":"test-x","title":null,"channel":null}],"focus":"v1",
         "version":{"app":"0","specVersion":"1.1"},"lanes":{ },
         "streamState":{"v1":{"info":null,"counters":null,"youtube":{"viewers":{"value":50,"readAt":"2026-12-06T00:00:00Z"},"likes":null},"pinned":null,"poll":null} } }
        """, stream: null);

    [TestMethod]
    public void テストの配信が開いている間はテストの配信だけ_閉じたら戻る()
    {
        var f = new Flow().With(R(TriggerKind.Superchat, gap: 0), R(TriggerKind.Viewers, threshold: 100, gap: 0));
        f.Send(WithTestStream());
        Assert.IsNull(f.Send(Ev.Message(kind: "superchat", stream: "v1")), "本物の配信の発言では当てない");
        Assert.IsNull(f.Send(Ev.Youtube(150, stream: "v1")), "本物の配信の数の変化でも当てない");
        Assert.AreEqual("Superchat", f.Send(Ev.Message(kind: "superchat", stream: "test-x", test: true)), "テストの配信では当てる");
        f.Send(Ev.StreamsChanged("v1")); // テストの配信を閉じた
        Assert.AreEqual("Superchat", f.Send(Ev.Message(kind: "superchat", stream: "v1")), "閉じたら本物の配信でも当てる");
    }

    [TestMethod]
    public void テストの配信の見分けはinfoのtestでも_選びを外せば両方で当てる()
    {
        var f = new Flow().With(R(TriggerKind.Superchat, gap: 0));
        f.Send(Ev.Properties());
        f.Send(Ev.Make(EventTypes.InfoChanged, """{"title":null,"channel":null,"kind":"live","premiere":false,"startedAt":null,"own":false,"restriction":null,"test":true}""", "v2"));
        Assert.IsNull(f.Send(Ev.Message(kind: "superchat", stream: "v1")), "info.test の配信が開いている間は、ほかの配信で当てない");
        Assert.IsNotNull(f.Send(Ev.Message(kind: "superchat", stream: "v2")), "info.test の配信は当てる");

        var both = new Flow().With(R(TriggerKind.Superchat, gap: 0));
        both.Engine.TestStreamOnlyWhileOpen = false;
        both.Send(WithTestStream());
        Assert.IsNotNull(both.Send(Ev.Message(kind: "superchat", stream: "v1")), "選びを外せば、テストの配信が開いていても本物の配信で当てる");
        Assert.IsNotNull(both.Send(Ev.Message(kind: "superchat", stream: "test-x", test: true)));
    }

    [TestMethod]
    public void 購読はきっかけに要る種類だけ_liveだけ()
    {
        Assert.IsNull(TriggerEngine<string>.SubscriptionFor([new Trigger(TriggerKind.StreamStarted), new Trigger(TriggerKind.Viewers)], light: true), "誰にでも届く種類だけなら購読しない");
        var o = TriggerEngine<string>.SubscriptionFor([new Trigger(TriggerKind.Lane, "a"), new Trigger(TriggerKind.Effect), new Trigger(TriggerKind.ShareArrived)], light: true)!;
        CollectionAssert.AreEqual(new[] { EventTypes.ChatMessage, EventTypes.ChatEffect, EventTypes.ShareArrived }, o.Types!.ToArray());
        CollectionAssert.AreEqual(new[] { "live" }, o.Origins!.ToArray());
        Assert.IsTrue(o.Light);
        Assert.IsNull(TriggerEngine<string>.SubscriptionFor([new Trigger(TriggerKind.MainLane)], light: false)!.Light, "本文が要るときは軽い形にしない");
    }

    [TestMethod]
    public void 対応表を替えると間の覚えを捨てる()
    {
        var f = new Flow().With(R(TriggerKind.Superchat, gap: 60));
        Assert.IsNotNull(f.Send(Ev.Message(kind: "superchat")));
        Assert.IsNull(f.Send(Ev.Message(kind: "superchat")));
        f.Engine.Rules = [.. f.Engine.Rules];
        Assert.IsNotNull(f.Send(Ev.Message(kind: "superchat")));
    }

    [TestMethod]
    public async Task 仮のサーバーの発言から当てる_数と状態だけの鍵でも動く()
    {
        var server = new FakeServer.FakeServer(new FakeServer.FakeServerOptions { Port = 0, Scenario = false });
        await server.StartAsync();
        await using var client = new PyokominClient(new PyokominClientOptions { Url = server.Url, Token = FakeServer.FakeServer.FakeToken("counts") });
        var store = new PropertiesStore(client);
        var engine = new TriggerEngine<string>(store, new ManualTime()) { Rules = [R(TriggerKind.Superchat, gap: 0)] };
        var fired = new ConcurrentQueue<TriggerMatch<string>>();
        var seen = new ConcurrentQueue<string>();
        engine.Fired += fired.Enqueue;
        store.EventReceived += ev => seen.Enqueue(ev.Type);
        client.Connect();
        await WaitUntil(() => store.HasData);
        await client.SubscribeAsync(TriggerEngine<string>.SubscriptionFor(engine.Rules.Select(r => r.When), light: true)!);
        server.PublishMessage("normal");
        server.PublishMessage("superchat");
        await WaitUntil(() => seen.Count(t => t == EventTypes.ChatMessage) >= 2);
        Assert.HasCount(1, fired);
        await server.DisposeAsync();
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var end = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > end) throw new TimeoutException();
            await Task.Delay(20);
        }
    }
}
