# つなぐ部品 PyokominClient

`src/Pyokomin.Client` は、Pyokomin の WebSocket の口につなぐ部品です。画面のことを知らず、Windows にも縛られません（`net10.0`）。
使うのは .NET に入っている物だけです（`ClientWebSocket`・`JsonSerializer`・`HMACSHA256`）。

外に出しているのは次の3つです。

- つなぐ・切る: `PyokominClient.Connect`・`PyokominClient.CloseAsync`（`PyokominClient.DisposeAsync` でも切れる）
- 頼む: `PyokominClient.RequestAsync`・`PyokominClient.GetPropertiesAsync`・`PyokominClient.SubscribeAsync`・`PyokominClient.GetHistoryAsync`
- 聞く: `PyokominClient.EventReceived`（全部）・`PyokominClient.On`（種類ごと）・`PyokominClient.StatusChanged`（様子）・`PyokominClient.Dropped`・`PyokominClient.Resumed`・`PyokominClient.RawMessage`（やり取りの記録）

設定は `PyokominClientOptions` に入れます（つなぐ先・鍵・つなぎ直しの間・上限）。

---

## 1. 名乗り（仕様書 §2・§3）

- 鍵の文字列は `pyk1.<鍵のID>.<秘密>` の形です。`PyokominKey.TryParse` が3つに分け、秘密を base64url として開いて 32 バイトか確かめます。前後の空白は外し、秘密の後ろに `=` が付いていたら外して読みます。
- つなぐと Pyokomin から `auth.challenge` が届きます。`PyokominKey.Sign` は、`challenge` の**文字列そのものの UTF-8 のバイト**に、秘密で HMAC-SHA256 をかけ、base64url（`=` なし）にします。`challenge` を base64 として開く必要はありません。
- 送るのは鍵の ID と印だけです。鍵そのものは送りません。やり取りの記録（`PyokominClient.RawMessage`）でも、印は「（伏せた）」にしてあります。
- 仕様書 §3 の例（鍵 `pyk1.0123456789abcdef.AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8`・challenge `q2XcTestChallenge_-0123456789`）で、印が `mpubzJ7-ABnshf1zzSdYoh8RLs5GjO_u0ukxD8eslX4` になることを試験で見ています（`test/Pyokomin.Client.Tests/KeyTests.cs`）。

## 2. 頼みと返事（仕様書 §4-3）

- `PyokominClient.RequestAsync` は、頼みに `id` を振って送り、返事の `replyTo` が同じ物を待ちます。待っている頼みは id ごとの `TaskCompletionSource` で持ちます。
- 返事が `error` なら `PyokominRequestException` を投げます。`PyokominRequestException.Code` に仕様書の値（`rateLimited`・`unknownStream` など）が入ります。
- つながっていないときは `notOpen`、返事の前に切れたときは `closed` です。上限で待っている間に線が替わったときも `notOpen` にします（つながるたびに増える番号で見分けます）。

## 3. 回数の上限（仕様書 §11）

- `properties.get` と `subscribe` を合わせて 10 秒に 10 回、`history` は 10 秒に 5 回までです。`RateLimiter` が送った時刻を覚え、上限なら空くまで待ってから送ります。
- 境目ちょうどで送らないよう、1 ミリ秒の余裕を足しています（Pyokomin は受けた時刻で数えるので、届く間のずれで上限に数えられることがあるため）。
- 時刻は `TimeProvider` から読みます。試験では時計を差し替えて、待たずに確かめられます。

## 4. 切れたとき（仕様書 §8・§10）

- 切れたときの番号と、人に見せる言葉は `PyokominClient` の中の表にあります（4400・4401・4408・4409・4413・4000）。様子は `PyokominClient.StatusChanged` で `ClientStatus` として届きます。
- つなぐ前に断られたときの HTTP の答え（503 は線の数の上限、429 は名乗りの失敗が多すぎる）は、`ClientWebSocketOptions.CollectHttpResponseDetails` を入れて読みます。
- つなぎ直しの間は 1 秒から倍ずつ延ばし、30 秒で止めます（`PyokominClientOptions.RetryFirst`・`PyokominClientOptions.RetryMax`）。名乗りが通ったら 1 秒に戻します。
- 鍵が合わない（4401）・鍵が取り消された（4409）ときは、つなぎ直しても通らないので止めます。

## 5. 続きから（仕様書 §8）

- 届いたイベントの `eventId` を `PyokominClient.LastEventId` に覚えます。
- 切れてつなぎ直したら、名乗りのあとで、覚えた購読を `resumeFrom` 付きで送り直します。開いたことを知らせる前に送り直すかを決めるので、開いた知らせの聞き手の中で購読しても、二重にはなりません。
- 返事の `resume` は `PyokominClient.Resumed` で届きます。`ok` なら抜けた分が `resent` 付きで届き、`gap` なら抜けた分（イベント）は、要るなら履歴（`PyokominClient.GetHistoryAsync`・仕様書 §9）で埋めます。プロパティは、つなぎ直したときに名乗りの直後に届く `properties` で今の値にそろうので、頼み直す必要はありません（`PropertiesStore`）。
- つなぎ直しの購読は待たずに走らせますが、投げっぱなしにはしません。頼みの失敗は次のつなぎ直しで送り直し、思わぬ例外は `PyokominClient.HandlerFailed` で知らせます。
- 遅れで Pyokomin がイベントを捨てたときは、次の1通の `dropped` で数が届きます。`PyokominClient.Dropped` で知らせます（返事に付いて来たときも同じ）。

## 6. イベントを配る

- 届いたイベントは `PyokominEvent` です。外枠（`eventId`・`seq`・`type`・`stream`・`resent`・`test`）は欄として読め、中身は `PyokominEvent.GetData` で型に読みます（例: `ChatMessageData`・`Properties`）。
- `PyokominClient.On` は種類を決めて聞きます。型を付けた形（On&lt;T&gt;）は中身を読んでから渡します。戻り値を捨てる（`IDisposable.Dispose`）と聞くのをやめます。
- 聞き手は、部品を作ったときの `SynchronizationContext` で呼ばれます（`PyokominClientOptions.CallbackContext` で替えられます）。Windows Forms の画面の線で作れば、聞き手の中で画面を触れます。
- 聞き手が例外を投げても部品は止まりません。`PyokominClient.HandlerFailed` で知らせます。
- 知らない種類・知らない欄は、捨てずに読み飛ばします（仕様書 §12）。値の一覧が決まっている欄（`kind`・`role` など）も `string` で持ち、`MessageKinds` などの定数で比べます。v1 の中で値が増えても読めなくならないようにするためです。
