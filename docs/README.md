# 解説の読みかた

この見本のコードを、頭から読まなくても分かるように書いた解説です。
型名・関数名・ファイル名で指しています（行の番号は書いていません。コードを直すとずれるためです）。
仕様書（Pyokomin の「イベントとプロパティ」の仕様書 v1）の節の番号を、§ で添えています。仕様書は、[Pyokomin のサイトの開発者向けのページ](https://pyokomin.com/developers/)で読めます。

## 読む順

1. [architecture.md](architecture.md) … 全体の図。どの部品が何を受け持ち、どうつながっているか
2. [client.md](client.md) … つなぐ部品 `PyokominClient`（名乗り・頼みと返事・上限・つなぎ直し・続きから）
3. [triggers.md](triggers.md) … きっかけの仕組み `TriggerEngine`（届いたイベントとプロパティの変化から、何をするかを決める・外部アプリにいちばん写して使える所）
4. [events-and-properties.md](events-and-properties.md) … 仕様書のイベントとプロパティの全部と、この見本のどこで使っているか
5. [tray.md](tray.md) … 常駐の土台 `TrayApp`（トレイ・設定の窓・鍵・設定・二重起動・記録）
6. [sounds.md](sounds.md) … 効果音のアプリ
7. [speech.md](speech.md) … 読み上げのアプリ
8. [testing.md](testing.md) … 試験の分け方・仮のサーバー・Pyokomin のテストモードで試す
9. [start-your-app.md](start-your-app.md) … 自分のアプリを始める

## ファイルの地図

| 置き場所 | 中身 |
|---|---|
| `src/Pyokomin.Client/PyokominClient.cs` | つなぐ部品。画面を知らない |
| `src/Pyokomin.Client/PyokominKey.cs` | 鍵の文字列を分け、名乗りの印を作る |
| `src/Pyokomin.Client/RateLimiter.cs` | 頼みの回数の上限を守る待ち |
| `src/Pyokomin.Client/Models.cs` | 仕様書の形を写した型（イベント・発言・プロパティ） |
| `src/Pyokomin.Client/Options.cs` | 購読の中身・部品の設定・様子・頼みの失敗 |
| `src/Pyokomin.Tray/TrayApp.cs` | 常駐の土台（トレイ・つなぐ部品の持ち回り） |
| `src/Pyokomin.Tray/SettingsForm.cs` | 設定の窓の枠（共通の「つなぐ」欄） |
| `src/Pyokomin.Tray/KeyVault.cs` | 鍵の保管（Windows の DPAPI） |
| `src/Pyokomin.Tray/SettingsStore.cs` | 設定のファイルの読み書き |
| `src/Pyokomin.Tray/SingleInstance.cs` | 二重起動の防ぎ |
| `src/Pyokomin.Tray/AppLog.cs` | 記録 |
| `src/Pyokomin.Triggers/TriggerEngine.cs` | きっかけの部品（どの行を当てるか・画面も音も知らない） |
| `src/Pyokomin.Client/PropertiesStore.cs` | プロパティの写し |
| `src/Pyokomin.Sounds/SoundTriggers.cs` | 効果音の行をきっかけの部品へ渡す |
| `src/Pyokomin.Sounds/SoundPool.cs` | 同時に鳴らす数の上限 |
| `src/Pyokomin.Sounds/SoundsPage.cs` | 設定の窓の「効果音」の欄 |
| `src/Pyokomin.Speech/SpeechTriggers.cs` | 読み上げのきっかけ（何をどのレーンの声で読むか） |
| `src/Pyokomin.Speech/TextBuilder.cs` | 読む文の組み立て |
| `src/Pyokomin.Speech/SpeechQueue.cs` | 読み上げの待ち行列 |
| `src/Pyokomin.Speech/Engines.cs` | 読み上げ先（VOICEVOX など・COEIROINK・棒読みちゃん） |
| `src/Pyokomin.Speech/WindowsVoiceEngine.cs` | 読み上げ先（Windows の声） |
| `src/Pyokomin.Speech/SpeechPage.cs` | 設定の窓の「読み上げ」の欄 |
| `tools/FakeServer/FakeServer.cs` | 仮のサーバー（Pyokomin の代わり） |

## アプリの中の分け方

効果音と読み上げのアプリは、どちらも同じ分け方にしてあります。

- **きっかけ**（`TriggerEngine`・`SoundTriggers`・`SpeechTriggers`・`TextBuilder`）: 届いたイベントから「何をするか」を決める計算だけをします。音も画面も触りません。**試験はここを見ます**
- **出口**（`SoundPool`・`SpeechQueue`・`ISpeechEngine`）: 音を鳴らす・声で読む所です。試験では差し替えて、送った物を数えます
- **欄**（`SoundsPage`・`SpeechPage`）: 設定の窓に足す画面です
- **組み立て**（各アプリの `Program.cs`）: 常駐の土台の上に、決まり・出口・欄をつなぎます
