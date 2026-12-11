using System.Security;
using Microsoft.Win32;

namespace Pyokomin.Tray;

/// <summary>
/// Windows の起動と一緒に起動する登録の読み書き（解説 docs/tray.md）。
/// 試験では差し替える（本物は <see cref="WindowsStartupRegistry"/>）
/// </summary>
public interface IStartupRegistry
{
    /// <summary>値を読む（無ければ null）</summary>
    string? Read(string name);

    /// <summary>値を書く</summary>
    void Write(string name, string value);

    /// <summary>値を消す（無ければ何もしない）</summary>
    void Delete(string name);
}

/// <summary>
/// 本物の登録。今のユーザーの Run（<c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>）だけを開く。
/// 名前を指した値だけを読み書きし、ほかの値は読まない・触らない
/// </summary>
public sealed class WindowsStartupRegistry : IStartupRegistry
{
    /// <summary>今のユーザーの Run の場所</summary>
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public string? Read(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: false);
        return key?.GetValue(name) as string;
    }

    public void Write(string name, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        key.SetValue(name, value, RegistryValueKind.String);
    }

    public void Delete(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }
}

/// <summary>登録を合わせた結果</summary>
public enum StartupResult
{
    /// <summary>もう合っていたので書かなかった</summary>
    Unchanged,

    /// <summary>書いた（読み戻して同じだった）</summary>
    Written,

    /// <summary>自分の値を消した</summary>
    Removed,

    /// <summary>書けなかった・消せなかった・読み戻しが違った</summary>
    Failed,
}

/// <summary>
/// Windows の起動と一緒に起動する登録を、設定に合わせる（解説 docs/tray.md）。
/// 値の名前は「Pyokomin.Samples.&lt;アプリ名&gt;」の1つだけで、中身は exe の道を引用符で囲んだ物（道に空白があっても起動できるように）。
/// 起動したときと保存したときに呼ぶ: 入れてあって値が今の道と違えば書き直す（exe を動かしたとき）・切ってあって値が残っていれば消す・同じなら書かない。
/// 書いたら読み戻して確かめる。登録の失敗（権限・守り・入出力）は投げずに <see cref="StartupResult.Failed"/> を返す
/// </summary>
public sealed class StartupRegistration(IStartupRegistry registry, string appName, string exePath)
{
    /// <summary>値の名前（このアプリの1つだけ）</summary>
    public string ValueName { get; } = $"{AppPaths.Root}.{appName}";

    /// <summary>書く中身（exe の道を引用符で囲んだ物）</summary>
    public string Command { get; } = $"\"{exePath}\"";

    /// <summary>失敗したときの例外の種類（記録用・道は入れない）</summary>
    public string? LastFailure { get; private set; }

    /// <summary>設定に合わせる</summary>
    public StartupResult Apply(bool enabled)
    {
        LastFailure = null;
        try
        {
            var current = registry.Read(ValueName);
            if (enabled)
            {
                if (current == Command) return StartupResult.Unchanged;
                registry.Write(ValueName, Command);
                if (registry.Read(ValueName) == Command) return StartupResult.Written;
                LastFailure = "読み戻した値が違う";
                return StartupResult.Failed;
            }
            if (current is null) return StartupResult.Unchanged;
            registry.Delete(ValueName);
            if (registry.Read(ValueName) is null) return StartupResult.Removed;
            LastFailure = "消したあとも値が残っている";
            return StartupResult.Failed;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or IOException)
        {
            LastFailure = e.GetType().Name;
            return StartupResult.Failed;
        }
    }
}
