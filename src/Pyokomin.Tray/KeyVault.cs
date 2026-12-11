using System.Security.Cryptography;
using System.Text;
using Pyokomin.Client;

namespace Pyokomin.Tray;

/// <summary>鍵の保存の結果</summary>
public enum KeySaveResult
{
    /// <summary>保存した</summary>
    Saved,

    /// <summary>鍵の形が違うので保存しなかった</summary>
    BadForm,

    /// <summary>包めない・書けないので保存できなかった（前の鍵はそのまま）</summary>
    Failed,
}

/// <summary>
/// 連携の鍵の保管（解説 docs/tray.md）。DPAPI（現在のユーザー）で包んで <c>key.bin</c> に置く。
/// 設定の JSON には入れない。読み出した鍵は画面に出さない（つなぐ部品へ渡すだけ）
/// </summary>
public sealed class KeyVault
{
    // DPAPI に添える値（同じユーザーのほかのアプリが同じ形の物を開けにくくするため。秘密ではない）
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Pyokomin.Samples.KeyVault.v1");

    private readonly string _file;
    private readonly AppLog? _log;

    /// <param name="file">鍵のファイル（<see cref="AppPaths.KeyFile"/>）</param>
    /// <param name="log">保存の失敗を書く記録</param>
    public KeyVault(string file, AppLog? log = null)
    {
        _file = file;
        _log = log;
    }

    /// <summary>鍵が保存されているか（開けるかまでは見ない）</summary>
    public bool HasKey => File.Exists(_file);

    /// <summary>
    /// 鍵を保存する（仕様書 §2 の形・前後の空白は外す）。形が違えば保存しない。
    /// 書きかけで止まっても前の鍵が壊れないよう、別のファイルに書いてから入れ替える。
    /// 包めない・書けないときは記録に1行書いて <see cref="KeySaveResult.Failed"/>（落ちない）
    /// </summary>
    public KeySaveResult Save(string token)
    {
        if (!PyokominKey.TryParse(token, out _)) return KeySaveResult.BadForm;
        var plain = Encoding.UTF8.GetBytes(token.Trim());
        try
        {
            var wrapped = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temp = _file + ".tmp";
            File.WriteAllBytes(temp, wrapped);
            File.Move(temp, _file, overwrite: true);
            return KeySaveResult.Saved;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        {
            _log?.Error("鍵を保存できなかった", e);
            return KeySaveResult.Failed;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>
    /// 鍵を読む。無い・開けない（別のユーザーや別の PC で包んだ物・壊れた物）・形が違うときは null
    /// </summary>
    public string? Load()
    {
        byte[] wrapped;
        try
        {
            wrapped = File.ReadAllBytes(_file);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log?.Error("鍵のファイルを読めなかった", e);
            return null;
        }
        byte[] plain;
        try
        {
            plain = ProtectedData.Unprotect(wrapped, Entropy, DataProtectionScope.CurrentUser);
        }
        catch (CryptographicException)
        {
            return null;
        }
        try
        {
            var token = Encoding.UTF8.GetString(plain);
            return PyokominKey.TryParse(token, out _) ? token : null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>
    /// 鍵を消す（無ければ何もしない・フォルダが無くても投げない）。保存の書きかけで残った key.bin.tmp も消す
    /// </summary>
    public void Delete()
    {
        // File.Delete はファイルが無くても投げないが、フォルダが無いと DirectoryNotFoundException を投げるので、先に見る
        if (!Directory.Exists(Path.GetDirectoryName(_file))) return;
        File.Delete(_file);
        File.Delete(_file + ".tmp");
    }
}
