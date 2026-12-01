# Poseframe

[English](README.en.md)

Poseframeは、表情・頭部・視線の動きを作れるWindows用タイムラインエディターです。手作業でキーフレームを作ることも、iPhoneのiFacialMocapから動きを録画して編集することもできます。タイムラインの動きはVpoyo、VBridger、PC版VTube Studioへ送れます。AIVTuber連携では、待機ループに発話のリップシンクや感情表現を重ねられます。

![Poseframeで作例「あいさつ」を開いた画面。3Dプレビュー、表情エディター、タイムラインを表示。](docs/images/poseframe-timeline.jpg)

## はじめに

1. このフォルダーの **Poseframe.exe** を起動します。
2. **再生** を押すと、6秒の作例「あいさつ」の笑顔、まばたき、うなずき、視線を簡易3Dプレビューで確認できます。
3. 繰り返すときは **ループ** をオンにします。別のアプリへ送るときは、受信側を準備して **送信設定 → 送信開始** の順に操作します。[接続先を選ぶ](#接続先を選ぶ)

**新規** で空のタイムラインを作れます。「保存」の右の **▾** から「あいさつ」を開き直せます。

すぐに顔の動きを取り込みたい場合は、上部の **録画** を使います。[iFacialMocapから録画する](#ifacialmocapから録画する)

## 作例

| 作例 | 内容 |
| --- | --- |
| [パーフェクトシンク・36秒](examples/perfect-sync-human.poseframe.json) | 小さな頭の揺れ、視線の先行、不規則なまばたきを交えながら52項目をひと通り動かします。 |
| [左右の頬を追加した作例・36秒](examples/perfect-sync-human-cheeks.poseframe.json) | 約29秒から左頬、右頬の順に膨らませます。 |

作例ファイルは **開く → ループ → 再生** で試せます。パーフェクトシンク作例は、笑顔とうなずき（0〜7秒）、視線とまぶた（7〜18秒）、口・あご・唇（18〜29秒）、頬と舌（29〜36秒）の順です。揺れもキーフレームに記録されるため、周回ごとに同じ動きになります。受信側での見え方はモデルの割り当てによって変わります。

### 片頬ずつ膨らませる

**表情 → 頬・鼻** で **頬をふくらます・左** と **頬をふくらます・右** を編集できます。片側だけを動かすときは **両頬をふくらます** を0にします。外部APIでは `cheekPuff_L` と `cheekPuff_R` を使います。

iFacialMocapとVBridger向けの送信では、左右の膨らみを平均して標準の `cheekPuff` に入れます。左右差はPoseframeのプレビューと、VTube Studioの詳細入力を左右別に割り当てたモデルで確認できます。

## タイムラインを編集する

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

## iFacialMocapから録画する

1. PCと同じネットワークのiPhoneでiFacialMocapを開き、顔のトラッキング画面を表示します。
2. Poseframeの **録画** を押し、iFacialMocapに表示されている **iPhoneのIPv4アドレス** を入力して **録画開始** を押します。
3. フレーム数が増えるのを確認したら動きを撮り、**停止して取り込む** を押します。表情・頭部・視線の3トラックが、新しいタイムラインに編集可能なキーとして開きます。
4. **再生** で確認し、**保存** で `.poseframe.json` を書き出します。

最初に受信したフレームがタイムラインの先頭です。1回の録画は最長2分です。PCがiPhoneのUDP 49983に開始を要求し、PC側のTCP 49986でフレームを受け取ります。受信待ちのままの場合は、iPhoneのローカルネットワークへのアクセス許可とPC側のTCP 49986を確認してください。 [iFacialMocap公式通信仕様](https://www.ifacialmocap.com/for-developer/japanese/)

## 接続先を選ぶ

| 受信先 | Poseframeのデータ形式 | 初期設定 |
| --- | --- | --- |
| [Vpoyo](#vpoyo) | **iFacialMocap（標準 v1）** | 送信先 `127.0.0.1:49983` |
| [iFacialMocap対応アプリ](#ifacialmocap-udp) | **iFacialMocap（標準 v1）** または **iFacialMocap（v2）** | 送信先 `127.0.0.1:49983` |
| [VBridger](#vbridger) | **VTube Studio iPhone / VBridger** | 待受ポート `21412` |
| [PC版VTube Studio](#vtube-studio) | **VTube Studio（直接 API）** | APIポート `8001` |

送信頻度は30または60 fpsです。接続後は **再生** でタイムラインの動きを送り、一時停止中も現在のポーズやスライダーの変更を反映します。終了するときは **送信停止** を押します。

### Vpoyo

1. Vpoyoを起動し、**入力 → スマホ** を選びます。
2. Poseframeを `127.0.0.1:49983`、**iFacialMocap（標準 v1）** に設定し、**送信開始** を押します。初期設定ではVpoyoに自動接続し、有効なフレームが届くと **Vpoyo 受信確認** と表示されます。
3. Poseframeで **再生** を押します。Vpoyoの **スマホ受信中** でも受信フレーム数を確認できます。

自動接続は **送信設定 → Vpoyo 連携** で切り替えられます。Vpoyoが起動していないときもUDP送信は続きます。あとからVpoyoを起動した場合は、Poseframeの **送信停止 → 送信開始** で再度接続できます。Vpoyoで別の送信元を選択中は、VpoyoのスマホIP欄を `127.0.0.1` に切り替えるか、接続を解除してからPoseframeの送信を開始します。

手動で接続する場合はPoseframeで **送信開始** を押してから、VpoyoのスマホIP欄に `127.0.0.1` を入力し、**スマホに接続** を押します。

同じPCで新規接続すると、Vpoyo自身の接続要求が受信ポートに戻り、形式エラーが1件記録される場合があります。受信確認には **スマホ受信中** のフレーム数を使います。

### iFacialMocap UDP

1. 受信アプリでiFacialMocapのUDP受信を有効にします。
2. Poseframeの **送信設定** で、受信側の対応形式（v1またはv2）、IPv4アドレス、受信ポートを指定します。同じPCの初期値は `127.0.0.1:49983` です。
3. **送信開始 → 再生** の順に押します。画面下の件数はPoseframeが送出したパケット数です。

52種類のシェイプ値、頭部の回転・位置、左右の眼球の回転を送信します。[iFacialMocap公式通信仕様](https://www.ifacialmocap.com/for-developer/japanese/)

### VBridger

1. Poseframeの **送信設定 → データ形式** を **VTube Studio iPhone / VBridger** にして、待受ポートを `21412` に設定します。**送信開始** を押すと接続待ちになります。
2. 同じPCのVBridgerでトラッキング入力に **VTube Studio（iPhone）** を選び、IPに `127.0.0.1` を入力して接続します。ポート欄がある場合はPoseframeと同じ番号にします。Live2Dモデルに反映する場合は、VBridgerからPC版VTube StudioのプラグインAPIにも接続します。
3. Poseframeの表示が **UDP 送信中** になったら **再生** を押します。一時停止中は現在のポーズが送られます。

このモードでは、VBridgerからの要求に応じて、指定されたポートへiPhone版VTube StudioのUDP形式でデータを返します。内容は52種類のARKitシェイプ、頭部の回転・位置、左右の眼球回転です。[VTube Studio公式のUDP仕様](https://github.com/DenchiSoft/VTubeStudioBlendshapeUDPReceiverTest) · [VBridger公式の対応入出力](https://store.steampowered.com/app/1898830/VBridger/)

### VTube Studio

1. 同じPCのVTube StudioでLive2Dモデルを開き、歯車の一般設定にある **APIの起動（プラグインを許可）** をオンにします。標準のAPIポートは `8001` です。
2. Poseframeの **送信設定 → VTube Studio（直接 API）** を選択し、VTube Studioと同じAPIポートを設定します。**送信開始** を押し、初回はVTube Studioに出る **Poseframe** の許可ダイアログで許可します。
3. Poseframeが **API 送信中** になったら **再生** を押します。**送信停止** で制御を解除します。

直接APIではVBridgerを経由せず、VTube Studioの標準入力に頭部、まぶた・視線、口の開き・笑顔、眉、舌、頬を送ります。個別にモデルへ割り当てるには **詳細入力（全66項目）をVTSに登録して送信** を有効にします。たとえば口の開きは `PoseframeJawOpen`、左右の頬は `PoseframeCheekPuffLeft` と `PoseframeCheekPuffRight` を、VTube Studioのモデル設定で対応するパラメーターに割り当てます。詳細入力のシェイプは0〜1、角度は度、位置はmです。[VTube Studio公式プラグインAPI](https://github.com/DenchiSoft/VTubeStudio#feeding-in-data-for-default-or-custom-parameters)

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
- `fadeInMs` の既定は80 ms（`durationMs` が短い場合はその時間まで）、`fadeOutMs` の既定は160 msです。0で即時に切り替わります。同じIDの更新は適用中の強さから続きます。
- 同じチャンネルを複数のIDが指定した場合は、`priority` が高いIDを優先します。同じ優先度なら最後に更新したIDが優先されます。優先度の範囲は−100〜100、既定は0です。最大32件を登録できます。
- 上書きはキーや保存ファイルに記録されません。解除後は、進み続けていたタイムラインの現在位置に戻ります。外部APIをオフにすると、すべての上書きも解除されます。

APIは同じPCのHTTPクライアント用です。リクエスト本文はUTF-8の `application/json` を使います。ブラウザのページからの直接アクセスは受け付けません。

## AIVTuberのリップシンクと感情表現

同梱サンプルは、読み上げWAVの再生位置に合わせて口パクを送り、感情ラベルに応じて表情を重ねます。音量を使う通常の口パクと、母音のタイミングを使って口の開き・丸め・横幅を変えるリップシンクを試せます。

Poseframeで **外部API ON** にし、WindowsのPython 3.10以降でリポジトリのルートから実行します。待機モーションと組み合わせる場合は **ループ → 再生** をオンにします。

```powershell
# 同梱WAVで口パクと感情を確認
python examples/aivtuber/poseframe_reply.py

# VOICEVOXを起動して、母音リップシンクを確認
python examples/aivtuber/poseframe_reply.py --voicevox-speaker 2 --rate-hz 60
```

返答JSONの書き方、独自TTSの音素時刻、音声と口のタイミングを合わせる `--offset-ms` はサンプルの説明を参照してください。[AIVTuber連携サンプル](examples/aivtuber/README.md)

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

ビルドした実行ファイルは `src/Poseframe/bin/Release/net472/Poseframe.exe` に生成されます。

## ライセンス

Poseframeは[MITライセンス](LICENSE)で公開しています。
