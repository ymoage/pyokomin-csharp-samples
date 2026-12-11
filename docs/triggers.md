# きっかけの仕組み（Pyokomin.Triggers）

`src/Pyokomin.Triggers` は、届いたイベントとプロパティの変化から「いま何をするか」を1つ決める部品です。
画面も音も知らず、Windows にも縛られません（`net10.0`）。効果音と読み上げはどちらもこの部品を使っていて、**外部アプリを作るときに、いちばんそのまま写して使える所**です。

- 部品の本体: `src/Pyokomin.Triggers/TriggerEngine.cs`（決まり）・`src/Pyokomin.Triggers/Triggers.cs`（種類と行の形）
- 部品が聞くプロパティの写し: `PropertiesStore`（[client.md](client.md)）
- 試験: `test/Pyokomin.Triggers.Tests/TriggerEngineTests.cs`
- どのイベントとプロパティを、この見本のどこで使っているかは [events-and-properties.md](events-and-properties.md)

---

## 1. 使いかた

行（`TriggerRule`）に、きっかけ（`Trigger`）と、ぶら下げたい物（何でもよい・型は使う側が決める）を入れて、部品に渡します。

```csharp
var store = new PropertiesStore(client);              // 写し（常駐の土台なら TrayApp.Properties がある）
var engine = new TriggerEngine<string>(store);
engine.Rules =
[
    new(new Trigger(TriggerKind.Superchat), "スパチャの音.wav"),                   // 上の行が勝つ
    new(new Trigger(TriggerKind.Lane, LaneName: "質問"), "質問の音.wav"),
    new(new Trigger(TriggerKind.Viewers, Threshold: 1000), "1000人.wav", GapSeconds: 0),
];
engine.Fired += m => Console.WriteLine($"{m.Rule.Payload} を鳴らす（{m.Event.Type}）");
```

- 効果音は、行に音の行（`SoundRule`）をぶら下げています（`SoundTriggers`）
- 読み上げは、行にレーンの声（`LaneVoice`）をぶら下げています（`SpeechTriggers`）
- `TriggerEngine.Fired` は、写しの `PropertiesStore.EventReceived` と同じ線で呼ばれます（常駐の土台では、画面の線）。聞き手の中で画面を触れます
- 購読は `TriggerEngine.SubscriptionFor` で、きっかけに要る種類だけにできます（仕様書 §6）

---

## 2. 1つのイベントが、音や声になるまで

```mermaid
sequenceDiagram
  participant C as つなぐ部品 PyokominClient
  participant S as 写し PropertiesStore
  participant E as きっかけ TriggerEngine
  participant A as アプリ（効果音・読み上げ）
  C->>S: イベント（EventReceived）
  S->>S: 写しに当てる（Apply）。変われば Changed（Before と After）
  S->>E: Changed: しきいを越えた数を拾っておく
  S->>E: 写しに当てたあとのイベント（EventReceived）
  E->>E: 当てない物を外す（resent・テストの配信・テストの配信が開いている間のほかの配信）
  E->>E: 見分け: 合う行を全部さがす（MatchesEvent）
  E->>E: 一番上の行を選ぶ（Order）
  E->>E: 間の中なら当てない（GapSeconds）
  E->>A: Fired（選んだ行と、きっかけのイベント）
  A->>A: 出口（鳴らす・読む）
```

**文で書くと:**

1. **受け取る**: つなぐ部品がイベントを受け取り、写しへ渡します。
2. **写しに当てる**: 写しはイベントを当ててから、アプリ（ここでは部品）へ流します。発言を見分けるときには、その前の `lanes.changed` が必ず写しに入っています（聞き手を付けた順番に頼らず、形で守る）。プロパティが変わったら、先に `PropertiesStore.Changed` で Before と After を知らせます。
3. **見分け**: 部品は対応表の行を上から見て、イベントに合う行を全部さがします。
4. **一番上の行**: 合う行が複数あれば1つ選びます（`TriggerEngine.Order`）。1つのイベントで当てるのは1行だけです（同じ出来事で音が重ならないように）。
5. **間**: 選んだ行が、前に当たってから `TriggerRule.GapSeconds` たっていなければ、当てません。**下の行へは回しません**（間の中だからと別の音が鳴る、を作らない）。
6. **出口**: `TriggerEngine.Fired` で使う側に知らせます。音を鳴らす（`SoundPool`）・声で読む（`SpeechQueue`）は使う側の仕事です。読み上げは、追いつかないときに古い普通の発言を捨てて最新を読みます（読み上げが遅れると、いまの画面とずれていくため・[speech.md](speech.md) の「待ち行列」）。

---

## 3. 二重や取りこぼしを作らない決まり

コードの該当の所にも、同じわけを日本語のコメントで書いてあります（`TriggerEngine`・`PropertiesStore`・`SpeechTriggers`・`SubscriptionKeeper`）。

| 決まり | わけ | 仕様書 |
|---|---|---|
| 続きからの送り直し（`resent`）では当てない | つなぎ直すと、切れていた間の分が `resent` 付きでまとめて届きます。当てると、昔の音がまとめて鳴ります | §8 |
| しきいは、つないだとき（つなぎ直しも）と配信が初めて見えたときの値を元にするだけで、当てない | つないだ時点で既に超えている数で鳴らないように。`properties` が届いたら（変化の知らせは all）元の値を取り直します | §7-2・§8 |
| しきいの数が `null` の間は数えない（`null` をまたいで、最後に数えた値と比べる） | YouTube の数は読めないと `null` になります。写しは `null` もそのまま映すので、またぐための「最後に数えた値」は使う側（部品）が持ちます。閉じた配信では捨て、all（つないだとき・つなぎ直したとき・読み直したとき）では写しの値で置き直します（比べはしません） | §7-2 |
| もらった側のギフトの行（`giftReceived`）では当てない | 1回のギフトで、贈った行と、もらった人数分の行が届きます。贈った側の1回で当てます | §5-3 |
| リプレイの発言（`origin` が `replay`）では当てない | 過去の発言で鳴らないように。購読も `origins` を live だけにしています | §5-3・§6 |
| テストの配信（外枠に `test`）は選べる（`TriggerEngine.IncludeTestStream`） | テストモードで試すときは当て、本番の配信だけにしたいときは外します | §4-2・§14 |
| テストの配信が開いている間は、テストの配信だけで当てる（`TriggerEngine.TestStreamOnlyWhileOpen`・既定 true）。テストの配信は info.test が true か、videoId が test- で始まる配信。閉じたら元に戻る | 本物の配信を開いたままテストモードで試すと、両方が混ざって見比べられません | §7-2・§14 |
| `chat.deleted` の発言は、まだ読んでいなければ待ち行列から外す（読み上げ） | 消された発言を読まないように。受け取っていない ID も混ざるので、知らない ID は無視します（`SpeechTriggers.Deleted`） | §5-2 |
| `share.arrived` の `own`（自分が上げた物）では当てない | 自分の操作で自分に鳴らないように | §5-5 |
| `chat.effect` の `kind` は見ない（全部で1つのきっかけ） | `kind` は YouTube の作りによって変わり、保証されません | §5-4 |
| レーンは名前で覚え、写しのその配信のレーンの一覧で ID を引く | レーンの ID はチャンネルごとに別です。ID で覚えると、別のチャンネルの配信で何も当たらなくなります | §7-1 |
| 切れている間に対応表を変えたら、次に開いたときに購読し直す | つなぎ直しでは、つなぐ部品が前の購読を送り直すだけです。足した種類が届かなくなるのを防ぎます（`SubscriptionKeeper`・Pyokomin.Tray にあり、効果音と読み上げで共通） | §6・§8 |
| 購読の印は送れてから下ろす（送れなければ、次に開いたときにまた送る） | 先に下ろすと、最初の1回が断られたとき（切れた・上限）に二度と送られず、何も届かないままになります（`SubscriptionKeeper`） | §6・§11 |
| 写しに当ててから流す | 発言のレーンを引くとき、その前の `lanes.changed` が写しに入っているように（`PropertiesStore.EventReceived`） | §5-1 |

---

## 4. イベントをきっかけにする形と、プロパティの変化をきっかけにする形

| | イベントをきっかけにする | プロパティの変化をきっかけにする |
|---|---|---|
| 例 | スパチャ・初コメ・レーン・演出・共有・配信の始まりと終わり | 同時視聴者数・高評価・コメント数がしきいを超えた |
| 見る物 | 届いたイベントそのもの（`chat.message` の欄など） | 写しの `PropertiesStore.Changed` の Before と After（`PropertyChange`） |
| 1回の目安 | 1通のイベントで1回 | N 以下から N を超えたときに1回（超えたままでは当てない・N 以下に戻ったらまた当たる） |
| 元の値 | 要らない | 要る（つないだとき・初めて見えた配信の値は元にするだけ） |
| 部品の中 | `TriggerEngine.MatchesEvent` の見分け | `TriggerEngine.OnChanged` で越えた数を拾い、同じイベントの見分けで当てる |

プロパティの変化は、イベント（`counters.changed` など）を写しに当てたときに出ます。部品は変化を「きっかけのイベント」（`PropertyChange.Source`）と結んで覚え、そのイベントを見分けるときに使います。こうすると、しきいでも「送り直しでは当てない」「テストの配信は選べる」「1つのイベントで1行」の決まりが、イベントと同じ1か所で効きます。

---

## 5. 合う行が複数あるときの選び方

- `TriggerOrder.RuleOrder`（既定・効果音）: 対応表の上の行が勝ちます。利用者が表の並びで決めます。
- `TriggerOrder.LaneOrder`: その配信のレーンの並び（写しの `PropertiesStore.LanesOf`）で先のレーンの行が勝ちます。1つだけ選びたいけれど、並びは Pyokomin のレーンの並びに合わせたいときに使います。
- `TriggerOrder.All`（読み上げ）: 合った行を**全部**返します。並びはその配信のレーンの並び → 表の順です（レーンでない行は、レーンの行のあと）。間の中の行だけを外し、ほかは返します（1行だけ選ぶ並べ方と違い、下の行へ回す話はありません）。読み上げは「発言が「すべて」と質問のレーンの両方に合ったら、両方の声で読む」ためにこれを使います。読み上げの行は間を 0 にしているので、同じレーンの発言が続いても全部読みます（並べて順に読むのは `SpeechQueue`）。

### 知らせは1つか、全部か

| 並べ方 | 出る知らせ | 1つのイベントで | 呼ぶ計算 |
|---|---|---|---|
| `TriggerOrder.RuleOrder`・`TriggerOrder.LaneOrder` | `TriggerEngine.Fired`（`TriggerMatch<T>` を1つ） | 多くても1回 | `TriggerEngine.Evaluate` |
| `TriggerOrder.All` | `TriggerEngine.FiredAll`（`TriggerMatch<T>` の並び） | 合った行が1つ以上のとき1回 | `TriggerEngine.EvaluateAll` |

並べ方と違う方を呼ぶと `InvalidOperationException` を投げます（`TriggerOrder.All` のときに1行だけ選ぶと、2つ目からの行が黙って消えるため）。当てない決まり（送り直し・リプレイ・テストの配信・もらった側のギフトの行・自分の共有）は、どちらも同じ1か所で効きます。

---

## 6. 新しいきっかけを足す（通しの例）

例として「メンバーの発言」（書いた人が メンバー）を足します。コードの中にも、足す所に「ここに足す」とコメントがあります。

**見る欄**: 発言（`chat.message`）の `message.author.role` が `member`（仕様書 §5-3）。発言のきっかけなので、購読の `chat.message` で届きます。

1. **種類を足す**（`src/Pyokomin.Triggers/Triggers.cs` の `TriggerKind`）

   ```csharp
   /// <summary>メンバーの発言（message.author.role が member）</summary>
   MemberMessage,
   ```

2. **分け方に足す**（同じファイルの `TriggerKinds.IsMessage`）: 発言で当たる種類なので `or TriggerKind.MemberMessage` を足します。これで `TriggerEngine.SubscriptionFor` が `chat.message` を購読に入れます（購読しないと届かない種類を足すときは、`TriggerEngine.SubscriptionFor` にも足します）。

3. **見分けを足す**（`src/Pyokomin.Triggers/TriggerEngine.cs` の `TriggerEngine.MatchesEvent` の switch）

   ```csharp
   TriggerKind.MemberMessage => m.Message.Author.Role == "member",
   ```

   リプレイ・もらった側のギフトの行・送り直し・テストの配信の決まりは、switch の前で済んでいるので、ここでは見る欄だけを書けば足ります。

4. **試験を書く**（`test/Pyokomin.Triggers.Tests/TriggerEngineTests.cs`）: 合う発言（role が member）で当たり、合わない発言（viewer）で当たらないこと。リプレイと送り直しで当たらないことは、決まりの試験がもう見ています。

5. **使う側に出す**: 効果音なら、設定の窓の出来事の言葉（`SoundsPage.EventNames`）に1行足します（全部の種類に言葉があるかを見る試験があるので、足し忘れると落ちます）。

**足した例**: Pyokomin の［テストを送る］（`TriggerKind.TestEvent`）は、誰にでも届くイベント（test）で当たる種類です。発言でもしきいでもないので、`TriggerKinds` の分け方にも購読（`TriggerEngine.SubscriptionFor`）にも足さず、`TriggerEngine.MatchesEvent` の switch に1つ足しただけです（外枠に stream が無いので、テストの配信だけの決まりにもかかりません）。

プロパティの変化をきっかけにする種類（例: スパチャの件数が N を超えた）なら、3 の代わりに `TriggerEngine.OnChanged` で counters の Before と After から数を拾い、`TriggerEngine.MatchesEvent` のしきいの所で種類を足します（`TriggerKinds.IsThreshold` にも足す）。
