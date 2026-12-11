using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace Pyokomin.Tray;

/// <summary>つなぐ先の設定（どのアプリにも共通）。鍵は入れない（<see cref="KeyVault"/>）</summary>
public sealed record ConnectionSettings
{
    /// <summary>つなぐ先（Pyokomin の設定の「連携」に出ている <c>ws://127.0.0.1:&lt;番号&gt;/api/v1/events</c>）。まだ入れていなければ空</summary>
    public string Url { get; init; } = "";

    /// <summary>起動したらつなぐか</summary>
    public bool ConnectOnStart { get; init; } = true;

    /// <summary>Windows の起動と一緒に起動するか（今のユーザーの Run に値を1つ書く・既定は切る・解説 docs/tray.md）</summary>
    public bool StartWithWindows { get; init; }

    /// <summary>つなぐ先の形が合っているか（ws:// か wss:// の URL）</summary>
    public bool TryGetUri(out Uri uri)
    {
        if (Uri.TryCreate(Url.Trim(), UriKind.Absolute, out var u) && u.Scheme is "ws" or "wss")
        {
            uri = u;
            return true;
        }
        uri = null!;
        return false;
    }
}

/// <summary>設定のファイルの中身。共通の <see cref="Connection"/> と、アプリごとの <see cref="App"/></summary>
public sealed record TraySettings<TApp> where TApp : new()
{
    public ConnectionSettings Connection { get; init; } = new();

    public TApp App { get; init; } = new();
}

/// <summary>
/// 設定の読み書き（解説 docs/tray.md）。<c>settings.json</c>（人が読める JSON）。
/// 読めないときは既定の値で始め、読めなかったファイルは <c>settings.json.broken</c> に残す（黙って捨てない）
/// </summary>
public sealed class SettingsStore<TApp> where TApp : new()
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        // 日本語をそのまま書く（人が読めるように）
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    private readonly string _file;
    private readonly AppLog? _log;

    public SettingsStore(string file, AppLog? log = null)
    {
        _file = file;
        _log = log;
    }

    /// <summary>
    /// 読む。無ければ既定の値。開けない・形が違うときも既定の値で始めて記録に1行（落ちない）。
    /// 形が違うファイルは .broken へ写して残す。欄が null なら、その欄は既定の値に戻す
    /// </summary>
    public TraySettings<TApp> Load()
    {
        string text;
        try
        {
            text = File.ReadAllText(_file);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return new TraySettings<TApp>();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log?.Error("設定のファイルを開けなかったので、既定の値で始めます", e);
            return new TraySettings<TApp>();
        }
        TraySettings<TApp>? read;
        try
        {
            read = JsonSerializer.Deserialize<TraySettings<TApp>>(text, Json);
        }
        catch (JsonException e)
        {
            _log?.Error("設定のファイルの形が違うので、既定の値で始めます", e);
            KeepBroken();
            return new TraySettings<TApp>();
        }
        return Normalize(read);
    }

    /// <summary>
    /// 書く。書きかけで止まっても前の設定が壊れないよう、別のファイルに書いてから入れ替える。
    /// 書けなければ記録に1行書いて false（落ちない）
    /// </summary>
    public bool TrySave(TraySettings<TApp> settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temp = _file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, Json));
            File.Move(temp, _file, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log?.Error("設定を保存できなかった", e);
            return false;
        }
    }

    /// <summary>形が違うファイルを .broken に写して残す。写せなくても止めない</summary>
    private void KeepBroken()
    {
        try
        {
            File.Copy(_file, _file + ".broken", overwrite: true);
            _log?.Info("元のファイルは settings.json.broken に残した");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log?.Error("元のファイルを settings.json.broken に残せなかった", e);
        }
    }

    /// <summary>null の欄（"app": null など）を既定の値に戻す</summary>
    private static TraySettings<TApp> Normalize(TraySettings<TApp>? read)
    {
        if (read is null) return new TraySettings<TApp>();
        // JSON の null は、null を許さない型の欄にも入る（読んだあとに戻す）
        var connection = (ConnectionSettings?)read.Connection ?? new ConnectionSettings();
        connection = connection with { Url = (string?)connection.Url ?? "" };
        var app = (TApp?)read.App ?? new TApp();
        return new TraySettings<TApp> { Connection = connection, App = app };
    }
}
