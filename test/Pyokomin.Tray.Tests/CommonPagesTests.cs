using System.Text.Json;
using System.Text.Json.Nodes;
using Pyokomin.Client;

namespace Pyokomin.Tray.Tests;

/// <summary>共通の欄の決まり（「Pyokomin の様子」の文・「届いたイベント」の持ち方）</summary>
[TestClass]
public sealed class CommonPagesTests
{
    private static Properties Props(string json) => JsonSerializer.Deserialize<Properties>(json, PyokominJson.Options)!;

    private const string Two = """
        {"streams":[{"videoId":"v1","title":"本番の配信","channel":{"id":"c","name":"見本のチャンネル"}},{"videoId":"test-x","title":"テストの配信","channel":null}],
         "focus":"v1","version":{"app":"1.2.3","specVersion":"1.1"},
         "lanes":{"v1":[{"id":"a-main","name":"すべて","main":true},{"id":"a-sc","name":"スパチャ","main":false}]},
         "streamState":{
           "v1":{"info":{"title":"本番の配信","channel":null,"kind":"live","premiere":false,"startedAt":null,"own":true,"restriction":null},
                 "counters":{"comments":{"total":12,"owner":0,"moderator":0,"member":0,"viewer":12,"unknown":0},"commenters":{"total":5,"owner":0,"moderator":0,"member":0,"viewer":5,"unknown":0},"firstCommenters":2,
                   "superchats":{"count":3,"byCurrency":{}},"stickers":{"count":1,"byCurrency":{}},"memberships":{"join":4,"milestone":0,"gift":0,"giftReceived":0,"giftsTotal":0},"lanes":{"a-main":12,"a-sc":3},"countedFrom":null,"complete":true},
                 "youtube":{"viewers":{"value":1234,"readAt":"2026-12-06T00:00:00Z"},"likes":null},
                 "pinned":{"text":null},
                 "poll":{"question":"どれが好き？","choices":[{"text":"りんご","percent":70},{"text":"みかん","percent":null}],"votes":null,"ended":true}},
           "test-x":{"info":{"title":"テストの配信","channel":null,"kind":"live","premiere":false,"startedAt":null,"own":false,"restriction":null,"test":true},"counters":null,"youtube":null,"pinned":null,"poll":null}}}
        """;

    [TestMethod]
    public void 様子_つないでいないとき()
    {
        StringAssert.StartsWith(PropertiesText.Format(null), "つないでいません");
    }

    [TestMethod]
    public void 様子_配信の印と焦点の配信の数とレーンと固定とアンケート()
    {
        var text = PropertiesText.Format(Props(Two));
        StringAssert.Contains(text, "Pyokomin 1.2.3（仕様の版 1.1）");
        StringAssert.Contains(text, "・本番の配信（見本のチャンネル）［焦点・配信中・自分の配信］");
        StringAssert.Contains(text, "・テストの配信（チャンネル不明）［配信中・テストの配信］");
        StringAssert.Contains(text, "同時視聴者数: 1,234　高評価: まだ読めていません");
        StringAssert.Contains(text, "コメント数: 12　書いた人: 5　初コメの人: 2");
        StringAssert.Contains(text, "スパチャ: 3 件　ステッカー: 1 件　メンバー加入: 4");
        StringAssert.Contains(text, "・すべて: 12 件");
        StringAssert.Contains(text, "・スパチャ: 3 件");
        StringAssert.Contains(text, "（この鍵では文字が届きません）", "軽い形の固定メッセージ");
        StringAssert.Contains(text, "どれが好き？（終わりました）");
        StringAssert.Contains(text, "・りんご: 70%");
        StringAssert.Contains(text, "・みかん: -");
    }

    private static PyokominEvent Ev(string id, string type = "test")
    {
        var obj = new JsonObject
        {
            ["specVersion"] = "1.1",
            ["eventId"] = id,
            ["seq"] = 1,
            ["type"] = type,
            ["occurredAt"] = "2026-12-06T00:00:00Z",
            ["data"] = new JsonObject { ["message"] = "x" },
        };
        return obj.Deserialize<PyokominEvent>(PyokominJson.Options)!;
    }

    [TestMethod]
    public void 届いたイベント_新しい順に上限まで_届いた文字をeventIdで結んで字下げする()
    {
        var r = new RecentEvents(max: 3);
        r.AddRaw("""{"replyTo":"r1","type":"subscribed"}"""); // eventId の無い物は覚えない
        r.AddRaw("""{"specVersion":"1.1","eventId":"e2","seq":2,"type":"test","data":{"message":"日本語"},"future":1}""");
        r.AddRaw("壊れた文字");
        for (var i = 1; i <= 4; i++) r.Add(Ev("e" + i), DateTimeOffset.UnixEpoch.AddSeconds(i));
        CollectionAssert.AreEqual(new[] { "e4", "e3", "e2" }, r.Items.Select(x => x.Event.EventId).ToArray(), "新しい順・古い e1 は捨てた");
        var e2 = r.Items.Single(x => x.Event.EventId == "e2");
        StringAssert.Contains(e2.Json, "\"future\": 1", "知らない欄も、届いたまま");
        StringAssert.Contains(e2.Json, "日本語", "日本語はそのまま");
        Assert.IsNull(r.Items.First().Json, "文字を覚えていない物");
        r.Clear();
        Assert.IsFalse(r.Items.Any());
    }
}
