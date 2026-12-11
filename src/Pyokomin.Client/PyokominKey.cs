using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Pyokomin.Client;

/// <summary>
/// 連携の鍵（仕様書 §2）。<c>pyk1.&lt;鍵のID&gt;.&lt;秘密&gt;</c> の形の文字列を分けた物。
/// 秘密は鍵の文字列の3つ目の部分を base64url（<c>=</c> なし）として開いた 32 バイト。
/// </summary>
/// <remarks>
/// 鍵そのものは送らない。名乗りでは <see cref="Sign"/> の印だけを送る（仕様書 §2「鍵の扱い」）。
/// <see cref="ToString"/> は秘密を出さない（記録や画面にうっかり出さないため）。
/// </remarks>
public sealed class PyokominKey
{
    /// <summary>鍵の文字列の頭（仕様書 §2 の形）</summary>
    public const string Prefix = "pyk1";

    /// <summary>秘密の長さ（バイト・仕様書 §3）</summary>
    public const int SecretLength = 32;

    private readonly byte[] _secret;

    private PyokominKey(string keyId, byte[] secret)
    {
        KeyId = keyId;
        _secret = secret;
    }

    /// <summary>鍵の ID（鍵の文字列の2つ目の部分）。名乗りの <c>keyId</c> に入れる</summary>
    public string KeyId { get; }

    /// <summary>
    /// 鍵の文字列を分ける。形が違えば false。
    /// 前後の空白は外す（貼り付けたときに付きやすいため）。秘密の後ろの <c>=</c> も外して読む（仕様書 §2）。
    /// </summary>
    public static bool TryParse(string? token, [NotNullWhen(true)] out PyokominKey? key)
    {
        key = null;
        if (string.IsNullOrWhiteSpace(token)) return false;
        var parts = token.Trim().Split('.');
        if (parts.Length != 3 || parts[0] != Prefix || parts[1].Length == 0) return false;
        // 秘密は「= なし」だが、付いていたら外して読んでよい（仕様書 §2）
        var secretText = parts[2].TrimEnd('=');
        if (secretText.Length == 0) return false;
        byte[] secret;
        try
        {
            secret = Base64Url.DecodeFromChars(secretText);
        }
        catch (FormatException)
        {
            return false;
        }
        if (secret.Length != SecretLength) return false;
        key = new PyokominKey(parts[1], secret);
        return true;
    }

    /// <summary>
    /// 名乗りの印（仕様書 §3）: <paramref name="challenge"/> の文字列そのものの UTF-8 のバイトに、
    /// 秘密で HMAC-SHA256 をかけ、base64url（<c>=</c> なし）にした文字列。challenge を base64 として開かない。
    /// </summary>
    public string Sign(string challenge) => Sign(_secret, challenge);

    /// <summary>秘密のバイトから印を作る（試験と、鍵の文字列を持たない使い方のため）</summary>
    public static string Sign(ReadOnlySpan<byte> secret, string challenge)
    {
        ArgumentNullException.ThrowIfNull(challenge);
        var mac = HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(challenge));
        return Base64Url.EncodeToString(mac);
    }

    /// <summary>秘密を出さない</summary>
    public override string ToString() => $"{Prefix}.{KeyId}.(伏せた)";
}
