namespace Pyokomin.Tray;

/// <summary>
/// アプリごとの置き場所（解説 docs/tray.md の「置き場所」）。
/// 設定と鍵は <c>%APPDATA%\Pyokomin.Samples\&lt;アプリ名&gt;</c>、記録は <c>%LOCALAPPDATA%\Pyokomin.Samples\&lt;アプリ名&gt;\logs</c>
/// </summary>
public sealed class AppPaths
{
    /// <summary>置き場所の頭のフォルダの名前</summary>
    public const string Root = "Pyokomin.Samples";

    /// <param name="appName">アプリの名前（フォルダの名前と、二重起動の防ぎの名前に使う）</param>
    /// <param name="roaming">設定の親（既定は %APPDATA%・試験では仮のフォルダ）</param>
    /// <param name="local">記録の親（既定は %LOCALAPPDATA%・試験では仮のフォルダ）</param>
    public AppPaths(string appName, string? roaming = null, string? local = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appName);
        if (appName.IndexOfAny([.. Path.GetInvalidFileNameChars(), '\\', '/']) >= 0)
        {
            throw new ArgumentException("アプリの名前にフォルダの名前に使えない文字があります", nameof(appName));
        }
        AppName = appName;
        roaming ??= Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        local ??= Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        SettingsFolder = Path.Combine(roaming, Root, appName);
        LogFolder = Path.Combine(local, Root, appName, "logs");
    }

    /// <summary>アプリの名前</summary>
    public string AppName { get; }

    /// <summary>設定と鍵のフォルダ</summary>
    public string SettingsFolder { get; }

    /// <summary>設定のファイル（人が読める JSON・鍵は入れない）</summary>
    public string SettingsFile => Path.Combine(SettingsFolder, "settings.json");

    /// <summary>鍵のファイル（DPAPI で包んだ物）</summary>
    public string KeyFile => Path.Combine(SettingsFolder, "key.bin");

    /// <summary>記録のフォルダ</summary>
    public string LogFolder { get; }
}
