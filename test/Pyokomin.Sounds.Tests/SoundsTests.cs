using System.Text.Json;
using Pyokomin.Client;
using Pyokomin.Tray;
using Pyokomin.Triggers;

namespace Pyokomin.Sounds.Tests;

/// <summary>手で進める時計</summary>
internal static class Ev
{
    private static long _seq;

    public static PyokominEvent Make(string type, string data, string? stream = "v1", bool resent = false, bool test = false)
    {
        var json = $$"""
            {"specVersion":"1.1","eventId":"e{{++_seq}}","seq":{{_seq}},"type":"{{type}}","occurredAt":"2026-12-06T00:00:00Z",
             {{(stream is null ? "" : $"\"stream\":{{\"videoId\":\"{stream}\"}},")}}
             {{(resent ? "\"resent\":true," : "")}}
             {{(test ? "\"test\":{\"scenario\":\"manual\",\"step\":null,\"label\":\"試し\"}," : "")}}
             "data":{{data}} }
            """;
        return JsonSerializer.Deserialize<PyokominEvent>(json, PyokominJson.Options)!;
    }

    public static PyokominEvent Message(string kind = "normal", string origin = "live", string? membershipType = null,
        bool? firstComment = false, string? channelVisit = null, string lanes = "[]", string stream = "v1", bool resent = false, bool test = false)
    {
        var membership = membershipType is null ? "null" : $$"""{"type":"{{membershipType}}","months":null,"levelName":null,"giftCount":null}""";
        var fc = firstComment is null ? "null" : firstComment.Value ? "true" : "false";
        var cv = channelVisit is null ? "null" : $"\"{channelVisit}\"";
        var data = $$"""
            {"origin":"{{origin}}","message":{"id":"m1","publishedAt":"2026-12-06T00:00:00Z","kind":"{{kind}}","segments":null,
              "author":{"channelId":null,"handle":null,"iconUrl":null,"memberBadgeUrl":null,"role":"viewer","memberMonths":null},
              "superchat":null,"sticker":null,"membership":{{membership}} },
             "marks":{"firstComment":{{fc}},"channelVisit":{{cv}},"gapDays":null,"renamed":false,"own":false,"nickname":null},
             "lanes":{{lanes}} }
            """;
        return Make(EventTypes.ChatMessage, data, stream, resent, test);
    }

    public static PyokominEvent Properties(string streamState = "{}", string lanes = "{}") => Make(EventTypes.Properties, $$"""
        {"streams":[],"focus":"v1","version":{"app":"0","specVersion":"1.1"},"lanes":{{lanes}},"streamState":{{streamState}} }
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
        $$"""{"streams":[{{string.Join(",", ids.Select(id => $$"""{"videoId":"{{id}}","title":null,"channel":null}"""))}}]}""", stream: null);

    private static string Read(long? v) => v is null ? "null" : $$"""{"value":{{v}},"readAt":"2026-12-06T00:00:00Z"}""";
}

[TestClass]
public sealed class SoundPoolTests
{
    [TestMethod]
    public void 同時に4つまで_超えたら捨てる_鳴り終われば空く()
    {
        var finishers = new List<Action>();
        var pool = new SoundPool((_, _, done) => { finishers.Add(done); return true; });
        for (var i = 0; i < 4; i++) Assert.IsTrue(pool.TryPlay("a", 50));
        Assert.IsFalse(pool.TryPlay("a", 50));
        Assert.AreEqual(4, finishers.Count, "捨てた物は始めない");
        finishers[0]();
        finishers[0](); // 2回呼ばれても1つだけ空く
        Assert.AreEqual(3, pool.Playing);
        Assert.IsTrue(pool.TryPlay("a", 50));
        Assert.IsFalse(pool.TryPlay("a", 50));
    }

    [TestMethod]
    public void 始められなければ数えない_音量は0から100()
    {
        var volumes = new List<int>();
        var pool = new SoundPool((_, v, _) => { volumes.Add(v); return false; });
        Assert.IsFalse(pool.TryPlay("無い", 150));
        Assert.IsFalse(pool.TryPlay("無い", -5));
        Assert.AreEqual(0, pool.Playing);
        CollectionAssert.AreEqual(new[] { 100, 0 }, volumes);
    }
}

[TestClass]
public sealed class SoundsPageTests
{
    [TestMethod]
    [DataRow(TriggerKind.Lane, "", "80", "1", "レーンの行は、条件でレーンを選んでください")]
    [DataRow(TriggerKind.Viewers, "たくさん", "80", "1", "数の行は、条件に 0 以上の整数を入れてください")]
    [DataRow(TriggerKind.Viewers, "-1", "80", "1", "数の行は、条件に 0 以上の整数を入れてください")]
    [DataRow(TriggerKind.Superchat, "", "101", "1", "音量は 0〜100 の整数で入れてください")]
    [DataRow(TriggerKind.Superchat, "", "80", "-1", "間は 0〜3600 秒で入れてください")]
    public void 行の読みのまちがい(TriggerKind ev, string condition, string volume, string gap, string error)
    {
        Assert.IsNull(SoundsPage.ParseRule(ev, condition, "a.wav", volume, gap, out var e));
        Assert.AreEqual(error, e);
    }

    [TestMethod]
    public void 行を読む()
    {
        Assert.AreEqual(new SoundRule { Event = TriggerKind.Lane, LaneName = "スパチャ", File = "a.wav", Volume = 30, GapSeconds = 0.5 },
            SoundsPage.ParseRule(TriggerKind.Lane, " スパチャ ", "a.wav", "30", "0.5", out _));
        Assert.AreEqual(new SoundRule { Event = TriggerKind.Viewers, Threshold = 500, File = "a.wav", Volume = 80, GapSeconds = 1 },
            SoundsPage.ParseRule(TriggerKind.Viewers, "500", "a.wav", "80", "1", out _));
    }

    [TestMethod]
    public void 行の印_ファイルが無い_いまの配信にレーンが無い()
    {
        var file = Path.GetTempFileName();
        try
        {
            Assert.AreEqual("音のファイルを選んでください", SoundsPage.StateOf(new SoundRule(), _ => true));
            Assert.AreEqual("ファイルがありません", SoundsPage.StateOf(new SoundRule { File = file + ".none" }, _ => true));
            Assert.AreEqual("", SoundsPage.StateOf(new SoundRule { File = file }, _ => true));
            var lane = new SoundRule { Event = TriggerKind.Lane, LaneName = "スパチャ", File = file };
            Assert.AreEqual("いまの配信にはありません", SoundsPage.StateOf(lane, _ => false));
            Assert.AreEqual("", SoundsPage.StateOf(lane, n => n == "スパチャ"));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [TestMethod]
    public void 出来事の画面の言葉は全部の種類にある()
    {
        CollectionAssert.AreEquivalent(Enum.GetValues<TriggerKind>(), SoundsPage.EventNames.Select(e => e.Event).ToArray());
    }

    [TestMethod]
    public void 設定のファイルに書いて読むと同じ_出来事は名前で書く()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pyokomin-sounds-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore<SoundsSettings>(Path.Combine(dir, "settings.json"));
            var settings = new TraySettings<SoundsSettings>
            {
                App = new SoundsSettings
                {
                    PlayOnTestStream = false,
                    TestStreamOnlyWhileOpen = false,
                    Rules = [new SoundRule { Event = TriggerKind.Lane, LaneName = "スパチャ", File = "a.wav" }, new SoundRule { Event = TriggerKind.Viewers, Threshold = 9 }],
                },
            };
            Assert.IsTrue(store.TrySave(settings));
            var back = store.Load();
            CollectionAssert.AreEqual(settings.App.Rules.ToArray(), back.App.Rules.ToArray());
            Assert.IsFalse(back.App.PlayOnTestStream);
            Assert.IsFalse(back.App.TestStreamOnlyWhileOpen);
            StringAssert.Contains(File.ReadAllText(Path.Combine(dir, "settings.json")), "\"Lane\"");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [TestMethod]
    public void 知らない出来事の行だけ飛ばし_ほかの行とつなぐ先は残る()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pyokomin-sounds-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "settings.json");
            File.WriteAllText(file, """
                {"connection":{"url":"ws://127.0.0.1:18080/api/v1/events","connectOnStart":true},
                 "app":{"rules":[{"event":"Superchat","file":"a.wav"},{"event":"まだ無い出来事"},{"event":"Sticker","file":null},"こわれた"],"playOnTestStream":false}}
                """);
            var s = new SettingsStore<SoundsSettings>(file).Load();
            Assert.AreEqual("ws://127.0.0.1:18080/api/v1/events", s.Connection.Url);
            Assert.IsFalse(s.App.PlayOnTestStream);
            Assert.IsTrue(s.App.TestStreamOnlyWhileOpen, "前の設定（欄が無い）は既定の入りで読む");
            CollectionAssert.AreEqual(new[] { TriggerKind.Superchat, TriggerKind.Sticker }, s.App.Rules.Select(r => r.Event).ToArray());
            Assert.AreEqual("", s.App.Rules[1].File, "file: null は空");
            CollectionAssert.AreEqual(new[] { 2, 4 }, s.App.SkippedRows.ToArray());
            Assert.IsFalse(File.Exists(file + ".broken"), "設定のファイルは壊れた扱いにしない");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}

[TestClass]
public sealed class SoundTriggersTests
{
    [TestMethod]
    public void 対応表の行をきっかけの部品へ渡し_当たった行そのものを返す_テストの配信の設定も当てる()
    {
        var store = new PropertiesStore();
        var triggers = new SoundTriggers(store);
        var fired = new List<SoundRule>();
        triggers.Fired += fired.Add;
        var rule = new SoundRule { Event = TriggerKind.Superchat, File = "a.wav", Volume = 30, GapSeconds = 0 };
        triggers.Apply(new SoundsSettings { Rules = [rule], PlayOnTestStream = false });
        store.Receive(Ev.Message(kind: "superchat"));
        Assert.AreSame(rule, fired.Single(), "行そのもの（音のファイルと音量）が返る");
        store.Receive(Ev.Message(kind: "superchat", test: true));
        Assert.HasCount(1, fired, "テストの配信でも鳴らす、が外れている");
    }

    [TestMethod]
    public void テストの配信が開いている間はテストの配信だけ_既定で入り設定で外せる()
    {
        var store = new PropertiesStore();
        var triggers = new SoundTriggers(store);
        var fired = new List<SoundRule>();
        triggers.Fired += fired.Add;
        var rule = new SoundRule { Event = TriggerKind.Superchat, File = "a.wav", GapSeconds = 0 };
        triggers.Apply(new SoundsSettings { Rules = [rule] });
        store.Receive(Ev.StreamsChanged("v1", "test-x"));
        store.Receive(Ev.Message(kind: "superchat"));
        Assert.IsEmpty(fired, "既定は、テストの配信が開いている間は本物の配信で鳴らさない");
        store.Receive(Ev.Message(kind: "superchat", stream: "test-x", test: true));
        Assert.HasCount(1, fired);
        triggers.Apply(new SoundsSettings { Rules = [rule], TestStreamOnlyWhileOpen = false });
        store.Receive(Ev.Message(kind: "superchat"));
        Assert.HasCount(2, fired, "外せば本物の配信でも鳴らす");
    }

    [TestMethod]
    public void 止めている間は鳴らさず並べない_再開したら新しいきっかけから()
    {
        var store = new PropertiesStore();
        var triggers = new SoundTriggers(store);
        var fired = new List<SoundRule>();
        triggers.Fired += fired.Add;
        triggers.Apply(new SoundsSettings { Rules = [new SoundRule { Event = TriggerKind.Superchat, File = "a.wav", GapSeconds = 0 }] });
        triggers.Paused = true;
        store.Receive(Ev.Message(kind: "superchat"));
        Assert.IsEmpty(fired);
        triggers.Paused = false;
        Assert.IsEmpty(fired, "止めていた間のきっかけを、再開したときにまとめて鳴らさない");
        store.Receive(Ev.Message(kind: "superchat"));
        Assert.HasCount(1, fired);
    }

    [TestMethod]
    public void Pyokominからのテストの行で鳴る_テストの配信が開いていても鳴る()
    {
        var store = new PropertiesStore();
        var triggers = new SoundTriggers(store);
        var fired = new List<SoundRule>();
        triggers.Fired += fired.Add;
        var rule = new SoundRule { Event = TriggerKind.TestEvent, File = "t.wav", GapSeconds = 0 };
        triggers.Apply(new SoundsSettings { Rules = [rule] });
        store.Receive(Ev.Make(EventTypes.Test, """{"message":"Pyokomin からのテストです"}""", stream: null));
        Assert.AreSame(rule, fired.Single());
        store.Receive(Ev.StreamsChanged("v1", "test-x"));
        store.Receive(Ev.Make(EventTypes.Test, """{"message":"Pyokomin からのテストです"}""", stream: null));
        Assert.HasCount(2, fired, "配信によらないので、テストの配信だけの決まりにはかからない");
        Assert.IsNull(TriggerEngine<SoundRule>.SubscriptionFor([rule.ToTriggerRule().When], light: true), "購読は要らない");
    }

    [TestMethod]
    public void レーンの行は写しのレーンの名前で引く()
    {
        var store = new PropertiesStore();
        var triggers = new SoundTriggers(store);
        triggers.Apply(new SoundsSettings { Rules = [new SoundRule { Event = TriggerKind.Lane, LaneName = "スパチャ" }] });
        store.Receive(Ev.Properties(lanes: """{"v1":[{"id":"a-sc","name":"スパチャ","main":false}]}"""));
        Assert.IsTrue(triggers.HasLane("v1", "スパチャ"));
        Assert.IsFalse(triggers.HasLane("v1", "質問"));
    }

    [TestMethod]
    public void 購読は対応表に要る種類だけ_軽い形()
    {
        Assert.IsNull(SoundTriggers.SubscriptionFor(new SoundsSettings { Rules = [new SoundRule { Event = TriggerKind.StreamStarted }] }));
        var o = SoundTriggers.SubscriptionFor(new SoundsSettings { Rules = [new SoundRule { Event = TriggerKind.Lane, LaneName = "a" }, new SoundRule { Event = TriggerKind.Effect }] })!;
        CollectionAssert.AreEqual(new[] { EventTypes.ChatMessage, EventTypes.ChatEffect }, o.Types!.ToArray());
        Assert.IsTrue(o.Light);
    }
}
