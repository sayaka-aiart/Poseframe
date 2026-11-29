# Poseframe と AIVTuber の連携サンプル

AIが返した発話と感情ラベルを、TTSが生成したWAVに組み合わせます。WAVの再生位置で口の開きを更新し、その間、感情の表情を別の上書きとして適用します。

## 動作確認

1. Poseframeで **外部API ON** にします。待機アニメーションを使う場合は **ループ → 再生** を有効にします。
2. VTube Studioなどで見る場合は、Poseframeの **送信開始** を押します。Poseframe内のプレビューでも試せます。
3. WindowsのPython 3.10以降で実行します。追加パッケージは不要です。

```powershell
# プロジェクトのルートから実行
python examples/aivtuber/poseframe_reply.py
```

日本語の「喜び」「驚き」の返答を順に再生します。音声はWindowsの音声合成で作成したWAVを同梱しています。実行時にAI・TTSのサービスやAPIキーは不要です。

## AIVTuber側から呼び出す

AIには返答テキストと感情、必要なら強さを返すように指定します。TTSで `text` を読み上げ用のWAVにし、そのファイルパスを `audio_wav` に入れます。

```json
{
  "text": "来てくれてありがとう！",
  "emotion": "happy",
  "intensity": 0.9,
  "audio_wav": "tts/reply.wav"
}
```

`emotion` は `neutral`、`happy`、`surprised`、`sad`、`angry`、`calm` から選びます。`intensity` は0〜1で、既定は1です。JSONを `reply.json` に保存した場合、WAVの相対パスはそのJSONのあるフォルダーから解決されます。

```powershell
python examples/aivtuber/poseframe_reply.py reply.json
```

Python製のAIVTuberからは、`poseframe_reply.py` をインポートして直接呼び出せます。`play_reply` は音声の終了まで待つので、会話の再生キューから1件ずつ呼び出します。

```python
from pathlib import Path
from poseframe_reply import Reply, play_reply

reply = Reply(text=generated_text, audio_wav=Path(tts_output),
              emotion=generated_emotion, intensity=0.9)
play_reply(reply)
```

## 同期と調整

- WAVは16-bit PCMのモノラルまたはステレオを使います。音量から口の開きを作る方式で、母音別の口形は含みません。
- WindowsのWAV再生位置を読み取り、その位置に対応する音量を約30 Hzで口の値に変換します。VTube Studioのモデル側の平滑化や音声出力機器によるズレは、`--offset-ms` で調整できます。正の値で口を遅らせ、負の値で早めます。口の開きの倍率は `--gain` です。
- 口パクと表情は別IDを使います。まばたきや頭の動きはPoseframe側のループから続きます。発話終了やCtrl+Cで、その返答の上書きだけが解除されます。
- 表情の見え方は、VTube Studioのモデルに割り当てられた口角・眉・目のパラメータによって変わります。
- 同梱サンプルは完成済みのWAVを再生します。AIVTuber側でストリーミング再生している場合は、そちらの再生位置と音量を使い、`PoseframeClient.put_face` と `release` で送信部分を再利用できます。

```powershell
# APIや音声を動かさず、WAVと感情ラベルだけ確認
python examples/aivtuber/poseframe_reply.py reply.json --dry-run
```
