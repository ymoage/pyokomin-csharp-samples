using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pyokomin.Client.Tests;

/// <summary>プロパティの写し（解説 docs/events-and-properties.md）</summary>
[TestClass]
public sealed class PropertiesStoreTests
{
    private static long _seq;

    internal static PyokominEvent Ev(string type, string data, string? stream = null, bool resent = false)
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
        return obj.Deserialize<PyokominEvent>(PyokominJson.Options)!;
    }

    internal static string LanesJson(params (string Id, string Name, bool Main)[] lanes) =>
        "[" + string.Join(",", lanes.Select(l => $$"""{"id":"{{l.Id}}","name":"{{l.Name}}","main":{{(l.Main ? "true" : "false")}}}""")) + "]";

    private const string Info = """{"title":"題","channel":null,"kind":"upcoming","premiere":false,"startedAt":null,"own":false,"restriction":null}""";

    internal static PyokominEvent Properties(string? focus, params (string VideoId, string Lanes)[] streams) => Ev(EventTypes.Properties, $$"""
        {"streams":[{{string.Join(",", streams.Select(s => $$"""{"videoId":"{{s.VideoId}}","title":null,"channel":null}"""))}}],
         "focus":{{(focus is null ? "null" : $"\"{focus}\"")}},
         "version":{"app":"0","specVersion":"1.1"},
         "lanes":{ {{string.Join(",", streams.Select(s => $"\"{s.VideoId}\":{s.Lanes}"))}} },
         "streamState":{ {{string.Join(",", streams.Select(s => $$"""
           "{{s.VideoId}}":{"info":{{Info}},"counters":null,"youtube":{"viewers":{"value":100,"readAt":"2026-12-06T00:00:00Z"},"likes":null},"pinned":null,"poll":null}
           """))}} } }
        """);

    private static (PropertiesStore Store, List<PropertyChange> Changes) Make()
    {
        var store = new PropertiesStore();
        var changes = new List<PropertyChange>();
        store.Changed += changes.Add;
        return (store, changes);
    }

    [TestMethod]
    public void propertiesで全部をそろえallで知らせる()
    {
        var (s, changes) = Make();
        Assert.IsFalse(s.HasData);
        Assert.IsNull(s.Snapshot());
        var props = Properties("v1", ("v1", LanesJson(("a-main", "すべて", true))));
        Assert.IsTrue(s.Apply(props));
        Assert.IsTrue(s.HasData);
        Assert.AreEqual("v1", s.Focus);
        Assert.AreEqual("1.1", s.Version!.SpecVersion);
        Assert.AreEqual(100, s.StateOf("v1")!.Youtube!.Viewers!.Value);
        var c = changes.Single();
        Assert.AreEqual(PropertyNames.All, c.What);
        Assert.IsNull(c.Before);
        Assert.AreSame(props, c.Source);
        Assert.AreEqual("v1", s.Snapshot()!.Focus);
    }

    [TestMethod]
    public void 配信ごとの欄は丸ごと入れ替え_前と今を知らせる()
    {
        var (s, changes) = Make();
        s.Apply(Properties("v1", ("v1", "[]")));
        changes.Clear();
        s.Apply(Ev(EventTypes.YoutubeChanged, """{"viewers":{"value":150,"readAt":"2026-12-06T00:00:00Z"},"likes":null}""", "v1"));
        var c = changes.Single();
        Assert.AreEqual((PropertyNames.Youtube, "v1"), (c.What, c.VideoId));
        Assert.AreEqual(100, ((YoutubeCounts)c.Before!).Viewers!.Value);
        Assert.AreEqual(150, ((YoutubeCounts)c.After!).Viewers!.Value);
        Assert.AreEqual(150, s.StateOf("v1")!.Youtube!.Viewers!.Value);

        s.Apply(Ev(EventTypes.PinnedChanged, """{"text":"固定"}""", "v1"));
        Assert.AreEqual("固定", s.StateOf("v1")!.Pinned!.Text);
        s.Apply(Ev(EventTypes.PinnedChanged, "null", "v1"));
        Assert.IsNull(s.StateOf("v1")!.Pinned, "外れたら null");
        s.Apply(Ev(EventTypes.PollChanged, """{"question":"問い","choices":[],"votes":null,"ended":false}""", "v1"));
        Assert.AreEqual("問い", s.StateOf("v1")!.Poll!.Question);
        s.Apply(Ev(EventTypes.InfoChanged, Info.Replace("\"題\"", "\"新しい題\""), "v1"));
        Assert.AreEqual("新しい題", s.StateOf("v1")!.Info!.Title);
        CollectionAssert.AreEqual(
            new[] { PropertyNames.Youtube, PropertyNames.Pinned, PropertyNames.Pinned, PropertyNames.Poll, PropertyNames.Info },
            changes.Select(x => x.What).ToArray());
    }

    [TestMethod]
    public void 配信の始まりと終わりはinfoのkindを変える_初めて見えた配信の欄はBeforeがnull()
    {
        var (s, changes) = Make();
        s.Apply(Properties("v1", ("v1", "[]")));
        s.Apply(Ev(EventTypes.StreamStarted, """{"startedAt":"2026-12-06T01:00:00Z"}""", "v1"));
        Assert.AreEqual("live", s.StateOf("v1")!.Info!.Kind);
        Assert.IsNotNull(s.StateOf("v1")!.Info!.StartedAt);
        s.Apply(Ev(EventTypes.StreamEnded, "{}", "v1"));
        Assert.AreEqual("ended", s.StateOf("v1")!.Info!.Kind);
        Assert.AreEqual("題", s.StateOf("v1")!.Info!.Title, "ほかの欄は残る");
        changes.Clear();
        s.Apply(Ev(EventTypes.CountersChanged, """{"comments":{"total":1,"owner":0,"moderator":0,"member":0,"viewer":1,"unknown":0},"commenters":{"total":1,"owner":0,"moderator":0,"member":0,"viewer":1,"unknown":0},"firstCommenters":0,"superchats":{"count":0,"byCurrency":{}},"stickers":{"count":0,"byCurrency":{}},"memberships":{"join":0,"milestone":0,"gift":0,"giftReceived":0,"giftsTotal":0},"lanes":{},"countedFrom":null,"complete":true}""", "v9"));
        Assert.IsNull(changes.Single().Before, "初めて見えた配信");
        Assert.AreEqual(1, s.StateOf("v9")!.Counters!.Comments.Total);
    }

    [TestMethod]
    public void 閉じた配信の分は捨てる_焦点とレーンも当てる()
    {
        var (s, changes) = Make();
        s.Apply(Properties("v1", ("v1", LanesJson(("a-main", "すべて", true))), ("v2", LanesJson(("b-q", "質問", false)))));
        s.Apply(Ev(EventTypes.FocusChanged, """{"videoId":"v2"}"""));
        Assert.AreEqual("v2", s.Focus);
        s.Apply(Ev(EventTypes.LanesChanged, "{\"lanes\":" + LanesJson(("a-main", "すべて", true), ("a-new", "新しい", false)) + "}", "v1"));
        Assert.AreEqual(2, s.LanesOf("v1").Count);
        s.Apply(Ev(EventTypes.StreamsChanged, """{"streams":[{"videoId":"v1","title":null,"channel":null}]}"""));
        Assert.IsEmpty(s.LanesOf("v2"));
        Assert.IsNull(s.StateOf("v2"));
        CollectionAssert.AreEqual(new[] { "v1" }, s.Streams.Select(x => x.VideoId).ToArray());
        Assert.IsFalse(s.Apply(Ev(EventTypes.ChatMessage, "{}", "v1")), "写しに関わらない種類");
        CollectionAssert.Contains(changes.Select(c => c.What).ToArray(), PropertyNames.Streams);
    }

    [TestMethod]
    public void 選べるレーンの名前_メインを除き_同じ名前は1つ_焦点の配信が先()
    {
        var (s, _) = Make();
        s.Apply(Properties("v2",
            ("v1", LanesJson(("a-main", "すべて", true), ("a-sc", "スパチャ", false), ("a-q", "質問", false))),
            ("v2", LanesJson(("b-main", "すべて", true), ("b-q", "質問", false), ("b-m", "メンバー", false)))));
        CollectionAssert.AreEqual(new[] { "質問", "メンバー", "スパチャ" }, s.LaneNames().ToArray());
        s.Apply(Ev(EventTypes.FocusChanged, """{"videoId":"v1"}"""));
        CollectionAssert.AreEqual(new[] { "スパチャ", "質問", "メンバー" }, s.LaneNames().ToArray());
    }

    [TestMethod]
    public void 写しに当ててからイベントを流す()
    {
        var s = new PropertiesStore();
        s.Apply(Properties("v1", ("v1", LanesJson(("a-main", "すべて", true)))));
        int? lanesSeen = null;
        s.EventReceived += ev => lanesSeen = s.LanesOf("v1").Count;
        s.Receive(Ev(EventTypes.LanesChanged, "{\"lanes\":" + LanesJson(("a-main", "すべて", true), ("a-x", "新しい", false)) + "}", "v1"));
        Assert.AreEqual(2, lanesSeen, "聞き手には、当てたあとの写しが見える");
    }

    [TestMethod]
    public void 空に戻すとallで知らせる()
    {
        var (s, changes) = Make();
        s.Apply(Properties("v1", ("v1", "[]")));
        changes.Clear();
        s.Reset();
        Assert.IsFalse(s.HasData);
        Assert.IsEmpty(s.Streams);
        Assert.AreEqual(PropertyNames.All, changes.Single().What);
        Assert.IsNull(changes.Single().After);
        s.Reset();
        Assert.HasCount(1, changes, "2回目は何もしない");
    }

    [TestMethod]
    public async Task つなぎ直したらpropertiesで写しが今の値になる_頼み直さない_待つ間は残し切ったら空にする()
    {
        await using var h = await Harness.CreateAsync();
        var store = new PropertiesStore(h.Client);
        var all = new System.Collections.Concurrent.ConcurrentQueue<PropertyChange>();
        store.Changed += c =>
        {
            if (c.What == PropertyNames.All) all.Enqueue(c);
        };
        await h.ConnectAsync();
        await h.Client.SubscribeAsync(new SubscribeOptions());
        await Harness.WaitUntil(() => store.HasData);
        // 仮のサーバーは、筋書きを止めている間は counters.changed を送らない。写しの数は最初の properties の 0 のまま
        h.Server.PublishMessage();
        h.Server.PublishMessage();
        await Harness.WaitUntil(() => h.OfType(EventTypes.ChatMessage).Count() >= 2);
        Assert.AreEqual(0, store.StateOf(FakeServer.FakeServer.MainVideoId)!.Counters!.Comments.Total);
        h.Server.ForgetKept();
        h.Server.DropAll(4000);
        await Harness.WaitUntil(() => h.Statuses.Any(st => st.State == ClientState.Waiting));
        Assert.IsTrue(store.HasData, "つなぎ直しを待つ間は写しを残す");
        await Harness.WaitUntil(() => h.Resumes.Contains("gap"));
        // 名乗りの直後の properties（つないだとき・つなぎ直したときの2回）で、写しは今の値にそろう
        await Harness.WaitUntil(() => all.Count >= 2);
        Assert.AreEqual(2, store.StateOf(FakeServer.FakeServer.MainVideoId)!.Counters!.Comments.Total, "つなぎ直したときの properties で、今の値になる");
        Assert.IsTrue(all.All(c => c.Source is { Type: EventTypes.Properties }), "取り直し（読み直し）ではない");
        Assert.IsFalse(h.Raw.Any(r => r.Outgoing && r.Text.Contains("\"properties.get\"", StringComparison.Ordinal)), "gap でも properties.get を頼み直さない");
        await h.Client.CloseAsync();
        await Harness.WaitUntil(() => !store.HasData);
    }
}
