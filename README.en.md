# Poseframe

[日本語](README.md)

Poseframe is a Windows timeline editor for facial expressions, head movement, and gaze. Create keyframes by hand or record tracking from iFacialMocap on an iPhone. Play the timeline in a loop and send it to Vpoyo, VBridger, or desktop VTube Studio. For AI VTubers, overlay speech lip sync and emotional expressions on an idle loop.

![Poseframe running the built-in Greeting example, with the 3D preview, expression editor, and timeline visible.](docs/images/poseframe-timeline.jpg)

## Getting started

The Poseframe interface is in Japanese. The steps below include the button labels shown in the app.

1. Run **Poseframe.exe** from this folder.
2. Click **再生** (Play) to see the built-in six-second **あいさつ** (Greeting) example. The 3D preview shows a smile, a blink, a nod, and gaze changes.
3. Turn on **ループ** (Loop) to repeat it. To send motion to another app, prepare the receiver, then use **送信設定** (Output settings) and **送信開始** (Start output). [Choose a destination](#choose-a-destination)

Click **新規** (New) for an empty timeline. Use the **▾** menu next to **保存** (Save) to reopen Greeting.

Use **録画** (Record) in the top bar to capture facial tracking. [Record from iFacialMocap](#record-from-ifacialmocap)

## Examples

| Example | What it shows |
| --- | --- |
| [Perfect Sync, 36 seconds](examples/perfect-sync-human.poseframe.json) | Runs through 52 shapes with subtle head sway, gaze shifts that lead head movement, and irregular blinks. |
| [Perfect Sync with left and right cheek puffs, 36 seconds](examples/perfect-sync-human-cheeks.poseframe.json) | Puffs the left cheek, then the right, starting around 29 seconds. |

Click **開く** (Open), turn on **ループ** (Loop), and click **再生** (Play). The Perfect Sync example starts with smiles and nods (0–7 s), followed by gaze and eyelids (7–18 s), mouth, jaw, and lips (18–29 s), then cheeks and tongue (29–36 s). The sway is recorded in the keyframes, so playback repeats the same movement each loop. The result in the receiving app depends on the model's parameter mappings.

### Puff one cheek at a time

Select **表情** (Face), then **頬・鼻** (Cheeks and nose). The two sliders are **頬をふくらます・左** (Puff left cheek) and **頬をふくらます・右** (Puff right cheek). Set **両頬をふくらます** (Puff both cheeks) to zero when animating one side. The external API uses `cheekPuff_L` and `cheekPuff_R`.

iFacialMocap and VBridger output average the two sides into the standard `cheekPuff` value. The Poseframe preview and VTube Studio models with separate left and right input mappings can show the difference between the two sides.

## Edit a timeline

1. Click **新規** (New). At frame 0, select **表情** (Face) and click **無表情** (Neutral).
2. Enter `60` in **位置** (Frame) under the timeline, press Enter, and choose **笑顔** (Smile).
3. Move to frame `120` and choose **無表情** (Neutral). The face takes one second to smile and another second to return to neutral.
4. Go to the beginning and click **再生** (Play). Add **首をかしげる** (Tilt head) on the **頭部** (Head) track at frame 60 to tilt the head at the same time as the smile.

The timeline runs at 60 frames per second. The timecode is minutes, seconds, and frames. Changing a slider or choosing a preset adds a key to the selected track at the current frame. You can also type a value and press Enter.

| Track | Editable values |
| --- | --- |
| Face (**表情**) | Mouth, jaw, eyelids, eyebrows, cheeks, nose, and tongue. Use **よく使う ▾** to select a group of controls. |
| Head (**頭部**) | X/Y/Z rotation in degrees and X/Y/Z position in meters. |
| Gaze (**視線**) | X/Y/Z rotation for each eye and shapes for looking up, down, inward, and outward. Gaze presets set both. |

Click the timeline to preview a pose and drag a diamond to move its key. **＋ キー** (Add key) saves the interpolated pose at that position. **削除** (Delete) removes the current key on the selected track. **補間** (Interpolation) sets the transition to the next key to Smooth, Linear, or Hold. The last pose is held through the end of the clip.

Use **長さ** (Duration) to change the clip length. Zoom with **＋ / −** or Ctrl+mouse wheel. When zoomed in, pan with the mouse wheel or by dragging with the middle button. Use **保存** (Save) to write an editable `.poseframe.json` project.

## Record from iFacialMocap

1. Connect the PC and iPhone to the same local network. Open iFacialMocap on the iPhone and leave its face-tracking screen visible.
2. Click **録画** (Record) in Poseframe. Enter the **iPhone's IPv4 address** shown in iFacialMocap and click **録画開始** (Start recording).
3. Wait for the frame counter to increase and perform the motion. Click **停止して取り込む** (Stop and import) to open a new timeline with editable keys on the Face, Head, and Gaze tracks.
4. Click **再生** (Play) to review the take and **保存** (Save) to write a `.poseframe.json` project.

The timeline starts at the first received frame. A take can last up to two minutes. Poseframe sends the start request to UDP port 49983 on the phone and receives the stream on TCP port 49986 on the PC. If Poseframe keeps waiting, check the iPhone's Local Network permission and whether the PC can receive on TCP 49986. [iFacialMocap communication specifications](https://www.ifacialmocap.com/for-developer/)

## Choose a destination

| Receiver | Poseframe output format | Defaults |
| --- | --- | --- |
| [Vpoyo](#vpoyo) | **iFacialMocap（標準 v1）** | Destination `127.0.0.1:49983` |
| [iFacialMocap-compatible apps](#ifacialmocap-udp) | **iFacialMocap（標準 v1）** or **iFacialMocap（v2）** | Destination `127.0.0.1:49983` |
| [VBridger](#vbridger) | **VTube Studio iPhone / VBridger** | Listen port `21412` |
| [Desktop VTube Studio](#vtube-studio) | **VTube Studio（直接 API）** | API port `8001` |

Set the output rate to 30 or 60 fps. After connecting, click **再生** (Play) to send motion. While paused, Poseframe still sends the current pose and slider changes. Click **送信停止** (Stop output) to end the stream.

### Vpoyo

1. Open Vpoyo and select **入力 → スマホ** (Input → Smartphone).
2. In Poseframe, select **iFacialMocap（標準 v1）** and set the destination to `127.0.0.1:49983`. Click **送信開始** (Start output). With default settings, Poseframe connects automatically and displays **Vpoyo 受信確認** once Vpoyo receives valid frames.
3. Click **再生** (Play) in Poseframe. Check Vpoyo's **スマホ受信中** status for its received frame count.

You can toggle automatic connection under **送信設定 → Vpoyo 連携** (Output settings → Vpoyo integration). Poseframe continues sending UDP packets while Vpoyo is closed. If you launch Vpoyo afterward, stop and restart Poseframe output to run the connection step again. If Vpoyo is connected to another source, switch its phone IP to `127.0.0.1` or disconnect that source before starting output.

To connect manually, start output in Poseframe. In Vpoyo, enter `127.0.0.1` as the phone IP and click **スマホに接続** (Connect to smartphone).

For a new connection on the same PC, Vpoyo's connection request may return to its own receiving port and log one format error. Use the received frame counter in **スマホ受信中** to check that the stream is working.

### iFacialMocap UDP

1. Enable iFacialMocap UDP input in the receiving app.
2. In **送信設定** (Output settings), select the supported version (v1 or v2), the IPv4 address, and the receiver port. The default for the same PC is `127.0.0.1:49983`.
3. Click **送信開始** (Start output), then **再生** (Play). The counter at the bottom of Poseframe shows how many packets Poseframe has sent.

Poseframe sends 52 shape values, head rotation and position, and rotation for both eyes. [iFacialMocap communication specifications](https://www.ifacialmocap.com/for-developer/)

### VBridger

1. Set **送信設定 → データ形式** (Output settings → Format) to **VTube Studio iPhone / VBridger** and set the listen port to `21412`. Click **送信開始** (Start output) to listen for connections.
2. In VBridger on the same PC, select **VTube Studio (iPhone)** as the tracking input and connect to `127.0.0.1`. If the UI has a port field, use the same port as Poseframe. For Live2D output, also connect VBridger to the desktop VTube Studio plugin API.
3. When Poseframe displays **UDP 送信中** (Sending via UDP), click **再生** (Play). Poseframe sends the current pose while playback is paused.

Poseframe replies to a VBridger request using the iPhone VTube Studio UDP format and the requested destination port. The response includes 52 ARKit shapes, head rotation and position, and rotation for both eyes. [VTube Studio UDP specification](https://github.com/DenchiSoft/VTubeStudioBlendshapeUDPReceiverTest) · [VBridger inputs and outputs](https://store.steampowered.com/app/1898830/VBridger/)

### VTube Studio

1. Open a Live2D model in VTube Studio on the same PC. In the general settings, enable **Start API (allow plugins)**. The default API port is `8001`.
2. In Poseframe's **送信設定** (Output settings), select **VTube Studio（直接 API）** and enter the same API port. Click **送信開始** (Start output) and allow **Poseframe** when VTube Studio displays its first-connection prompt.
3. When Poseframe displays **API 送信中** (Sending via API), click **再生** (Play). Click **送信停止** (Stop output) to release control.

Direct mode sends head movement, eyelids and gaze, mouth opening and smile, brows, tongue, and cheeks to VTube Studio's standard input parameters. For custom mappings, enable **詳細入力（全66項目）をVTSに登録して送信** to register and send all 66 detailed inputs. In VTube Studio model settings, map inputs such as `PoseframeJawOpen`, `PoseframeCheekPuffLeft`, and `PoseframeCheekPuffRight` to your model's parameters. Detailed shape inputs use a 0–1 range, angles are in degrees, and positions are in meters. [VTube Studio plugin API](https://github.com/DenchiSoft/VTubeStudio#feeding-in-data-for-default-or-custom-parameters)

## Overlay expressions and movement with the external API

Click **外部API OFF** at the bottom of Poseframe to enable it. Apps on the same PC can call `http://127.0.0.1:8769`. Enable **ループ** (Loop) and **再生** (Play) to keep the timeline running while API overrides appear in the preview and on the selected output.

```powershell
# Lip sync. Update the same ID throughout the utterance.
$poseframe = 'http://127.0.0.1:8769'
Invoke-RestMethod "$poseframe/api/overrides/speech" -Method Put -ContentType 'application/json' -Body (
    @{durationMs=250; fadeInMs=0; fadeOutMs=80; priority=10; values=@{face=@{jawOpen=72}}} | ConvertTo-Json -Depth 6
)

# Tilt the head for 1.2 seconds using a separate override ID.
Invoke-RestMethod "$poseframe/api/overrides/reaction" -Method Put -ContentType 'application/json' -Body (
    @{durationMs=1200; values=@{head=@{rz=14}}} | ConvertTo-Json -Depth 6
)

Invoke-RestMethod "$poseframe/api/overrides/speech" -Method Delete
```

| HTTP request | Purpose |
| --- | --- |
| `GET /api/status` | Playback position, loop state, active override IDs, and time remaining |
| `GET /api/channels` | Channel IDs, ranges, units, and available preset names |
| `PUT /api/overrides/{id}` | Create or update the override with this ID |
| `DELETE /api/overrides/{id}` | Fade out and remove the override with this ID |
| `DELETE /api/overrides` | Clear all overrides immediately |

The supported tracks are `face`, `head`, and `gaze`. Shape values use a 0–100 range, angles are in degrees, and positions are in meters. A preset such as `"presets":{"face":"笑顔"}` applies to the entire track. Individual `values` in the same request take priority over that preset.

- `durationMs` sets the time before fade-out begins. The default is 1,200 ms and the range is 1–60,000 ms.
- `fadeInMs` defaults to 80 ms, up to `durationMs`. `fadeOutMs` defaults to 160 ms. Use zero for an immediate transition. Updating an ID continues from its current blend strength.
- A higher `priority` takes precedence for overlapping channels. At the same priority, the most recently updated ID wins. The range is −100 to 100, the default is 0, and up to 32 overrides can be active.
- Overrides apply to playback temporarily. When they end, the preview and output return to the current timeline position. Turning off the external API clears all overrides.

The API accepts UTF-8 `application/json` from HTTP clients on the same PC.

## AI VTuber lip sync and expressions

The bundled sample synchronizes the mouth to a spoken WAV and overlays an expression based on an emotion label. It supports volume-based lip sync and vowel timing for mouth opening, rounding, and width.

Enable **外部API ON** in Poseframe. Run the sample from the repository root with Python 3.10 or later on Windows. For an idle motion underneath the lip sync, turn on **ループ** (Loop) and **再生** (Play).

```powershell
# Play the bundled WAV files with lip sync and expressions.
python examples/aivtuber/poseframe_reply.py

# Start VOICEVOX, then try vowel-based lip sync.
python examples/aivtuber/poseframe_reply.py --voicevox-speaker 2 --rate-hz 60
```

See the sample guide for reply JSON, phoneme timestamps from your TTS, and the `--offset-ms` option to adjust sync. [AI VTuber sample guide (Japanese)](examples/aivtuber/README.md)

## Keyboard shortcuts

| Action | Shortcut |
| --- | --- |
| Play or pause | Space |
| Jump to start or end | Home / End |
| Move by one frame | ← / → |
| Add or delete a key | K / Delete |
| Undo or redo | Ctrl+Z / Ctrl+Y |
| New, open, or save | Ctrl+N / Ctrl+O / Ctrl+S |
| Save as | Ctrl+Shift+S |

## Requirements and build

Poseframe runs on Windows with .NET Framework 4.7.2 or later. Building from source requires the .NET SDK and the .NET Framework 4.7.2 targeting pack.

```powershell
dotnet build src/Poseframe/Poseframe.csproj -c Release
dotnet run --project tests/Poseframe.Checks/Poseframe.Checks.csproj -c Release
```

The executable is built to `src/Poseframe/bin/Release/net472/Poseframe.exe`.

## License

Poseframe is available under the [MIT License](LICENSE).
