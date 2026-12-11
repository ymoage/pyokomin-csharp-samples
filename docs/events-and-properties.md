# イベントとプロパティの一覧

仕様書（イベントとプロパティ 仕様書 v1）の §5（イベント）と §7（プロパティ）の全部について、この見本のどこで使っているかを1つの表にしました。
使っていない物には「使うならここ」を書いてあります。自分のアプリで何を読めばよいか探すときの入口にしてください。

- イベントを受け取って写しに当てるのは `PropertiesStore.Apply`、アプリへ流すのは `PropertiesStore.EventReceived` です（[client.md](client.md)・[architecture.md](architecture.md)）
- 届いたイベントを「きっかけ」にして音や声にする所は `TriggerEngine` です。決まりとわけは [triggers.md](triggers.md) にあります
- 届いたイベントとプロパティは、設定の窓の「届いたイベント」「Pyokomin の様子」の欄で、そのまま見られます（`EventsPage`・`PropertiesPage`）

## 1. イベント（仕様書 §5）

### 誰にでも届くイベント（§5-1）

| 種類 | 中身 | この見本で使っている所 | 使うならここ |
|---|---|---|---|
| `properties` | 名乗りの直後に1回、プロパティの全部 | `PropertiesStore.Apply` が写しを全部入れ替える（変化の知らせは all）。`PropertiesStore.RefreshAsync` の properties.get の返事も同じ形 | ― |
| `streams.changed` | 開いている配信の一覧 | 写しの `PropertiesStore.Streams` を入れ替え、閉じた配信の分を捨てる。レーンを選ぶ欄の一覧を作り直す（`PropertiesStore.LaneNames`） | ― |
| `focus.changed` | 焦点の配信 | 写しの `PropertiesStore.Focus`。レーンを選ぶ欄で焦点の配信のレーンを先に並べる | ― |
| `lanes.changed` | その配信のレーンの一覧 | 写しの `PropertiesStore.LanesOf`。きっかけの部品がレーンの名前から ID を引く（`TriggerKind.Lane`） | ― |
| `info.changed` | その配信の情報 | 写しの `StreamState.Info`。「Pyokomin の様子」で配信中か・テストの配信か・自分の配信かを出す（`PropertiesText.Format`） | 配信が始まった・題名が変わったで何かするなら、`PropertiesStore.Changed` の info を聞く |
| `counters.changed` | Pyokomin が数えた数 | 写しの `StreamState.Counters`。コメント数のしきい（`TriggerKind.Comments`）を、変化の Before と After で見る | 書いた人の数・スパチャの合計などで何かするなら、`PropertiesStore.Changed` の counters を聞いて Before と After を比べる |
| `youtube.changed` | YouTube が出している数 | 写しの `StreamState.Youtube`。同時視聴者数と高評価のしきい（`TriggerKind.Viewers`・`TriggerKind.Likes`） | ― |
| `pinned.changed` | いまの固定メッセージ | 写しの `StreamState.Pinned`。「Pyokomin の様子」に出す | 固定メッセージを読み上げるなら、`PropertiesStore.Changed` の pinned を聞き、`SpeechQueue.Enqueue` に入れる |
| `poll.changed` | いまのアンケート | 写しの `StreamState.Poll`。「Pyokomin の様子」に出す | アンケートの始まり・終わりで鳴らすなら、`PropertiesStore.Changed` の poll の Before と After（ended）を比べる |
| `stream.started` | 待機所から配信が始まった | 写しの info の kind を live に（`PropertiesStore.Apply`）。効果音のきっかけ（`TriggerKind.StreamStarted`） | ― |
| `stream.ended` | 配信が終わった | 写しの info の kind を ended に。効果音のきっかけ（`TriggerKind.StreamEnded`） | ― |
| `test` | Pyokomin の設定で「テストを送る」を押した | 読み上げが届いた文（message）を「すべて」の行の声で読む（`SpeechTriggers`・設定 readTestEvent）。効果音のきっかけ（`TriggerKind.TestEvent`「Pyokomin からのテスト」）。「届いたイベント」の欄にも出る | ― |

### 購読したときだけ届くイベント（§5-2・§6）

| 種類 | 中身 | この見本で使っている所 | 使うならここ |
|---|---|---|---|
| `chat.message` | 発言1件（§5-3） | 効果音のきっかけ（スパチャ・ステッカー・メンバー・ギフト・初コメ・チャンネル初・おひさしぶり・レーン）と、読み上げ（`SpeechTriggers`・`TextBuilder.Build`） | ― |
| `chat.deleted` | 消えた発言の ID | 読み上げの待ち行列から外す（`SpeechTriggers.Deleted`・`SpeechQueue.Remove`） | ― |
| `chat.effect` | ギフトなどの演出の行（§5-4） | 効果音のきっかけ（`TriggerKind.Effect`・kind は見ない） | ― |
| `share.arrived` | ファイル共有が届いた（§5-5） | 効果音のきっかけ（`TriggerKind.ShareArrived`・own は当てない） | ― |

### 発言の欄（§5-3）

| 欄 | この見本で使っている所 | 使うならここ |
|---|---|---|
| `origin` | live だけ当てる（リプレイは当てない・`TriggerEngine`） | ― |
| `message.kind` | スパチャ・ステッカー・メンバーの見分け（`TriggerEngine`）・読み上げの文の型（`TextBuilder.Build`） | ― |
| `message.segments` | 読み上げの本文（文字・絵文字の名前・リンク・`TextBuilder.BodyOf`） | ― |
| `message.author.handle` | 読み上げの名前（`TextBuilder.NameOf`） | ― |
| `message.author.role`・`memberMonths` | 使っていない | メンバーだけ鳴らすなら、`TriggerKind` に種類を足し、`TriggerEngine` の見分けで role を見る |
| `message.superchat`・`message.sticker` | 読み上げの {金額}（amount・`TextBuilder.Build`） | 金額で音を変えるなら、value を見る種類を `TriggerKind` に足す |
| `message.membership` | メンバー加入（join・milestone）とギフト（gift）の見分け・giftReceived は当てない（`TriggerEngine`）・読み上げの {月数}・{ギフトの数} | ― |
| `marks.firstComment`・`channelVisit` | 初コメ・チャンネル初・おひさしぶり（`TriggerKind.FirstComment`・`TriggerKind.ChannelFirst`・`TriggerKind.ChannelReturning`） | ― |
| `marks.gapDays`・`renamed`・`own` | 使っていない | 自分の発言では鳴らさないなら、`TriggerEngine` の当てない決まりに own を足す |
| `marks.nickname` | 読み上げの名前の読み方「呼び名があれば呼び名」（`TextBuilder.NameOf`・[speech.md](speech.md) の「名前の読み方」）。鍵が呼び名を含めないと null | ― |
| `lanes` | レーンのきっかけ（`TriggerKind.MainLane`・`TriggerKind.Lane`）・読み上げのレーンの並び（`TriggerOrder.All`） | ― |

## 2. プロパティ（仕様書 §7）

写しは `PropertiesStore` が持ちます。`PropertiesStore.Snapshot` で仕様書 §7 と同じ形（`Properties`）を取り出せます。

| 名前 | この見本で使っている所 | 使うならここ |
|---|---|---|
| `streams` | `PropertiesStore.Streams`・「Pyokomin の様子」・閉じた配信の分を捨てる | ― |
| `focus` | `PropertiesStore.Focus`・レーンを選ぶ欄の並び・窓の「いまの配信にはありません」 | ― |
| `version` | 「Pyokomin の様子」に出す | 仕様の版で動きを変えるなら `PropertiesStore.Version` |
| `lanes` | `PropertiesStore.LanesOf`・`PropertiesStore.LaneNames`・レーンのきっかけ | ― |
| `streamState.info` | 「Pyokomin の様子」（kind・test・own）・配信の始まりと終わり | 書き込みの制限（restriction）で何かするなら `StreamState.Info` |
| `streamState.counters` | コメント数のしきい・「Pyokomin の様子」 | 勢い（1分あたりの件数）は持たないので、発言の publishedAt から自分で数える |
| `streamState.youtube` | 同時視聴者数・高評価のしきい・「Pyokomin の様子」 | ― |
| `streamState.pinned` | 「Pyokomin の様子」 | 上の `pinned.changed` の行 |
| `streamState.poll` | 「Pyokomin の様子」 | 上の `poll.changed` の行 |

## 3. 抜けた分を埋める

つなぎ直すと、名乗りの直後にまた `properties` が届くので、写しはそれで今の値にそろいます（頼み直しません）。「続きから」が gap（Pyokomin がもう持っていなかった）のとき抜けるのはイベントの方です（仕様書 §8）。`PropertiesStore.RefreshAsync`（properties.get）は、設定の窓の［読み直す］の見本です。
発言の抜けた分は、履歴（`PyokominClient.GetHistoryAsync`・仕様書 §9）で取り直せます。この見本の音と声は、昔の発言で鳴らないよう、取り直しません。
