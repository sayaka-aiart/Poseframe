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

## 母音リップシンクを試す

VOICEVOXを起動し、同じデモテキストを音素タイミング付きで合成します。 `--voicevox-speaker` はVOICEVOXのスタイルIDです。例では四国めたん（ノーマル）の `2` を使います。

```powershell
python examples/aivtuber/poseframe_reply.py --voicevox-speaker 2 --rate-hz 60
```

音声と母音のタイミングは同じ合成リクエストの情報から作ります。合成にかかった時間を `ttsPreparationMs` に表示します。再生時はWAVの再生位置を基準に、あごの開き・唇の丸め・横への広がりを更新します。口形の切り替えを短く補間し、休止中は口を閉じます。感情の口角や眉、待機ループの頭や目は引き続き適用されます。

Vpoyoで使う場合は **入力 → スマホ** で、PoseframeのiFacialMocap送信を受けます。口形の見え方はVRMに割り当てられたシェイプによって変わります。VTube Studioの詳細入力を使う場合は、口の開き・丸め・横幅に対応するモデルパラメータに割り当てます。

音声例のクレジットは **VOICEVOX:四国めたん** です。 [VOICEVOXエンジンの仕様](https://github.com/VOICEVOX/voicevox_engine#音声合成)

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

VOICEVOXを使う場合は、`synthesize_voicevox(text, wav_path, speaker)` の返り値を `Reply(..., visemes=...)` へ渡します。別のTTSが音素の時刻を返す場合は、対応するWAVと一緒に `visemes` をJSONへ追加できます。

```json
{
  "text": "あい",
  "audio_wav": "tts/ai.wav",
  "emotion": "happy",
  "visemes": [
    {"start_ms": 90, "end_ms": 245, "vowel": "a"},
    {"start_ms": 260, "end_ms": 410, "vowel": "i"}
  ]
}
```

時刻はWAVの先頭からのミリ秒で、時間順に並べます。口形は `a`、`i`、`u`、`e`、`o`、唇を閉じる `closed`、休止の `sil` です。区間の隙間は休止として扱います。 `--voicevox-speaker` を付けた場合は、JSON内のテキストから音声とタイミングを生成するため `audio_wav` と `visemes` は省略できます。

## 同期と調整

- WAVは16-bit PCMのモノラルまたはステレオを使います。母音のタイミングが付かないWAVは、従来どおり音量で口の開きを作ります。
- WindowsのWAV再生位置を既定で約30 Hz、`--rate-hz 60` で最大60 Hz読み取ります。モデル側の平滑化や音声出力機器によるズレは、`--offset-ms` で調整できます。正の値で口を遅らせ、負の値で早めます。口の開きの倍率は `--gain` です。
- 口パクと表情は別IDを使います。まばたきや頭の動きはPoseframe側のループから続きます。発話終了やCtrl+Cで、その返答の上書きだけが解除されます。
- 表情の見え方は、VTube Studioのモデルに割り当てられた口角・眉・目のパラメータによって変わります。
- 同梱サンプルは完成済みのWAVを再生します。AIVTuber側でストリーミング再生している場合は、そちらの再生位置と音量を使い、`PoseframeClient.put_face` と `release` で送信部分を再利用できます。

```powershell
# APIや音声を動かさず、WAVと感情ラベルだけ確認
python examples/aivtuber/poseframe_reply.py reply.json --dry-run
```
