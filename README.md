# Poseframe

カメラやiPhoneを使わずに表情・頭部・視線の動きを作り、iFacialMocap形式でリアルタイム送信するWindows用タイムラインエディターです。

## 起動して作例を再生する

このフォルダーの **Poseframe.exe** をダブルクリックします。最初に開く「あいさつ」は6秒の作例です。**再生** を押すと、笑顔、まばたき、うなずき、視線の動きを簡易3Dモデルで確認できます。**新規** で空のタイムラインを作れます。作例は「保存」の右の **▾** から再度開けます。

## 笑顔を1秒かけて作る

1. **新規** を押し、0フレームで **表情 → 無表情** を選びます。
2. タイムライン下の **位置** に `60` を入力して Enter を押し、**笑顔** を選びます。
3. **位置** を `120` に変え、**無表情** を選びます。これで1秒かけて笑い、次の1秒で元に戻ります。
4. **先頭へ → 再生** で確認します。60フレームの **頭部** トラックに **首をかしげる** を加えると、笑顔と同時に首が傾きます。

タイムラインの1秒は60フレームです。時間表示は「分・秒・フレーム」の順です。プリセットやスライダーの変更は、選んでいるトラックの現在位置にキーとして記録されます。数値欄に直接入力して Enter でも確定できます。

| トラック | 編集できる値 |
| --- | --- |
| 表情 | 口・あご、まぶた、眉、頬、鼻、舌。**よく使う ▾** で表示する項目を切り替えます。 |
| 頭部 | 回転X/Y/Z（度）と位置X/Y/Z（m）。 |
| 視線 | 左右の眼球の回転X/Y/Z（度）と、各目の上下・内外を見るシェイプ。視線プリセットは両方を設定します。 |

タイムラインをクリックすると、そのフレームのポーズが表示されます。◆をドラッグしてキーを移動できます。**＋ キー** はその位置の補間結果を登録し、**削除** は選択トラックの現在のキーを消します。キーの **補間** で、次のキーへ「なめらか」「直線」「保持」を選べます。最後のキー以降はそのポーズを保持します。

**長さ** で尺を変更できます。**＋ / −** または Ctrl＋ホイールでタイムラインを拡大・縮小し、拡大中はホイールか中ボタンドラッグで横移動できます。**保存** で編集可能な `.poseframe.json` を書き出します。

## 受信アプリへ送る

1. 受信アプリでiFacialMocapのUDP受信を有効にします。
2. Poseframeの **送信設定** で、受信するPCのIPv4アドレスとポートを指定します。同じPCなら初期値の `127.0.0.1:49983` です。
3. **送信開始** を押すと現在のポーズが届きます。**再生** でタイムラインの動きを送り、**ループ** で繰り返せます。一時停止中もスライダーや再生位置の変更が受信側に反映されます。
4. 送出を終えるときは **送信停止** を押します。画面下の件数はPCから送り出したパケット数です。

出力は宛先指定の直接UDP送信です。標準形式（v1）とv2、30 fpsと60 fpsを選べます。各パケットに52種類のシェイプ値、頭部の回転・位置、左右の眼球の回転を収録します。体幹・手足はiFacialMocapのこの通信形式の対象外です。[iFacialMocap公式通信仕様](https://www.ifacialmocap.com/for-developer/japanese/)

### 同じPCのVpoyoで受信する

1. Vpoyoを起動し、**入力 → スマホ** を選びます。
2. Poseframeを `127.0.0.1:49983`、**iFacialMocap（標準 v1）** に設定し、**送信開始** を押します。初期設定ではVpoyoに自動接続し、有効なフレームが届くと **Vpoyo 受信確認** と表示されます。
3. Poseframeで **再生** を押します。Vpoyoの **スマホ受信中** でも受信フレーム数を確認できます。

自動接続は **送信設定 → Vpoyo 連携** で切り替えられます。Vpoyoが起動していないときもUDP送信は続きます。あとからVpoyoを起動した場合は、Poseframeの **送信停止 → 送信開始** で再度接続できます。Vpoyoで別の送信元を選択中は、VpoyoのスマホIP欄を `127.0.0.1` に切り替えるか、接続を解除してからPoseframeの送信を開始します。

手動で接続する場合はPoseframeで **送信開始** を押してから、VpoyoのスマホIP欄に `127.0.0.1` を入力し、**スマホに接続** を押します。

同じPCで新規接続すると、Vpoyo自身の接続要求が受信ポートに戻り、形式エラーとして1件記録される場合があります。**スマホ受信中** のフレーム数が増えていれば、Poseframeのデータは届いています。

### VBridgerで受信する

1. Poseframeの **送信設定 → データ形式** を **VTube Studio iPhone / VBridger** にして、待受ポートを `21412` に設定します。**送信開始** を押すと接続待ちになります。
2. 同じPCのVBridgerでトラッキング入力に **VTube Studio（iPhone）** を選び、IPに `127.0.0.1` を入力して接続します。ポート欄がある場合はPoseframeと同じ番号にします。Live2Dモデルに反映する場合は、VBridgerからPC版VTube StudioのプラグインAPIにも接続します。
3. Poseframeの表示が **UDP 送信中** になったら **再生** を押します。一時停止中は現在のポーズが送られます。

このモードは、iPhone版VTube Studioが第三者クライアントからの要求に応じて返すUDP形式を使用します。直接の受信先はVBridgerなどの対応クライアントです。そのクライアントが指定したポートに、52種類のARKitシェイプ、頭部の回転・位置、左右の眼球回転を送信します。[VTube Studio公式のUDP仕様](https://github.com/DenchiSoft/VTubeStudioBlendshapeUDPReceiverTest)・[VBridger公式の対応入出力](https://store.steampowered.com/app/1898830/VBridger/)

### PC版VTube Studioに直接送る

1. 同じPCのVTube StudioでLive2Dモデルを開き、歯車の一般設定にある **APIの起動（プラグインを許可）** をオンにします。標準のAPIポートは `8001` です。
2. Poseframeの **送信設定 → VTube Studio（直接 API）** を選択し、VTube Studioと同じAPIポートを設定します。**送信開始** を押し、初回はVTube Studioに出る **Poseframe** の許可ダイアログで許可します。
3. Poseframeが **API 送信中** になったら **再生** を押します。**送信停止** で制御を解除します。

標準入力に頭の回転・位置、目の開閉・視線、口の開き・笑顔、眉、舌、頬を送ります。モデルで使われる入力の割り当てはVTube Studioのモデル設定で確認できます。タイムラインの値を個別に割り当てたい場合は **全64項目をVTSに登録して送信** を有効にします。VTube Studioのモデル設定で `PoseframeJawOpen` や `PoseframeEyeLeftRotationX` などを入力に選べます。詳細入力のシェイプは0〜1、角度は度、位置はmです。[VTube Studio公式プラグインAPI](https://github.com/DenchiSoft/VTubeStudio#feeding-in-data-for-default-or-custom-parameters)

## 外部APIでループに表情や動きを重ねる

Poseframeの下部にある **外部API OFF** をクリックして **外部API ON** にします。同じPCのアプリから `http://127.0.0.1:8769` を呼び出せます。**ループ** と **再生** を有効にすると、タイムラインを進めながら、指定した値がプレビューと選択中の送信先へ反映されます。

```powershell
# AIの口パク。会話中は同じIDの値を更新する
$poseframe = 'http://127.0.0.1:8769'
Invoke-RestMethod "$poseframe/api/overrides/speech" -Method Put -ContentType 'application/json' -Body (
    @{durationMs=250; fadeInMs=0; fadeOutMs=80; priority=10; values=@{face=@{jawOpen=72}}} | ConvertTo-Json -Depth 6
)

# 1.2秒だけ首を傾ける。口パクのIDとは独立
Invoke-RestMethod "$poseframe/api/overrides/reaction" -Method Put -ContentType 'application/json' -Body (
    @{durationMs=1200; values=@{head=@{rz=14}}} | ConvertTo-Json -Depth 6
)

Invoke-RestMethod "$poseframe/api/overrides/speech" -Method Delete
```

| HTTP操作 | 用途 |
| --- | --- |
| `GET /api/status` | 再生位置、ループ状態、適用中のIDと残り時間 |
| `GET /api/channels` | チャンネルID、範囲、単位、使用できるプリセット名 |
| `PUT /api/overrides/{id}` | 指定IDへの登録または更新 |
| `DELETE /api/overrides/{id}` | 指定IDだけをフェードアウトして解除 |
| `DELETE /api/overrides` | すべての上書きを即時解除 |

上書きできるトラックは `face`、`head`、`gaze` です。表情シェイプは0〜100、角度は度、位置はmです。プリセットを使う場合は `"presets":{"face":"笑顔"}` を送ると、そのトラック全体をプリセットに切り替えます。同じリクエストに `values` を追加すれば、個別の値がプリセットより優先されます。

- `durationMs` は登録からフェードアウトを始めるまでの時間です。既定は1,200 ms、範囲は1〜60,000 msです。
- `fadeInMs` の既定は80 ms、`fadeOutMs` の既定は160 msです。0で即時に切り替わります。同じIDの更新は適用中の強さから続きます。
- 同じチャンネルを複数のIDが指定した場合は、`priority` が高いIDを優先します。同じ優先度なら最後に更新したIDが優先されます。優先度の範囲は−100〜100、既定は0です。最大32件を登録できます。
- 上書きはキーや保存ファイルに記録されません。解除後は、進み続けていたタイムラインの現在位置に戻ります。外部APIをオフにすると、すべての上書きも解除されます。

APIは同じPCのHTTPクライアント用です。リクエスト本文はUTF-8の `application/json` を使います。ブラウザのページからの直接アクセスは受け付けません。

AIの返答、読み上げWAV、感情ラベルから口パクと表情を送る [AIVTuber連携サンプル](examples/aivtuber/README.md) も試せます。

## キーボード操作

| 操作 | キー |
| --- | --- |
| 再生・一時停止 | Space |
| 先頭・末尾へ | Home / End |
| 1フレーム移動 | ← / → |
| キーを追加・削除 | K / Delete |
| 元に戻す・やり直す | Ctrl+Z / Ctrl+Y |
| 新規・開く・保存 | Ctrl+N / Ctrl+O / Ctrl+S |
| 名前を付けて保存 | Ctrl+Shift+S |

## 動作環境とビルド

Windowsと.NET Framework 4.7.2以降で動作します。ソースからビルドする場合は.NET SDKと.NET Framework 4.7.2のターゲティングパックを使用します。

```powershell
dotnet build src/Poseframe/Poseframe.csproj -c Release
dotnet run --project tests/Poseframe.Checks/Poseframe.Checks.csproj -c Release
```
