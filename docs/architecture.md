# 見本の作り（全体の図）

この見本が、どんな部品でできていて、部品どうしがどうつながっているかを図で示します。
図の下には、同じことを文でも書いてあります（図が出ない所で読むときは、文のほうを読んでください）。

コードの読み方の順番と、ファイルの一覧は [docs/README.md](README.md) にあります。

---

## 1. 全体の図

```mermaid
flowchart LR
  P["Pyokomin<br>（サーバー）"]
  subgraph APP["この見本（Windows の常駐アプリ）"]
    direction LR
    C["つなぐ部品<br>Pyokomin.Client"]
    T["常駐の土台<br>Pyokomin.Tray"]
    subgraph APPS["アプリ"]
      direction TB
      S["効果音<br>Pyokomin.Sounds"]
      R["読み上げ<br>Pyokomin.Speech"]
    end
  end
  E["読み上げソフト<br>（VOICEVOX など）"]
  P <-- "WebSocket" --> C
  T -- "つなぐ部品を作って持つ" --> C
  C -- "イベントを配る" --> APPS
  APPS -- "欄を足す・設定を保存" --> T
  R -- "HTTP" --> E

  classDef copy fill:#d9f2e3,stroke:#1f8a4c,color:#123;
  classDef change fill:#ffe3ef,stroke:#c0296b,color:#311;
  classDef server fill:#eeeeee,stroke:#777,color:#222;
  class C,T copy;
  class S,R change;
  class P,E server;
```

色の意味: **緑**はそのまま写して使う所、**桃色**は作るアプリごとに変える所、灰色は外の物です。

**文で書くと:**

- いちばん外にあるのが **Pyokomin**（サーバー）です。Pyokomin は同じ PC の中で WebSocket の口を開いています（仕様書 §2・§3）。
- その口につなぐのが **つなぐ部品** `PyokominClient`（`src/Pyokomin.Client`）です。名乗り・頼みと返事・回数の上限・つなぎ直し・続きからを受け持ち、届いたイベントを種類ごとに配ります。画面のことは何も知らず、Windows にも縛られません（`net10.0`）。**そのまま写して使えます。**
- つなぐ部品を作って持ち回るのが **常駐の土台** `TrayApp`（`src/Pyokomin.Tray`）です。タスクトレイのアイコン・設定の窓の枠・鍵の保管・設定の保存・二重起動の防ぎ・記録を受け持ちます。**これもそのまま写して使えます。**
- 土台の上に載るのが **アプリ** です。効果音（`src/Pyokomin.Sounds`）と読み上げ（`src/Pyokomin.Speech`）があります。アプリは、届いたイベントで何をするかを決め、設定の窓に自分の欄を足します。**アプリは、作るものに合わせて変える所です。**
- 読み上げのアプリは、読み上げソフト（VOICEVOX など）に HTTP で文を渡します。

---

## 2. 層と、層どうしの約束

```mermaid
flowchart TB
  subgraph L1["つなぐ部品（PyokominClient）"]
    C1["Connect・CloseAsync<br>RequestAsync・SubscribeAsync<br>EventReceived・On"]
  end
  subgraph L2["常駐の土台（TrayApp）"]
    T1["Run・ClientCreated<br>SettingsForm.AddPage・SaveApp"]
  end
  subgraph L3["アプリ"]
    D["きっかけ<br>TriggerEngine（SoundTriggers・SpeechTriggers）"]
    O["出口<br>SoundPool・SpeechQueue"]
    V["欄<br>SoundsPage・SpeechPage"]
  end
  L2 --> L1
  L3 --> L2
  D --> O
```

**文で書くと:**

- **つなぐ部品**が外に出すのは「つなぐ・切る」（`PyokominClient.Connect`・`PyokominClient.CloseAsync`）、「頼む」（`PyokominClient.RequestAsync`・`PyokominClient.SubscribeAsync` など）、「イベントを聞く」（`PyokominClient.EventReceived`・`PyokominClient.On`）の3つだけです。聞き手は、部品を作ったときの `SynchronizationContext` で呼ばれます（画面の線で作れば、画面の線で呼ばれます）。
- **常駐の土台**とアプリの約束は、次の4つです。
  - `TrayApp.Run`: 常駐を始める（二重起動を見て、トレイを出し、つなぐ）
  - `TrayApp.ClientCreated`: つなぐ部品を作った（ここでアプリがイベントの聞き手を付ける）
  - `SettingsForm.AddPage`: 設定の窓にアプリの欄を足す
  - `TrayApp.SaveApp`: アプリの設定を保存する
- **アプリ**は3つに分かれています。
  - きっかけ（`TriggerEngine`・アプリごとに `SoundTriggers`・`SpeechTriggers`）: プロパティの写し（`PropertiesStore`）を聞き、届いたイベントから何をするかを決める計算だけ。試験はここを見ます（`src/Pyokomin.Triggers`）
  - 出口（`SoundPool`・`SpeechQueue`）: 鳴らす・読む所。試験では差し替えて数えます
  - 欄（`SoundsPage`・`SpeechPage`）: 設定の窓に足す画面

---

## 3. 1つの発言が、音や声になるまで

```mermaid
sequenceDiagram
  participant P as Pyokomin
  participant C as PyokominClient
  participant A as アプリの Program
  participant D as 決まり
  participant O as 出口
  P->>C: chat.message（発言1件）
  C->>A: EventReceived（画面の線で）
  A->>D: Decide（イベント・設定）
  D-->>A: 鳴らす行／読む物（無ければ null）
  A->>O: TryPlay／Enqueue
  O->>O: 鳴らす／順に読む
```

**文で書くと:**

1. Pyokomin が発言を1件送ります（`chat.message`・仕様書 §5-3）。
2. つなぐ部品が受け取り、`PyokominClient.EventReceived` でアプリに渡します。
3. 常駐の土台が持つプロパティの写し（`PropertiesStore`）が、イベントを写しに当ててから、きっかけの部品（`TriggerEngine`）へ流します。
4. 決まりは、鳴らす行（効果音）か読む物（読み上げ）を返します。何もしないときは `null` です。
5. アプリは、出口（`SoundPool.TryPlay` か `SpeechQueue.Enqueue`）に渡します。読み上げは待ち行列で1つずつ順に読みます。

---

## 4. 名乗りと、つなぎ直し

```mermaid
sequenceDiagram
  participant C as PyokominClient
  participant P as Pyokomin
  C->>P: WebSocket でつなぐ
  P->>C: auth.challenge（毎回ちがう文字）
  C->>P: auth（鍵の ID と印）
  P->>C: auth.ok（見せる範囲）
  P->>C: properties（いまの様子の全部）
  C->>P: subscribe（購読）
  P->>C: subscribed
  Note over C,P: 切れた
  C->>C: 間を空ける（1 秒・2 秒・4 秒…上限 30 秒）
  C->>P: つなぎ直して名乗る
  C->>P: subscribe（resumeFrom: 最後に受け取った eventId）
  P->>C: subscribed（resume: ok か gap）と、抜けた分（resent）
```

**文で書くと:**

- つなぐと、Pyokomin が毎回ちがう文字（`challenge`）を送ってきます。つなぐ部品は、鍵の秘密でその文字に印を付けて名乗ります。鍵そのものは送りません（仕様書 §3）。
- 名乗りが通ると、いまの様子の全部（`properties`）が届きます。そのあとで購読を送ります（仕様書 §6）。
- 切れたら、間を空けてつなぎ直し、最後に受け取ったイベントの `eventId` を `resumeFrom` に入れて購読し直します。Pyokomin がその続きを持っていれば `ok` と、抜けた分が `resent` 付きで届きます。持っていなければ `gap` です（仕様書 §8）。
- 鍵が取り消された（4409）・鍵が合わない（4401）ときは、つなぎ直しをやめます。

詳しくは [client.md](client.md) にあります。

---

## 5. 変えたい事と、触るファイル

| 変えたい事 | 触る所 |
|---|---|
| きっかけの種類を足す | `TriggerKind` に値を足し、`TriggerEngine` の見分けに足す。効果音の欄の言葉は `SoundsPage.EventNames` |
| 読む文の型や読み方を変える | `SpeechTemplates`（型の既定）・`TextBuilder.Build`（差し込み）・`TextBuilder.BodyOf`（本文の部品） |
| 呼び名で読む | `TextBuilder.NameOf`（[speech.md](speech.md) の「呼び名で読みたいとき」） |
| 読み上げ先を足す | `ISpeechEngine` を書き、`EngineKind` に値を足して、読み上げのアプリの `Program.cs` で作る |
| 設定の窓に欄を足す | `UserControl` を作って `SettingsForm.AddPage` に渡す |
| 新しい常駐アプリを作る | `TrayApp.Run` と `TrayApp.ClientCreated` の雛形（[start-your-app.md](start-your-app.md)） |
| 部品だけ自分のアプリへ写す | `src/Pyokomin.Client` を参照する（[start-your-app.md](start-your-app.md)） |
