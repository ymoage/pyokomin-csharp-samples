using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pyokomin.Client;
using Pyokomin.Tray;

namespace Pyokomin.Speech.Tests;

/// <summary>イベントと発言を仕様書の形の JSON から作る</summary>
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

    public static ChatMessageData Data(string kind = "normal", string? handle = "@umi", string segments = """[{"type":"text","text":"こんにちは"}]""",
        string? amount = null, string? membershipType = null, int? months = null, int? giftCount = null, string lanes = "[]", string origin = "live", string id = "m1", string? channelId = null, string? nickname = null)
    {
        var message = new JsonObject
        {
            ["id"] = id,
            ["publishedAt"] = "2026-12-06T00:00:00Z",
            ["kind"] = kind,
            ["segments"] = JsonNode.Parse(segments),
            ["author"] = new JsonObject { ["channelId"] = channelId, ["handle"] = handle, ["iconUrl"] = null, ["memberBadgeUrl"] = null, ["role"] = "viewer", ["memberMonths"] = null },
            ["superchat"] = kind == "superchat" ? new JsonObject { ["amount"] = amount, ["value"] = 500, ["currency"] = "JPY", ["tier"] = null } : null,
            ["sticker"] = kind == "sticker" ? new JsonObject { ["amount"] = amount, ["value"] = 200, ["currency"] = "JPY", ["imageUrl"] = null, ["alt"] = null } : null,
            ["membership"] = membershipType is null ? null : new JsonObject { ["type"] = membershipType, ["months"] = months, ["levelName"] = null, ["giftCount"] = giftCount },
        };
        var data = new JsonObject
        {
            ["origin"] = origin,
            ["message"] = message,
            ["marks"] = new JsonObject { ["firstComment"] = false, ["channelVisit"] = null, ["gapDays"] = null, ["renamed"] = false, ["own"] = false, ["nickname"] = nickname },
            ["lanes"] = JsonNode.Parse(lanes),
        };
        return data.Deserialize<ChatMessageData>(PyokominJson.Options)!;
    }

    public static PyokominEvent Message(ChatMessageData data, string stream = "v1", bool resent = false, bool test = false) =>
        Make(EventTypes.ChatMessage, JsonSerializer.Serialize(data, PyokominJson.Options), stream, resent, test);

    public static PyokominEvent StreamsChanged(params string[] ids) => Make(EventTypes.StreamsChanged,
        "{\"streams\":[" + string.Join(",", ids.Select(id => $$"""{"videoId":"{{id}}","title":null,"channel":null}""")) + "]}", stream: null);

    public static PyokominEvent Properties(string lanes) => Make(EventTypes.Properties,
        $$"""{"streams":[],"focus":"v1","version":{"app":"0","specVersion":"1.1"},"lanes":{{lanes}},"streamState":{ } }""", stream: null);
}

[TestClass]
public sealed class TextBuilderTests
{
    private static readonly SpeechSettings S = new();

    [TestMethod]
    public void 種類ごとの文の型()
    {
        Assert.AreEqual("umiさん、こんにちは", TextBuilder.Build(Ev.Data(), S));
        Assert.AreEqual("umiさんから¥500のスーパーチャット。こんにちは", TextBuilder.Build(Ev.Data(kind: "superchat", amount: "¥500"), S));
        Assert.AreEqual("umiさんから¥200のステッカー", TextBuilder.Build(Ev.Data(kind: "sticker", amount: "¥200", segments: "null"), S));
        Assert.AreEqual("umiさんがメンバーになりました", TextBuilder.Build(Ev.Data(kind: "membership", membershipType: "join"), S));
        Assert.AreEqual("umiさん、メンバー12か月。こんにちは", TextBuilder.Build(Ev.Data(kind: "membership", membershipType: "milestone", months: 12), S));
        Assert.AreEqual("umiさんが5人にメンバーシップを贈りました", TextBuilder.Build(Ev.Data(kind: "membership", membershipType: "gift", giftCount: 5), S));
        Assert.IsNull(TextBuilder.Build(Ev.Data(kind: "membership", membershipType: "giftReceived"), S), "もらった側の行は読まない");
    }

    [TestMethod]
    public void 値の無い差し込みは空_本文が空なら後ろの区切りを外す()
    {
        Assert.AreEqual("umiさん、メンバーか月", TextBuilder.Build(Ev.Data(kind: "membership", membershipType: "milestone", segments: "[]"), S));
        Assert.AreEqual("umiさん", TextBuilder.Build(Ev.Data(segments: "[]"), S));
    }

    [TestMethod]
    [DataRow("@umi", "umi")]
    [DataRow("umi", "umi")]
    [DataRow("@", TextBuilder.Someone)]
    [DataRow(null, TextBuilder.Someone)]
    public void 名前はハンドルの頭のアットを外す_無ければだれか(string? handle, string name)
    {
        Assert.AreEqual(name, TextBuilder.NameOf(Ev.Data(handle: handle)));
    }

    [TestMethod]
    public void 本文の部品_絵文字とリンクは設定で_知らない部品は読まない()
    {
        const string segments = """[{"type":"text","text":"見て"},{"type":"emoji","name":":smile:"},{"type":"link","text":"x","url":"https://example.com"},{"type":"mystery","text":"秘密"}]""";
        var data = Ev.Data(segments: segments);
        Assert.AreEqual("見て リンク", TextBuilder.BodyOf(data.Message.Segments, S));
        Assert.AreEqual("見てsmile", TextBuilder.BodyOf(data.Message.Segments, S with { ReadEmoji = true, ReadLinks = false }));
    }

    [TestMethod]
    public void 長すぎる文は切って以下略_組の文字は割らない()
    {
        Assert.AreEqual("あいう、以下略", TextBuilder.Cut("あいうえお", 3));
        Assert.AreEqual("あいう", TextBuilder.Cut("あいう", 3));
        Assert.AreEqual("あいうえお", TextBuilder.Cut("あいうえお", 0), "0 なら切らない");
        Assert.AreEqual("😀😀、以下略", TextBuilder.Cut("😀😀😀", 2));
        var text = TextBuilder.Build(Ev.Data(segments: $$"""[{"type":"text","text":"{{new string('あ', 200)}}"}]"""), S)!;
        StringAssert.EndsWith(text, TextBuilder.Omitted);
    }

    [TestMethod]
    public void 差し込みは1回で置き換える_本文や名前に書かれた差し込みの字はそのまま読む()
    {
        var data = Ev.Data(kind: "superchat", amount: "¥500", handle: "@{本文}",
            segments: """[{"type":"text","text":"{金額}と{名前}と{月数}"}]""");
        Assert.AreEqual("{本文}さんから¥500のスーパーチャット。{金額}と{名前}と{月数}", TextBuilder.Build(data, S));
    }

    [TestMethod]
    public void クレジットの結果の文_作れない_要らない_コピーする()
    {
        StringAssert.Contains(SpeechPage.CreditMessage(null, out var copy), "つながらない");
        Assert.IsNull(copy);
        Assert.AreEqual("クレジットが要る声は使っていません。", SpeechPage.CreditMessage("", out copy));
        Assert.IsNull(copy);
        Assert.AreEqual("クレジットをコピーしました: VOICEVOX:A／VOICEVOX:B", SpeechPage.CreditMessage($"VOICEVOX:A{Environment.NewLine}VOICEVOX:B", out copy));
        Assert.AreEqual($"VOICEVOX:A{Environment.NewLine}VOICEVOX:B", copy);
    }

    [TestMethod]
    public void 書き換えた型も使える_空の型の種類は読まない()
    {
        var s = S with { Templates = new SpeechTemplates { Normal = "{本文}（{名前}）", Sticker = "" } };
        Assert.AreEqual("こんにちは（umi）", TextBuilder.Build(Ev.Data(), s));
        Assert.IsNull(TextBuilder.Build(Ev.Data(kind: "sticker", amount: "¥200"), s));
    }
}

[TestClass]
public sealed class SpeechQueueTests
{
    private static SpeechItem Item(string id, bool keep = false, string? lane = null) => new(id, "文" + id, lane, keep);

    [TestMethod]
    public async Task 追いつく_3を超えたら古い普通の発言から捨てる_大事な物は残す_大事な物だけで溢れても捨てない_読んでいる1つは切らない()
    {
        var gate = new SemaphoreSlim(0);
        var spoken = new ConcurrentQueue<string>();
        await using var q = new SpeechQueue(async (item, ct) =>
        {
            await gate.WaitAsync(ct);
            spoken.Enqueue(item.MessageId);
        }, max: new SpeechSettings().QueueMax);
        Assert.AreEqual(3, q.Max, "既定の上限は 3");
        q.Start();
        q.Enqueue(Item("reading")); // 読み始めて止まる（数えない・切らない）
        await WaitUntil(() => q.Count == 0);
        q.Enqueue(Item("sc1", keep: true));
        q.Enqueue(Item("n1"));
        q.Enqueue(Item("n2"));
        q.Enqueue(Item("n3"));
        Assert.AreEqual(1, q.Dropped, "古い普通の発言 n1 を捨て、その前のスパチャは残す");
        q.Enqueue(Item("m1", keep: true));
        q.Enqueue(Item("sc2", keep: true));
        q.Enqueue(Item("sc3", keep: true));
        Assert.AreEqual(3, q.Dropped, "n2 と n3 も捨てた（古い普通の発言から）");
        Assert.AreEqual(4, q.Count, "大事な物だけで溢れたら、捨てられる物が無いので超えたまま待つ");
        gate.Release(20);
        await WaitUntil(() => spoken.Count == 5);
        CollectionAssert.AreEqual(new[] { "reading", "sc1", "m1", "sc2", "sc3" }, spoken.ToArray(), "読んでいた1つは最後まで読み、大事な物は順に全部読む");
    }

    [TestMethod]
    public async Task 止めると読んでいる1つを切り待ちを空に_止めている間は並べない_再開したら新しい物から()
    {
        var started = new ConcurrentQueue<string>();
        var finished = new ConcurrentQueue<string>();
        var canceled = new ConcurrentQueue<string>();
        await using var q = new SpeechQueue(async (item, ct) =>
        {
            started.Enqueue(item.MessageId);
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException)
            {
                canceled.Enqueue(item.MessageId);
                throw;
            }
            finished.Enqueue(item.MessageId);
        }, max: 3);
        q.Start();
        q.Enqueue(Item("a"));
        await WaitUntil(() => started.Contains("a"));
        q.Enqueue(Item("b"));
        q.Pause();
        Assert.IsTrue(q.IsPaused);
        await WaitUntil(() => canceled.Contains("a"));
        Assert.AreEqual(0, q.Count, "待ちを空にした");
        q.Enqueue(Item("c"));
        Assert.AreEqual(0, q.Count, "止めている間は並べない");
        q.Resume();
        q.Enqueue(Item("d"));
        await WaitUntil(() => started.Contains("d"));
        CollectionAssert.AreEqual(new[] { "a", "d" }, started.ToArray(), "止めていた間の物は読まない");
        Assert.AreEqual(0, q.Dropped, "止めて外した物は捨てた数に数えない");
    }

    [TestMethod]
    public async Task 飛ばすと読んでいる1つだけ切って次へ_空にすると待ちだけ外す()
    {
        var started = new ConcurrentQueue<string>();
        var gate = new SemaphoreSlim(0);
        await using var q = new SpeechQueue(async (item, ct) =>
        {
            started.Enqueue(item.MessageId);
            if (item.MessageId == "a") await Task.Delay(Timeout.Infinite, ct);
            else await gate.WaitAsync(ct);
        }, max: 5);
        q.Start();
        q.Enqueue(Item("a"));
        await WaitUntil(() => started.Contains("a"));
        q.Enqueue(Item("b"));
        q.Enqueue(Item("c"));
        q.Skip();
        await WaitUntil(() => started.Contains("b"));
        Assert.AreEqual(1, q.Count, "c は残る");
        Assert.AreEqual(1, q.Clear());
        Assert.AreEqual(0, q.Count);
        gate.Release(5);
        await Task.Delay(100);
        CollectionAssert.AreEqual(new[] { "a", "b" }, started.ToArray(), "空にした c は読まない・読んでいた b は切らない");
        Assert.IsFalse(q.IsPaused);
    }

    [TestMethod]
    public async Task 待ちは発言で数える_捨てるときは古い発言のレーンの分をまとめて_捨てた発言の続くレーンの分は並べない()
    {
        var gate = new SemaphoreSlim(0);
        var spoken = new ConcurrentQueue<string>();
        await using var q = new SpeechQueue(async (item, ct) =>
        {
            await gate.WaitAsync(ct);
            spoken.Enqueue(item.MessageId + ":" + (item.LaneName ?? "main"));
        }, max: 2);
        q.Start();
        q.Enqueue(Item("reading"));
        await WaitUntil(() => q.Count == 0);
        q.Enqueue(Item("a"));
        q.Enqueue(Item("a", lane: "質問"));
        q.Enqueue(Item("b"));
        q.Enqueue(Item("b", lane: "質問"));
        Assert.AreEqual(2, q.Count, "同じ発言の2つ目のレーンの分は数えない");
        Assert.AreEqual(0, q.Dropped);
        q.Enqueue(Item("c"));
        Assert.AreEqual(1, q.Dropped, "a を、レーンの分をまとめて1つ捨てた");
        q.Enqueue(Item("c", lane: "質問"));
        Assert.AreEqual(2, q.Count);
        gate.Release(20);
        await WaitUntil(() => spoken.Count == 5);
        CollectionAssert.AreEqual(new[] { "reading:main", "b:main", "b:質問", "c:main", "c:質問" }, spoken.ToArray());
    }

    [TestMethod]
    public async Task 捨てられた発言の続くレーンの分は並べず_2回数えない()
    {
        var gate = new SemaphoreSlim(0);
        await using var q = new SpeechQueue(async (item, ct) => await gate.WaitAsync(ct), max: 1);
        q.Start();
        q.Enqueue(Item("reading"));
        await WaitUntil(() => q.Count == 0);
        q.Enqueue(Item("sc", keep: true));
        q.Enqueue(Item("n"));
        Assert.AreEqual(1, q.Dropped, "大事な物しか無いので、足した n を捨てる（前と同じ）");
        q.Enqueue(Item("n", lane: "質問"));
        Assert.AreEqual(1, q.Dropped, "捨てた n の続くレーンの分は並べず、数えない");
        Assert.AreEqual(1, q.Count);
        gate.Release(10);
    }

    [TestMethod]
    public async Task 試しに読むは待ちの先頭_捨てない_止めている間は並べない()
    {
        var gate = new SemaphoreSlim(0);
        var spoken = new ConcurrentQueue<string>();
        await using var q = new SpeechQueue(async (item, ct) =>
        {
            await gate.WaitAsync(ct);
            spoken.Enqueue(item.MessageId);
        }, max: 2);
        q.Start();
        q.Enqueue(Item("reading"));
        await WaitUntil(() => q.Count == 0);
        q.Enqueue(Item("n1"));
        Assert.IsTrue(q.EnqueueFirst(Item("try")));
        q.Enqueue(Item("n2"));
        Assert.AreEqual(1, q.Dropped, "n1 を捨て、試しは捨てない");
        gate.Release(10);
        await WaitUntil(() => spoken.Count == 3);
        CollectionAssert.AreEqual(new[] { "reading", "try", "n2" }, spoken.ToArray(), "試しは待ちの先頭");
        q.Pause();
        Assert.IsFalse(q.EnqueueFirst(Item("try2")), "止めている間は並べない");
        Assert.AreEqual(0, q.Count);
    }

    [TestMethod]
    public void 捨てた数の記録は1分に1回まで_数だけ()
    {
        var clock = new ManualClock();
        var log = new DropLog(clock);
        Assert.AreEqual("読み切れずに捨てた（合わせて 1 件）", log.Note(1));
        Assert.IsNull(log.Note(2));
        clock.Advance(TimeSpan.FromSeconds(59));
        Assert.IsNull(log.Note(3), "1分たっていない");
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.AreEqual("読み切れずに捨てた（合わせて 4 件）", log.Note(4));
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 6, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    [TestMethod]
    public async Task 順に1つずつ_上限を超えたら古い方から捨てる_消えた発言は外す_失敗しても続ける()
    {
        var gate = new SemaphoreSlim(0);
        var spoken = new ConcurrentQueue<string>();
        var failures = new ConcurrentQueue<Exception>();
        await using var q = new SpeechQueue(async (item, ct) =>
        {
            await gate.WaitAsync(ct);
            spoken.Enqueue(item.MessageId);
            if (item.MessageId == "f") throw new InvalidOperationException("読めない");
        }, max: 3);
        q.Failed += failures.Enqueue;
        q.Start();
        q.Enqueue(Item("1")); // 読み始めて止まる
        await WaitUntil(() => q.Count == 0);
        foreach (var id in new[] { "2", "3", "4", "5" }) q.Enqueue(Item(id));
        Assert.AreEqual(1, q.Dropped, "2 を捨てた");
        Assert.AreEqual(1, q.Remove(["4", "x"]));
        q.Enqueue(Item("f"));
        q.Enqueue(Item("6"));
        Assert.AreEqual(2, q.Dropped, "3 を捨てた");
        gate.Release(10);
        await WaitUntil(() => spoken.Count == 4);
        CollectionAssert.AreEqual(new[] { "1", "5", "f", "6" }, spoken.ToArray());
        Assert.AreEqual(1, failures.Count);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var end = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > end) throw new TimeoutException();
            await Task.Delay(10);
        }
    }
}

/// <summary>HTTP の仮の相手（届いた頼みを覚え、決めた返事を返す）</summary>
internal sealed class FakeHttp(Func<HttpRequestMessage, string, (HttpStatusCode, string)> answer) : HttpMessageHandler
{
    public List<(HttpMethod Method, Uri Uri, string Body)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        Requests.Add((request.Method, request.RequestUri!, body));
        var (code, text) = answer(request, body);
        return new HttpResponseMessage(code) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    }
}

[TestClass]
public sealed class EngineTests
{
    private static readonly Uri Base = new("http://127.0.0.1:50021/");

    private const string Speakers = """
        [{"name":"話者A","speaker_uuid":"ua","styles":[{"name":"ノーマル","id":2},{"name":"あまあま","id":0}]},
         {"name":"話者B","speaker_uuid":"ub","styles":[{"name":"ノーマル","id":8}]}]
        """;

    private static (VoicevoxEngine, FakeHttp) Voicevox(string? manifest = null)
    {
        var fake = new FakeHttp((r, _) => r.RequestUri!.AbsolutePath switch
        {
            "/speakers" => (HttpStatusCode.OK, Speakers),
            "/audio_query" => (HttpStatusCode.OK, """{"accent_phrases":[],"speedScale":1.0,"volumeScale":1.0}"""),
            "/synthesis" => (HttpStatusCode.OK, "RIFF"),
            "/engine_manifest" => (HttpStatusCode.OK, manifest ?? """{"name":"VOICEVOX Engine","brand_name":"VOICEVOX"}"""),
            "/speaker_info" => (HttpStatusCode.OK, """{"policy":"規約の文","portrait":""}"""),
            _ => (HttpStatusCode.NotFound, ""),
        });
        return (new VoicevoxEngine(new HttpClient(fake), Base), fake);
    }

    [TestMethod]
    public async Task VOICEVOX_声の一覧は話者とスタイルごと_UUIDとスタイルの名前で覚える()
    {
        var (engine, _) = Voicevox();
        var voices = await engine.GetVoicesAsync(default);
        CollectionAssert.AreEqual(new[] { "話者A（ノーマル）", "話者A（あまあま）", "話者B（ノーマル）" }, voices.Select(v => v.Label).ToArray());
        Assert.AreEqual(new VoiceRef { Engine = EngineKind.Voicevox, SpeakerUuid = "ua", StyleName = "あまあま" }, voices[1].Ref);
        Assert.AreEqual("話者A", voices[1].SpeakerName);
    }

    [TestMethod]
    public async Task VOICEVOX_下ごしらえと合成_本文はURLで逃がす_速さと音量を入れる()
    {
        var (engine, fake) = Voicevox();
        var result = await engine.SpeakAsync("a&b=c 文#", new VoiceRef { SpeakerUuid = "ub", StyleName = "ノーマル" }, 1.5, 50, default);
        Assert.IsFalse(result.VoiceMissing);
        Assert.AreEqual("RIFF", Encoding.UTF8.GetString(result.Wav!));
        var query = fake.Requests.Single(r => r.Uri.AbsolutePath == "/audio_query");
        Assert.AreEqual(HttpMethod.Post, query.Method);
        StringAssert.Contains(query.Uri.Query, "speaker=8");
        Assert.AreEqual("a&b=c 文#", Uri.UnescapeDataString(query.Uri.Query.Split("text=")[1].Split("&speaker=")[0]), "本文は崩れず届く");
        var synthesis = fake.Requests.Single(r => r.Uri.AbsolutePath == "/synthesis");
        StringAssert.Contains(synthesis.Uri.Query, "speaker=8");
        var body = JsonNode.Parse(synthesis.Body)!;
        Assert.AreEqual(1.5, (double)body["speedScale"]!);
        Assert.AreEqual(0.5, (double)body["volumeScale"]!);
    }

    [TestMethod]
    public async Task VOICEVOX_選んだ声が無ければ一覧の最初で読み印を立てる()
    {
        var (engine, fake) = Voicevox();
        var result = await engine.SpeakAsync("x", new VoiceRef { SpeakerUuid = "消えた", StyleName = "ノーマル" }, 1, 100, default);
        Assert.IsTrue(result.VoiceMissing);
        StringAssert.Contains(fake.Requests.Single(r => r.Uri.AbsolutePath == "/synthesis").Uri.Query, "speaker=2");
    }

    [TestMethod]
    public async Task VOICEVOX_クレジットの頭はbrand_name_無ければname_規約はその場で読む()
    {
        Assert.AreEqual("VOICEVOX", await Voicevox().Item1.GetCreditPrefixAsync(default));
        Assert.AreEqual("ほかのエンジン", await Voicevox("""{"name":"ほかのエンジン"}""").Item1.GetCreditPrefixAsync(default));
        var (engine, fake) = Voicevox();
        Assert.AreEqual("規約の文", await engine.GetPolicyAsync(new VoiceRef { SpeakerUuid = "u a" }, default));
        StringAssert.Contains(fake.Requests.Last().Uri.AbsoluteUri, "speaker_uuid=u%20a");
    }

    [TestMethod]
    public async Task VOICEVOX_断られたら例外_記録には先の種類と番号だけ()
    {
        var fake = new FakeHttp((_, _) => (HttpStatusCode.ServiceUnavailable, ""));
        var engine = new VoicevoxEngine(new HttpClient(fake), Base);
        var e = await Assert.ThrowsAsync<HttpRequestException>(() => engine.GetVoicesAsync(default));
        Assert.AreEqual("Voicevox が断った（HTTP 503）", EngineErrors.Describe(EngineKind.Voicevox, e));
        Assert.AreEqual("Bouyomi につながらない", EngineErrors.Describe(EngineKind.Bouyomi, new HttpRequestException("x")));
    }

    [TestMethod]
    public async Task COEIROINK_本文はJSONの値として送る_声はUUIDとスタイルの名前()
    {
        var fake = new FakeHttp((r, _) => r.RequestUri!.AbsolutePath switch
        {
            "/v1/speakers" => (HttpStatusCode.OK, """[{"speakerName":"話者C","speakerUuid":"uc","styles":[{"styleName":"れいせい","styleId":3},{"styleName":"のーまる","styleId":4}]}]"""),
            "/v1/synthesis" => (HttpStatusCode.OK, "RIFF"),
            _ => (HttpStatusCode.NotFound, ""),
        });
        var engine = new CoeiroinkEngine(new HttpClient(fake), new Uri("http://127.0.0.1:50032/"));
        var voices = await engine.GetVoicesAsync(default);
        Assert.AreEqual("話者C（のーまる）", voices[1].Label);
        var result = await engine.SpeakAsync("「引用」\"と\\", voices[1].Ref, 1, 80, default);
        Assert.IsFalse(result.VoiceMissing);
        var body = JsonNode.Parse(fake.Requests.Single(r => r.Uri.AbsolutePath == "/v1/synthesis").Body)!;
        Assert.AreEqual("「引用」\"と\\", (string)body["text"]!);
        Assert.AreEqual("uc", (string)body["speakerUuid"]!);
        Assert.AreEqual(4, (int)body["styleId"]!);
        Assert.AreEqual(0.8, (double)body["volumeScale"]!);
        Assert.AreEqual("COEIROINK", await engine.GetCreditPrefixAsync(default));
    }

    [TestMethod]
    public async Task 棒読みちゃん_渡したら終わり_本文はURLで逃がす_声は番号()
    {
        var fake = new FakeHttp((_, _) => (HttpStatusCode.OK, ""));
        var engine = new BouyomiEngine(new HttpClient(fake), new Uri("http://127.0.0.1:50080/"));
        var result = await engine.SpeakAsync("a&voice=9 #x", new VoiceRef { Id = "3" }, 1.2, 70, default);
        Assert.IsNull(result.Wav, "鳴らすのは棒読みちゃん");
        Assert.IsFalse(result.VoiceMissing);
        var uri = fake.Requests.Single().Uri;
        Assert.AreEqual("/Talk", uri.AbsolutePath);
        StringAssert.Contains(uri.Query, "&voice=3&speed=120&volume=70");
        Assert.AreEqual("a&voice=9 #x", Uri.UnescapeDataString(uri.Query.Split("text=")[1].Split("&voice=3")[0]));
        Assert.IsTrue((await engine.SpeakAsync("x", new VoiceRef { Id = "99" }, 1, 100, default)).VoiceMissing);
        Assert.IsNull(await engine.GetCreditPrefixAsync(default));
    }

    [TestMethod]
    public async Task クレジット_読むレーンの声だけ_同じ物は1つ_棒読みちゃんとWindowsの声は出さない()
    {
        var (voicevox, _) = Voicevox();
        var lanes = new[]
        {
            new LaneVoice { Main = true, Read = true, Voice = new VoiceRef { Engine = EngineKind.Voicevox, SpeakerUuid = "ua", StyleName = "ノーマル" } },
            new LaneVoice { LaneName = "a", Read = true, Voice = new VoiceRef { Engine = EngineKind.Voicevox, SpeakerUuid = "ua", StyleName = "あまあま" } },
            new LaneVoice { LaneName = "b", Read = false, Voice = new VoiceRef { Engine = EngineKind.Voicevox, SpeakerUuid = "ub", StyleName = "ノーマル" } },
            new LaneVoice { LaneName = "c", Read = true, Voice = new VoiceRef { Engine = EngineKind.Windows, Id = "w" } },
        };
        var text = await Credits.BuildAsync(lanes, kind => kind == EngineKind.Voicevox ? voicevox : new WindowsVoiceEngine());
        Assert.AreEqual("VOICEVOX:話者A", text);
    }
}

[TestClass]
public sealed class SpeechSettingsTests
{
    [TestMethod]
    [DataRow("0.4", "50", "速さは 0.5〜2 で入れてください")]
    [DataRow("2.5", "50", "速さは 0.5〜2 で入れてください")]
    [DataRow("1", "101", "音量は 0〜100 の整数で入れてください")]
    [DataRow("1", "-1", "音量は 0〜100 の整数で入れてください")]
    public void 速さと音量の読みのまちがい(string speed, string volume, string error)
    {
        Assert.IsNull(SpeechPage.ParseLevels(speed, volume, out var e));
        Assert.AreEqual(error, e);
    }

    [TestMethod]
    public void 初めの設定はメインだけ読む_設定のファイルに書いて読むと同じ()
    {
        var first = new SpeechSettings();
        Assert.AreEqual(1, first.Lanes.Count);
        Assert.IsTrue(first.Lanes[0].Main && first.Lanes[0].Read);
        var dir = Path.Combine(Path.GetTempPath(), "pyokomin-speech-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore<SpeechSettings>(Path.Combine(dir, "settings.json"));
            var settings = new TraySettings<SpeechSettings>
            {
                App = new SpeechSettings
                {
                    Lanes = [new LaneVoice { LaneName = "質問", Read = true, Speed = 1.2, Voice = new VoiceRef { Engine = EngineKind.Voicevox, SpeakerUuid = "ua", StyleName = "ノーマル" } }],
                    Templates = new SpeechTemplates { Normal = "{本文}" },
                    MaxLength = 40,
                },
            };
            Assert.IsTrue(store.TrySave(settings));
            var back = store.Load().App;
            CollectionAssert.AreEqual(settings.App.Lanes.ToArray(), back.Lanes.ToArray());
            Assert.AreEqual(settings.App.Templates, back.Templates);
            Assert.AreEqual(40, back.MaxLength);
            StringAssert.Contains(File.ReadAllText(Path.Combine(dir, "settings.json")), "\"Voicevox\"");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}

[TestClass]
public sealed class SpeechTriggersTests
{
    internal const string Lanes = """{"v1":[{"id":"a-main","name":"すべて","main":true},{"id":"a-sc","name":"スパチャ","main":false},{"id":"a-q","name":"質問","main":false}],"v2":[{"id":"b-main","name":"すべて","main":true}]}""";

    private static readonly VoiceRef Voice1 = new() { Engine = EngineKind.Voicevox, SpeakerUuid = "u1", StyleName = "ノーマル" };
    private static readonly VoiceRef Voice2 = new() { Engine = EngineKind.Windows, Id = "w" };

    private static (PropertiesStore Store, SpeechTriggers Triggers, List<SpeechItem> Items, List<IReadOnlyList<string>> Deleted) Make(SpeechSettings settings)
    {
        var store = new PropertiesStore();
        var t = new SpeechTriggers(store);
        t.Apply(settings);
        var items = new List<SpeechItem>();
        var deleted = new List<IReadOnlyList<string>>();
        t.Ready += items.Add;
        t.Deleted += deleted.Add;
        store.Receive(Ev.Properties(Lanes));
        return (store, t, items, deleted);
    }

    [TestMethod]
    public void 初めはメインのレーンだけ読む_チャンネルが違ってもmainで結ぶ()
    {
        // 同じ人の同じ文を2回送るので、続け投稿の絞りは外して見る（絞りは SpeechFilterTests）
        var (store, _, items, _) = Make(new SpeechSettings { RepeatSeconds = 0 });
        store.Receive(Ev.Message(Ev.Data(lanes: """["a-main"]""")));
        store.Receive(Ev.Message(Ev.Data(lanes: """["b-main"]"""), stream: "v2"));
        store.Receive(Ev.Message(Ev.Data(lanes: """["a-sc"]""")));
        CollectionAssert.AreEqual(new[] { "umiさん、こんにちは", "umiさん、こんにちは" }, items.Select(i => i.Text).ToArray(), "メインに入っていない発言は読まない");
    }

    [TestMethod]
    public void 複数のレーンに合ったら合ったレーン全部で_配信のレーンの並びの順_文は1回作る()
    {
        var settings = new SpeechSettings
        {
            Lanes = [new LaneVoice { LaneName = "スパチャ", Read = true, Voice = Voice1 }, new LaneVoice { Main = true, Read = true, Voice = Voice2 }],
        };
        var (store, _, items, _) = Make(settings);
        store.Receive(Ev.Message(Ev.Data(lanes: """["a-sc","a-main"]""")));
        Assert.HasCount(2, items, "メインとスパチャのレーンの両方で読む");
        CollectionAssert.AreEqual(new string?[] { null, "スパチャ" }, items.Select(i => i.LaneName).ToArray(), "並びはその配信のレーンの並び（メインが先）");
        Assert.AreEqual(Voice2, items[0].VoiceIn(settings)!.Voice);
        Assert.AreEqual(Voice1, items[1].VoiceIn(settings)!.Voice, "ほかのレーンの声も使う");
        Assert.AreEqual(items[0].Text, items[1].Text);
        Assert.IsTrue(items.All(i => i.MessageId == items[0].MessageId), "同じ発言");
    }

    [TestMethod]
    public void 絞りは発言ごとに1回_続け投稿の秒の中でも2つ目のレーンの分は読む()
    {
        var filter = new SpeechFilter();
        var store = new PropertiesStore();
        var t = new SpeechTriggers(store, filter: filter);
        t.Apply(new SpeechSettings
        {
            Lanes = [new LaneVoice { Main = true, Read = true }, new LaneVoice { LaneName = "質問", Read = true }],
            RepeatSeconds = 30,
        });
        var items = new List<SpeechItem>();
        t.Ready += items.Add;
        store.Receive(Ev.Properties(Lanes));
        store.Receive(Ev.Message(Ev.Data(lanes: """["a-main","a-q"]""")));
        Assert.HasCount(2, items, "2つ目のレーンの分を続け投稿として捨てない");
        Assert.AreEqual(0, filter.Skipped);
        store.Receive(Ev.Message(Ev.Data(lanes: """["a-main","a-q"]""", id: "m2")));
        Assert.HasCount(2, items, "同じ人の同じ文の2回目は、どちらのレーンでも読まない");
        Assert.AreEqual(1, filter.Skipped, "読まなかった数は発言で1つ");
    }

    [TestMethod]
    public void 声は読む直前にその時の設定から引く_行を消した_読むを外したレーンの分は飛ばす()
    {
        var item = new SpeechItem("m1", "文", "質問");
        var before = new SpeechSettings { Lanes = [new LaneVoice { Main = true, Read = true }, new LaneVoice { LaneName = "質問", Read = true, Speed = 1 }] };
        var after = before with { Lanes = [new LaneVoice { Main = true, Read = true }, new LaneVoice { LaneName = "質問", Read = true, Speed = 1.8, Voice = Voice1 }] };
        Assert.AreEqual(1, item.VoiceIn(before)!.Speed);
        Assert.AreEqual(1.8, item.VoiceIn(after)!.Speed, "保存の前に並んでいた分も、保存のあとは新しい速さで読む");
        Assert.AreEqual(Voice1, item.VoiceIn(after)!.Voice);
        Assert.IsNull(item.VoiceIn(after with { Lanes = [new LaneVoice { Main = true, Read = true }] }), "行を消したレーンの分は読まない");
        Assert.IsNull(item.VoiceIn(after with { Lanes = [new LaneVoice { LaneName = "質問", Read = false }] }), "読むを外したレーンの分は読まない");
        Assert.IsNull(new SpeechItem("m1", "文", null).VoiceIn(new SpeechSettings { Lanes = [new LaneVoice { Main = true, Read = false }] }), "メインも同じ");
        var tried = new LaneVoice { LaneName = "質問", Speed = 0.5, Voice = Voice2 };
        Assert.AreEqual(tried, new SpeechItem("try", "文", "質問") { Voice = tried }.VoiceIn(new SpeechSettings()), "決めた声（試しに読む）は引き直さない");
    }

    [TestMethod]
    public void 読まないレーンは飛ばす_同じレーンの発言は続けて読む_いまの配信に無いレーン()
    {
        var (store, t, items, _) = Make(new SpeechSettings
        {
            Lanes = [new LaneVoice { Main = true, Read = false }, new LaneVoice { LaneName = "質問", Read = true, Voice = Voice1 }],
            RepeatSeconds = 0, // 同じ人の同じ文を続けて送るので、続け投稿の絞りは外して見る
        });
        store.Receive(Ev.Message(Ev.Data(lanes: """["a-main","a-q"]""")));
        store.Receive(Ev.Message(Ev.Data(lanes: """["a-q"]""", id: "m2")));
        Assert.HasCount(2, items, "間は 0");
        Assert.IsTrue(t.HasLane("v1", new LaneVoice { LaneName = "質問" }));
        Assert.IsFalse(t.HasLane("v2", new LaneVoice { LaneName = "質問" }), "いまの配信にはありません");
        Assert.IsTrue(t.HasLane("v2", new LaneVoice { Main = true }));
    }

    [TestMethod]
    public void 送り直しとリプレイは読まない_テストの配信は設定で_消えた発言のIDを渡す()
    {
        var (store, t, items, deleted) = Make(new SpeechSettings());
        var data = Ev.Data(lanes: """["a-main"]""");
        store.Receive(Ev.Message(data, resent: true));
        store.Receive(Ev.Message(Ev.Data(lanes: """["a-main"]""", origin: "replay")));
        Assert.IsEmpty(items);
        store.Receive(Ev.Message(data, test: true));
        Assert.HasCount(1, items, "既定は読む");
        t.Apply(new SpeechSettings { PlayOnTestStream = false });
        store.Receive(Ev.Message(data, test: true));
        Assert.HasCount(1, items);
        // テストの配信が開いている間は、テストの配信だけ（既定・design §3b の6）
        t.Apply(new SpeechSettings { RepeatSeconds = 0 }); // 同じ発言を送り直して見るので、続け投稿の絞りは外す
        store.Receive(Ev.StreamsChanged("v1", "test-x"));
        store.Receive(Ev.Message(data));
        Assert.HasCount(1, items, "本物の配信は読まない");
        t.Apply(new SpeechSettings { TestStreamOnlyWhileOpen = false, RepeatSeconds = 0 });
        store.Receive(Ev.Message(data));
        Assert.HasCount(2, items, "選びを外せば読む");
        store.Receive(Ev.Make(EventTypes.ChatDeleted, """{"messageIds":["m1","m2"]}"""));
        CollectionAssert.AreEqual(new[] { "m1", "m2" }, deleted.Single().ToArray());
    }

    [TestMethod]
    public void スパチャとステッカーとメンバーは捨てない印_普通の発言は捨ててよい()
    {
        var (store, _, items, _) = Make(new SpeechSettings());
        store.Receive(Ev.Message(Ev.Data(lanes: """["a-main"]""", id: "n")));
        store.Receive(Ev.Message(Ev.Data(kind: "superchat", amount: "¥500", lanes: """["a-main"]""", id: "s")));
        store.Receive(Ev.Message(Ev.Data(kind: "sticker", amount: "¥200", lanes: """["a-main"]""", id: "t")));
        store.Receive(Ev.Message(Ev.Data(kind: "membership", membershipType: "join", lanes: """["a-main"]""", id: "j")));
        CollectionAssert.AreEqual(new[] { false, true, true, true }, items.Select(i => i.Keep).ToArray());
    }

    private static PyokominEvent TestEvent(string message = "Pyokomin からのテストです") =>
        Ev.Make(EventTypes.Test, new JsonObject { ["message"] = message }.ToJsonString(), stream: null);

    [TestMethod]
    public void Pyokominのテストを送るを届いた文のまま読む_捨てない印_設定を外すと読まない()
    {
        var (store, t, items, _) = Make(new SpeechSettings { MaxLength = 10, Lanes = [new LaneVoice { Main = true, Read = true, Voice = Voice1 }] });
        store.Receive(TestEvent());
        var item = items.Single();
        Assert.AreEqual("Pyokomin か、" + TextBuilder.Omitted, item.Text, "文の型は通さず、切る字数は効く");
        Assert.IsTrue(item.Keep, "利用者が押した物なので捨てない");
        Assert.AreEqual(Voice1, item.VoiceIn(new SpeechSettings { Lanes = [new LaneVoice { Main = true, Read = true, Voice = Voice1 }] })!.Voice, "メインのレーンの行の声");
        t.Apply(new SpeechSettings { ReadTestEvent = false });
        store.Receive(TestEvent());
        Assert.HasCount(1, items, "読む設定を外すと読まない");
    }

    [TestMethod]
    public void Pyokominのテストを送るはメインを読まない設定でもメインの声で読む_テストの配信が開いていても読む()
    {
        var settings = new SpeechSettings
        {
            Lanes = [new LaneVoice { Main = true, Read = false, Voice = Voice2 }, new LaneVoice { LaneName = "質問", Read = true, Voice = Voice1 }],
        };
        var (store, _, items, _) = Make(settings);
        store.Receive(Ev.Message(Ev.Data(lanes: """["a-main"]""")));
        Assert.IsEmpty(items, "メインの発言は読まない設定");
        store.Receive(TestEvent());
        Assert.AreEqual(Voice2, items.Single().VoiceIn(settings)!.Voice, "メインを読まない設定でも、メインの行の声で読む");
        Assert.IsNotNull(items.Single().VoiceIn(new SpeechSettings { Lanes = [] }), "メインの行が無くても既定の声で読む");
        store.Receive(Ev.StreamsChanged("v1", "test-x"));
        store.Receive(TestEvent());
        Assert.HasCount(2, items, "配信によらないので、テストの配信が開いていても読む");
    }

    [TestMethod]
    public async Task Pyokominのテストを送るは追いつくときにも捨てない()
    {
        var gate = new SemaphoreSlim(0);
        await using var q = new SpeechQueue(async (item, ct) => await gate.WaitAsync(ct), max: 1);
        q.Start();
        q.Enqueue(new SpeechItem("reading", "文", null));
        for (var i = 0; i < 200 && q.Count > 0; i++) await Task.Delay(10);
        var (store, _, items, _) = Make(new SpeechSettings());
        store.Receive(TestEvent());
        q.Enqueue(items.Single());
        q.Enqueue(new SpeechItem("n1", "文", null));
        q.Enqueue(new SpeechItem("n2", "文", null));
        Assert.AreEqual(2, q.Dropped, "普通の発言は捨てるが、テストは捨てない");
        Assert.AreEqual(1, q.Count);
        gate.Release(10);
    }

    [TestMethod]
    public void 購読は本文の要る形()
    {
        CollectionAssert.AreEqual(new[] { EventTypes.ChatMessage, EventTypes.ChatDeleted }, SpeechTriggers.Subscription.Types!.ToArray());
        CollectionAssert.AreEqual(new[] { "live" }, SpeechTriggers.Subscription.Origins!.ToArray());
        Assert.IsNull(SpeechTriggers.Subscription.Light, "軽い形にしない");
    }

    [TestMethod]
    public async Task 仮のサーバーの発言から読む文を決める()
    {
        var server = new FakeServer.FakeServer(new FakeServer.FakeServerOptions { Port = 0, Scenario = false });
        await server.StartAsync();
        await using var client = new PyokominClient(new PyokominClientOptions { Url = server.Url, Token = FakeServer.FakeServer.FakeToken("text") });
        var store = new PropertiesStore(client);
        var triggers = new SpeechTriggers(store);
        triggers.Apply(new SpeechSettings());
        var items = new ConcurrentQueue<SpeechItem>();
        var seen = new ConcurrentQueue<string>();
        triggers.Ready += items.Enqueue;
        store.EventReceived += ev => seen.Enqueue(ev.Type);
        client.Connect();
        await WaitUntil(() => store.HasData);
        await client.SubscribeAsync(SpeechTriggers.Subscription);
        server.PublishMessage("normal");
        await WaitUntil(() => seen.Contains(EventTypes.ChatMessage));
        var item = items.Single();
        StringAssert.Contains(item.Text, "さん、");
        Assert.IsTrue(item.Main);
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
