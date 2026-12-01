# Stream DeckからVpoyoの表情を切り替える

このWindowsプラグインは、Vpoyoの **表情 → キーで表情を入れる** に設定済みのキーを送ります。Vpoyoを開いておけば、OBSやゲームを前面にしたまま使えます。Vpoyoの最小化は解除しておきます。

1. `com.poseframe.vpoyo-hotkeys.streamDeckPlugin` をダブルクリックしてStream Deckに追加します。
2. アクション一覧の **Vpoyo 表情キー → 表情キー** を、使いたいStream Deckのボタンにドラッグします。
3. プロパティで **Vpoyoのキー** を選びます。たとえばVpoyoの `4` が「驚き」なら、Stream Deckでも `4` を選びます。

Vpoyoで「押している間」に設定した表情は、Stream Deckでもボタンを押している間に出ます。キーは数字、英字、F1〜F24を選べます。Vpoyoで実際に使うキーを割り当ててください。Poseframeを起動していなくても使えます。AIVTuberの口パクと併用するときは、Vpoyoの対象の表情で **口は入力優先** を選べます。

Windows 10以降、Stream Deck 6.4以降が対象です。Vpoyo 1.0.0で、OBSを前面にしたまま `4` の押下と解除を確認しました。

## ローカルビルド

```powershell
./Package.ps1
```

パッケージは `bin/Release` に生成されます。
