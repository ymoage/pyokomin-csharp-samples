using Pyokomin.Client;

namespace Pyokomin.Speech.Tests;

/// <summary>読む物の絞り（解説 docs/speech.md）</summary>
[TestClass]
public sealed class SpeechFilterTests
{
    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 6, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(double seconds) => _now += TimeSpan.FromSeconds(seconds);
    }

    private static string Text(string t) => $$"""[{"type":"text","text":"{{t}}"}]""";

    [TestMethod]
    public void 種類ごとに読むか_読まない種類は数える()
    {
        var f = new SpeechFilter();
        var s = new SpeechSettings { Kinds = new SpeechKinds { Normal = false, Gift = false } };
        Assert.IsFalse(f.Allows(Ev.Data(), s));
        Assert.IsTrue(f.Allows(Ev.Data(kind: "superchat", amount: "¥500"), s));
        Assert.IsTrue(f.Allows(Ev.Data(kind: "membership", membershipType: "join"), s));
        Assert.IsFalse(f.Allows(Ev.Data(kind: "membership", membershipType: "gift", giftCount: 5), s));
        Assert.AreEqual(2, f.Skipped);
    }

    [TestMethod]
    public void 読まない人は大文字小文字と頭の記号を区別せず_どの種類にもかける()
    {
        var f = new SpeechFilter();
        var s = new SpeechSettings { MutedHandles = ["UMI", "＠Sora"] };
        Assert.IsFalse(f.Allows(Ev.Data(handle: "@umi"), s));
        Assert.IsFalse(f.Allows(Ev.Data(handle: "@sora", kind: "superchat", amount: "¥500"), s), "スパチャでも読まない");
        Assert.IsTrue(f.Allows(Ev.Data(handle: "@umika"), s), "前方一致では外さない");
        Assert.IsTrue(f.Allows(Ev.Data(handle: null), s));
    }

    [TestMethod]
    public void 読まない言葉は本文の部品の文字をつないだ物で_全角半角と大文字小文字を区別しない()
    {
        var f = new SpeechFilter();
        var s = new SpeechSettings { MutedWords = ["ｎｇワード", "  ", "例え"] };
        Assert.IsFalse(f.Allows(Ev.Data(segments: Text("これはNGワードです")), s), "全角と大文字の違いを区別しない");
        Assert.IsFalse(f.Allows(Ev.Data(segments: """[{"type":"text","text":"例"},{"type":"emoji","name":"え","imageUrl":null,"custom":false}]"""), s), "文字と絵文字の名前をつないで見る");
        Assert.IsFalse(f.Allows(Ev.Data(segments: """[{"type":"link","text":"ng-wordの例え","url":"https://example.com"}]"""), s), "リンクの文字も見る");
        Assert.IsFalse(f.Allows(Ev.Data(kind: "superchat", amount: "¥500", segments: Text("NGワード")), s), "スパチャでも読まない");
        Assert.IsTrue(f.Allows(Ev.Data(segments: Text("こんにちは")), s), "空の行は言葉に数えない");
        Assert.AreEqual(4, f.Skipped);
    }

    [TestMethod]
    public void 続け投稿は同じ人の同じ文を期間の間だけ読まない_普通の発言だけ_人はchannelIdで()
    {
        var clock = new Clock();
        var f = new SpeechFilter(clock);
        var s = new SpeechSettings { RepeatSeconds = 30 };
        Assert.IsTrue(f.Allows(Ev.Data(channelId: "UC1", handle: "@a", segments: Text("草")), s));
        clock.Advance(10);
        Assert.IsFalse(f.Allows(Ev.Data(channelId: "UC1", handle: "@renamed", segments: Text("草")), s), "ハンドルが替わっても channelId で同じ人");
        Assert.IsTrue(f.Allows(Ev.Data(channelId: "UC2", handle: "@b", segments: Text("草")), s), "ほかの人は読む");
        Assert.IsTrue(f.Allows(Ev.Data(channelId: "UC1", segments: Text("ちがう文")), s), "ちがう文は読む");
        Assert.IsTrue(f.Allows(Ev.Data(kind: "superchat", amount: "¥500", channelId: "UC1", segments: Text("ちがう文")), s), "スパチャには続け投稿の絞りをかけない");
        clock.Advance(31);
        Assert.IsTrue(f.Allows(Ev.Data(channelId: "UC1", segments: Text("ちがう文")), s), "期間を過ぎたら読む");
        Assert.IsTrue(f.Allows(Ev.Data(channelId: null, handle: "@c", segments: Text("x")), s));
        Assert.IsFalse(f.Allows(Ev.Data(channelId: null, handle: "@c", segments: Text("x")), s), "channelId が無ければ handle で見る");
        Assert.IsTrue(new SpeechFilter(clock).Allows(Ev.Data(channelId: "UC1", segments: Text("草")), s with { RepeatSeconds = 0 }));
    }

    [TestMethod]
    public void 続け投稿の覚えは期限を過ぎた物から捨て_多くても500人()
    {
        var clock = new Clock();
        var f = new SpeechFilter(clock);
        var s = new SpeechSettings { RepeatSeconds = 30 };
        for (var i = 0; i < 600; i++) f.Allows(Ev.Data(channelId: "UC" + i, segments: Text("x")), s);
        Assert.AreEqual(SpeechFilter.MaxRemembered, f.Remembered);
        Assert.IsTrue(f.Allows(Ev.Data(channelId: "UC0", segments: Text("x")), s), "あふれて捨てた古い人は、また読む");
        clock.Advance(31);
        f.Allows(Ev.Data(channelId: "UCnew", segments: Text("x")), s);
        Assert.AreEqual(1, f.Remembered, "期限を過ぎた覚えは捨てる");
    }

    [TestMethod]
    public void 絞りで読まなかった数を知らせる_テストを送るは絞りの外()
    {
        var store = new PropertiesStore();
        var filter = new SpeechFilter();
        var t = new SpeechTriggers(store, filter: filter);
        t.Apply(new SpeechSettings { MutedWords = ["だめ"] });
        var items = new List<SpeechItem>();
        var filtered = new List<int>();
        t.Ready += items.Add;
        t.Filtered += filtered.Add;
        store.Receive(Ev.Properties(SpeechTriggersTests.Lanes));
        store.Receive(Ev.Message(Ev.Data(lanes: """["a-main"]""", segments: Text("だめです"))));
        store.Receive(Ev.Make(EventTypes.Test, """{"message":"だめ"}""", stream: null));
        CollectionAssert.AreEqual(new[] { 1 }, filtered.ToArray());
        Assert.AreEqual("だめ", items.Single().Text, "つないだことの確かめなので、絞らない");
    }
}
