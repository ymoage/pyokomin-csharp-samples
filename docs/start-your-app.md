# 自分のアプリを始める

この見本を写して、自分の外部アプリを作る手順です。

## 1. 部品だけを使う（コンソールの例）

`src/Pyokomin.Client` を自分のプロジェクトから参照します（フォルダごと写して、プロジェクトの参照に足す）。
Windows に縛られないので、コンソールのアプリからも使えます。

```csharp
using Pyokomin.Client;

await using var client = new PyokominClient(new PyokominClientOptions
{
    Url = new Uri("ws://127.0.0.1:18080/api/v1/events"), // Pyokomin の設定の「連携」に出ているつなぐ先
    Token = Environment.GetEnvironmentVariable("PYOKOMIN_KEY") ?? "", // 鍵はコードに書かない（下の「鍵の置き方」）
});

client.StatusChanged += s => Console.WriteLine($"様子: {s.State} {s.Reason}");
client.On<ChatMessageData>(EventTypes.ChatMessage, (ev, data) =>
{
    // 本文は配信を見ている誰でも書ける文字。画面に出すときは文字として扱う
    var text = string.Concat(data.Message.Segments?.Select(s => s.Text) ?? []);
    Console.WriteLine($"{data.Message.Author.Handle}: {text}");
});
client.StatusChanged += async s =>
{
    // 最初に開いたときに購読する（つなぎ直しでは、部品が resumeFrom を付けて送り直す）
    if (s.State == ClientState.Open && client.LastEventId is null) await client.SubscribeAsync(new SubscribeOptions());
};

client.Connect();
Console.ReadLine();
```

- コンソールでは `SynchronizationContext` が無いので、聞き手は受け取りの線でそのまま呼ばれます。
- 頼みは `PyokominClient.GetPropertiesAsync`（いまの様子）・`PyokominClient.GetHistoryAsync`（過去の発言）などもあります。詳しくは [client.md](client.md) を見てください。

## 2. 常駐アプリを作る（TrayApp の雛形）

`src/Pyokomin.Client` と `src/Pyokomin.Tray` を参照した Windows Forms のアプリ（出力の種類は WinExe・`net10.0-windows10.0.19041.0`）を作り、`Program.cs` を次の形にします。
効果音（`src/Pyokomin.Sounds/Program.cs`）と読み上げ（`src/Pyokomin.Speech/Program.cs`）が、この形の実物です。

```csharp
using Pyokomin.Client;
using Pyokomin.Tray;

internal static class Program
{
    [STAThread]
    private static int Main() => TrayApp<MySettings>.Run("MyApp", "わたしのアプリ", Setup);

    private static void Setup(TrayApp<MySettings> app)
    {
        // 設定の窓に自分の欄を足す（UserControl なら何でもよい）
        app.SettingsWindow.AddPage("わたしの欄", new UserControl());

        app.ClientCreated += client =>
        {
            // プロパティの写しは土台が作って持つ（app.Properties）。イベントは写しから聞く（写しに当ててから流れる）。
            // 聞き手は画面の線で呼ばれる
            var store = app.Properties!;
            store.EventReceived += ev =>
            {
                if (ev.Type == EventTypes.ChatMessage) app.Log.Info("発言が届いた");
            };
        };
    }
}

/// <summary>settings.json の app の欄（app.SaveApp で保存）</summary>
public sealed record MySettings
{
    public bool Enabled { get; init; } = true;
}
```

- アプリの名前（`"MyApp"`）は、設定と記録のフォルダの名前と、二重起動の防ぎの名前に使います。ほかのアプリと重ならない名前にしてください。
- 記録（`TrayApp.Log`）には、鍵・本文・名前・ID・ファイルの道を書かないでください（[tray.md](tray.md) の「記録」）。

## 3. きっかけの部品を使う（Pyokomin.Triggers）

「スパチャが来たら」「同時視聴者数が 1000 を超えたら」のように、出来事で何かをするアプリなら、きっかけの部品をそのまま使えます。
二重や取りこぼしを作らない決まり（送り直し・リプレイ・テストの配信・しきいの元の値 など）が、部品の中にそろっています。
`src/Pyokomin.Triggers` を参照し、常駐アプリなら次の形にします。詳しくは [triggers.md](triggers.md) にあります。

```csharp
using Pyokomin.Tray;
using Pyokomin.Triggers;

internal static class Program
{
    [STAThread]
    private static int Main() => TrayApp<MySettings>.Run("MyTriggers", "わたしのきっかけ", Setup);

    private static void Setup(TrayApp<MySettings> app)
    {
        app.ClientCreated += client =>
        {
            var engine = new TriggerEngine<string>(app.Properties!)
            {
                Rules =
                [
                    new(new Trigger(TriggerKind.Superchat), "スパチャ"),
                    new(new Trigger(TriggerKind.Viewers, Threshold: 1000), "1000人", GapSeconds: 0),
                ],
            };
            // 当たった行の Payload（ここでは文字）で何をするかは、使う側が決める
            engine.Fired += m => app.Log.Info($"{m.Rule.Payload} が当たった");
        };
    }
}

/// <summary>settings.json の app の欄</summary>
public sealed record MySettings;
```

購読は、きっかけに要る種類だけにできます（`TriggerEngine.SubscriptionFor`）。開いたときに `client.SubscribeAsync` で送ってください（効果音の `src/Pyokomin.Sounds/Program.cs` が実物です）。

## 4. 鍵の置き方

- 鍵は、Pyokomin の設定の「連携」で作ります。その鍵があれば、だれでもその PC の Pyokomin から出来事を受け取れます。
- **コードや設定のファイルに平文で書かないでください**。リポジトリに入れると、公開したときに漏れます。
- 常駐アプリなら、この見本の `KeyVault` をそのまま使えます。Windows の DPAPI（いまのユーザー）で包んで保存するので、別のユーザーや別の PC では開けません。`TrayApp` を使えば、設定の窓で鍵を貼るだけで `KeyVault` に入ります。
- コンソールのアプリなら、環境の変数などから読み、コードに書かないでください。
- 鍵の形の例は、仕様書 §3 の例（`pyk1.0123456789abcdef.AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8`）だけを使ってください。これは本物の鍵ではありません。
- 鍵を取り消すと、その鍵でつないでいる外部アプリはすぐ切れます（閉じる番号 4409）。

## 5. OBS などに出したいとき

画面に出す物を作るときは、Web の見本（ブラウザで動く見本）のほうが向いています。この C# の見本は、音や声のように、画面の外で何かをする常駐アプリの見本です。
