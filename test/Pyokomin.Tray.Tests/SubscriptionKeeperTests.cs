using Pyokomin.Client;

namespace Pyokomin.Tray.Tests;

[TestClass]
public sealed class SubscriptionKeeperTests
{
    [TestMethod]
    public async Task 最初に開いたときに送り_つなぎ直しでは送らず_切れている間に保存したら次に開いたときに送る()
    {
        var sent = new List<string>();
        var types = "a";
        var keeper = new SubscriptionKeeper(() => new SubscribeOptions { Types = [types] }, o => { sent.Add(o.Types![0]); return Task.FromResult(true); });
        await keeper.OnStatus(ClientState.Connecting);
        await keeper.OnStatus(ClientState.Open);
        CollectionAssert.AreEqual(new[] { "a" }, sent, "最初に開いたとき");
        await keeper.OnStatus(ClientState.Waiting);
        await keeper.OnStatus(ClientState.Open);
        CollectionAssert.AreEqual(new[] { "a" }, sent, "つなぎ直しは、つなぐ部品が送り直す");

        // 切れている間に保存した
        await keeper.OnStatus(ClientState.Waiting);
        types = "b";
        await keeper.OnRulesChanged(ClientState.Waiting);
        CollectionAssert.AreEqual(new[] { "a" }, sent, "開いていないので、まだ送らない");
        await keeper.OnStatus(ClientState.Open);
        CollectionAssert.AreEqual(new[] { "a", "b" }, sent, "次に開いたときに新しい購読を送る");
        await keeper.OnStatus(ClientState.Waiting);
        await keeper.OnStatus(ClientState.Open);
        CollectionAssert.AreEqual(new[] { "a", "b" }, sent, "送ったら印は下りる");

        // 開いている間に保存したらすぐ
        types = "c";
        await keeper.OnRulesChanged(ClientState.Open);
        CollectionAssert.AreEqual(new[] { "a", "b", "c" }, sent);

        // つなぐ部品を作り直したら、また最初に開いたときに送る
        keeper.Reset();
        await keeper.OnStatus(ClientState.Open);
        CollectionAssert.AreEqual(new[] { "a", "b", "c", "c" }, sent);
    }

    [TestMethod]
    public async Task 送れなかったら印を残して次に開いたときにまた送る()
    {
        var sent = new List<string>();
        var ok = false;
        var keeper = new SubscriptionKeeper(() => new SubscribeOptions { Types = ["a"] }, o =>
        {
            sent.Add(o.Types![0]);
            return Task.FromResult(ok);
        });
        await keeper.OnStatus(ClientState.Open);
        Assert.IsFalse(keeper.SentOnce, "最初の1回が断られた");
        await keeper.OnStatus(ClientState.Waiting);
        ok = true;
        await keeper.OnStatus(ClientState.Open);
        CollectionAssert.AreEqual(new[] { "a", "a" }, sent, "次に開いたときにまた送る");
        Assert.IsTrue(keeper.SentOnce);
        await keeper.OnStatus(ClientState.Open);
        Assert.HasCount(2, sent, "送れたあとは、つなぎ直しでは送らない");

        // 開いている間に保存して送れなかったら、次に開いたときに送る
        ok = false;
        await keeper.OnRulesChanged(ClientState.Open);
        ok = true;
        await keeper.OnStatus(ClientState.Open);
        Assert.HasCount(4, sent);
    }

    [TestMethod]
    public async Task 要る購読が無ければ送らずに送ったことにする()
    {
        var keeper = new SubscriptionKeeper(() => null, _ => throw new InvalidOperationException("送らない"));
        await keeper.OnStatus(ClientState.Open);
        Assert.IsTrue(keeper.SentOnce);
    }
}
