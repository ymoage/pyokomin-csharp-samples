using System.Buffers.Text;
using System.Text;

namespace Pyokomin.Client.Tests;

/// <summary>連携の鍵と名乗りの印（仕様書 §2・§3）</summary>
[TestClass]
public sealed class KeyTests
{
    private static readonly byte[] SampleSecret = Encoding.ASCII.GetBytes("pyokomin-sample-fake-secret-0001");

    [TestMethod]
    public void 鍵の文字列を分ける_前後の空白は外す()
    {
        var secret = Base64Url.EncodeToString(Enumerable.Repeat((byte)7, 32).ToArray());
        Assert.IsTrue(PyokominKey.TryParse($"  pyk1.0123456789abcdef.{secret}  ", out var key));
        Assert.AreEqual("0123456789abcdef", key.KeyId);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("pyk2.a.cHlva29taW4tc2FtcGxlLWZha2Utc2VjcmV0LTAwMDE")]       // 頭が違う
    [DataRow("pyk1.a.AAAAAAAAAAAAAAAAAAAAAA")]                           // 秘密が 16 バイト
    [DataRow("pyk1.a.==")]                                                // = を外すと秘密が空
    [DataRow("pyk1..cHlva29taW4tc2FtcGxlLWZha2Utc2VjcmV0LTAwMDE")]        // 鍵の ID が空
    [DataRow("pyk1.a.b.cHlva29taW4tc2FtcGxlLWZha2Utc2VjcmV0LTAwMDE")]     // 部分が4つ
    [DataRow("pyk1.a.!!!!")]                                              // base64url でない
    public void 形の違う鍵は分けられない(string? token)
    {
        Assert.IsFalse(PyokominKey.TryParse(token, out _));
    }

    [TestMethod]
    [DataRow("=")]
    [DataRow("==")]
    public void 秘密の後ろの等号は外して読む(string padding)
    {
        Assert.IsTrue(PyokominKey.TryParse("pyk1.k1.cHlva29taW4tc2FtcGxlLWZha2Utc2VjcmV0LTAwMDE" + padding, out var key));
        Assert.AreEqual(PyokominKey.Sign(SampleSecret, "abc"), key.Sign("abc"));
    }

    // 仕様書 §3 の例の値（鍵の文字列から分けて印を作る）
    [TestMethod]
    public void 仕様書の例の値と同じ()
    {
        Assert.IsTrue(PyokominKey.TryParse("pyk1.0123456789abcdef.AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8", out var key));
        Assert.AreEqual("0123456789abcdef", key.KeyId);
        Assert.AreEqual("mpubzJ7-ABnshf1zzSdYoh8RLs5GjO_u0ukxD8eslX4", key.Sign("q2XcTestChallenge_-0123456789"));
    }

    [TestMethod]
    public void 鍵の文字にしても秘密は出ない()
    {
        Assert.IsTrue(PyokominKey.TryParse("pyk1.k1.cHlva29taW4tc2FtcGxlLWZha2Utc2VjcmV0LTAwMDE", out var key));
        Assert.IsFalse(key.ToString().Contains("cHlva29", StringComparison.Ordinal));
    }

    // 名乗りの印の決まった値。Web の見本と同じ値になること（Node の crypto と、Web の見本の sign で別々に出した値）
    [TestMethod]
    [DataRow("q2Xc-_abcdefghijklmnopqrstuvwxyz0123456789ABC", "n4ghNymiYAUTLXtHKAJw9J_93ioiU2huXsXf-XHOfx8")]
    [DataRow("あいう", "2mtmJlrKT8vL4sHE4C50OCjWEi4CcmcImexuf7eJcQ8")] // challenge は文字列のまま UTF-8 にする
    public void 名乗りの印は決まった値になる(string challenge, string expected)
    {
        Assert.AreEqual(expected, PyokominKey.Sign(SampleSecret, challenge));
        Assert.IsTrue(PyokominKey.TryParse("pyk1.k1." + Base64Url.EncodeToString(SampleSecret), out var key));
        Assert.AreEqual(expected, key.Sign(challenge));
    }

    [TestMethod]
    public void 印はbase64urlで等号が無い()
    {
        var s = PyokominKey.Sign(SampleSecret, "abc");
        Assert.IsFalse(s.IndexOfAny(['=', '+', '/']) >= 0);
        Assert.AreEqual(43, s.Length); // 32 バイトを = なしで
    }

    // RFC 4231 の試験の値（Web の見本の hmac.test.mjs と同じ値）。文字の中身の物だけ
    [TestMethod]
    [DataRow("0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b", "Hi There", "b0344c61d8db38535ca8afceaf0bf12b881dc200c9833da726e9376c2e32cff7")]
    [DataRow("4a656665", "what do ya want for nothing?", "5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843")]
    public void RFC4231の値と同じ(string keyHex, string data, string macHex)
    {
        var sig = PyokominKey.Sign(Convert.FromHexString(keyHex), data);
        Assert.AreEqual(macHex, Convert.ToHexStringLower(Base64Url.DecodeFromChars(sig)));
    }
}
