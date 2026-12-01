"""Play a finished TTS WAV and animate its reply in Poseframe."""

import argparse
from array import array
from contextlib import nullcontext, suppress
import ctypes
from dataclasses import dataclass, replace
from http.client import HTTPConnection, HTTPException
import json
import math
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import time
from uuid import uuid4
import wave

from viseme_lipsync import CHANNELS, SILENCE, Viseme, VisemeTrack, read_visemes, synthesize_voicevox


EMOTIONS = {
    "neutral": {},
    "happy": {
        "mouthSmile_L": 84, "mouthSmile_R": 84,
        "cheekSquint_L": 28, "cheekSquint_R": 28, "eyeSquint_L": 18, "eyeSquint_R": 18,
    },
    "surprised": {
        "browInnerUp": 84, "browOuterUp_L": 66, "browOuterUp_R": 66,
        "eyeWide_L": 68, "eyeWide_R": 68,
    },
    "sad": {"mouthFrown_L": 68, "mouthFrown_R": 68, "browInnerUp": 63},
    "angry": {"browDown_L": 82, "browDown_R": 82, "mouthFrown_L": 54, "mouthFrown_R": 54,
              "eyeSquint_L": 32, "eyeSquint_R": 32},
    "calm": {"mouthSmile_L": 32, "mouthSmile_R": 32, "eyeSquint_L": 14, "eyeSquint_R": 14},
}
EMOTION_CHANNELS = sorted({channel for values in EMOTIONS.values() for channel in values})


@dataclass(frozen=True)
class Reply:
    text: str
    audio_wav: Path | None
    emotion: str = "neutral"
    intensity: float = 1.0
    visemes: tuple[Viseme, ...] | None = None

    def expression(self) -> dict[str, float]:
        if self.emotion not in EMOTIONS:
            raise ValueError(f"未知の感情 {self.emotion!r}。選択肢は {', '.join(EMOTIONS)} です。")
        if isinstance(self.intensity, bool) or not isinstance(self.intensity, (int, float)) or not 0 <= self.intensity <= 1:
            raise ValueError("intensity は 0〜1 の数値にしてください。")
        weights = EMOTIONS[self.emotion]
        return {channel: round(weights.get(channel, 0) * self.intensity, 2) for channel in EMOTION_CHANNELS}


@dataclass(frozen=True)
class MouthEnvelope:
    duration_ms: float
    step_ms: float
    values: tuple[float, ...]

    def at(self, position_ms: float) -> float:
        if position_ms < 0 or position_ms >= self.duration_ms:
            return 0.0
        position = position_ms / self.step_ms
        index = min(int(position), len(self.values) - 1)
        fraction = position - index
        a = self.values[index]
        b = self.values[index + 1] if index + 1 < len(self.values) else 0.0
        return a + (b - a) * fraction


def mouth_envelope(path: Path, gain: float = 1.0) -> MouthEnvelope:
    if not math.isfinite(gain) or gain <= 0:
        raise ValueError("gain は正の有限値にしてください。")
    with wave.open(str(path), "rb") as audio:
        if audio.getsampwidth() != 2 or audio.getnchannels() not in (1, 2) or audio.getnframes() == 0:
            raise ValueError(f"{path.name} は空でない16-bit PCM WAV（モノラルまたはステレオ）にしてください。")
        rate = audio.getframerate()
        step = max(1, round(rate * 0.020))
        step_ms = 1000 * step / rate
        levels = []
        frames_read = 0
        while chunk := audio.readframes(step):
            samples = array("h")
            samples.frombytes(chunk)
            if sys.byteorder != "little":
                samples.byteswap()
            frames_read += len(samples) // audio.getnchannels()
            # RMS across channels keeps stereo clips with opposite phase usable.
            rms = math.sqrt(sum(sample * sample for sample in samples) / len(samples)) / 32768
            levels.append(20 * math.log10(max(1e-6, rms)))
        if frames_read != audio.getnframes():
            raise ValueError(f"{path.name} の音声データが途中で終わっています。")
    gate_db = -48
    voiced = sorted(level for level in levels if level > gate_db)
    loud_db = max(-27, voiced[round((len(voiced) - 1) * .9)]) if voiced else -27
    values = []
    smoothed = 0.0
    for level in levels:
        normalized = max(0.0, min(1.0, (level - gate_db) / (loud_db - gate_db)))
        target = min(100.0, 92.0 * normalized ** 1.22 * gain)
        time_constant = 28 if target > smoothed else 52
        smoothed += (target - smoothed) * (1 - math.exp(-step_ms / time_constant))
        values.append(smoothed if smoothed >= .8 else 0.0)
    return MouthEnvelope(1000 * frames_read / rate, step_ms, tuple(values))


class WindowsWavePlayer:
    """Windows waveform playback with its own elapsed audio position."""

    def __init__(self, path: Path):
        if sys.platform != "win32":
            raise OSError("同梱のWAVプレイヤーはWindows用です。")
        self.path = path.resolve()
        self.alias = "poseframe" + uuid4().hex[:12]
        self.winmm = ctypes.WinDLL("winmm")
        self.send = self.winmm.mciSendStringW
        self.send.argtypes = (ctypes.c_wchar_p, ctypes.c_wchar_p, ctypes.c_uint, ctypes.c_void_p)
        self.send.restype = ctypes.c_uint
        self.error_text = self.winmm.mciGetErrorStringW
        self.error_text.argtypes = (ctypes.c_uint, ctypes.c_wchar_p, ctypes.c_uint)
        self.error_text.restype = ctypes.c_int

    def command(self, command: str) -> str:
        buffer = ctypes.create_unicode_buffer(512)
        code = self.send(command, buffer, len(buffer), None)
        if code:
            self.error_text(code, buffer, len(buffer))
            raise OSError(f"WindowsのWAV再生エラー ({code}) {buffer.value}")
        return buffer.value

    def __enter__(self):
        self.command(f'open "{self.path}" type waveaudio alias {self.alias}')
        try:
            self.command(f"set {self.alias} time format milliseconds")
        except BaseException:
            self.__exit__(None, None, None)
            raise
        return self

    def play(self) -> None:
        self.command(f"play {self.alias}")

    def position_ms(self) -> int:
        return int(self.command(f"status {self.alias} position"))

    def playing(self) -> bool:
        return self.command(f"status {self.alias} mode").lower() in {"playing", "seeking"}

    def __exit__(self, *_):
        # Closing this alias also stops its audio on error or Ctrl+C.
        with suppress(OSError):
            self.command(f"close {self.alias}")


class PoseframeClient:
    def __init__(self, port: int = 8769):
        self.connection = HTTPConnection("127.0.0.1", port, timeout=0.5)

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.connection.close()

    def request(self, method: str, path: str, body: dict | None = None) -> dict:
        payload = json.dumps(body, ensure_ascii=False).encode("utf-8") if body is not None else None
        headers = {"Content-Type": "application/json"} if payload is not None else {}
        try:
            self.connection.request(method, path, payload, headers)
            response = self.connection.getresponse()
            data = json.loads(response.read().decode("utf-8"))
        except (OSError, HTTPException, ValueError) as exc:
            self.connection.close()
            raise RuntimeError("Poseframeの「外部API」がオンで、ポート番号が正しいか確認してください。") from exc
        if response.status != 200:
            raise RuntimeError(f"Poseframe API {response.status} {data.get('error', '')}")
        return data

    def put_face(self, cue: str, weights: dict, *, priority: int, duration: int, fade_in: int, fade_out: int) -> None:
        self.request("PUT", f"/api/overrides/{cue}", {
            "durationMs": duration, "priority": priority, "fadeInMs": fade_in, "fadeOutMs": fade_out,
            "values": {"face": weights},
        })

    def release(self, cue: str) -> None:
        self.request("DELETE", f"/api/overrides/{cue}")


def play_reply(reply: Reply, *, port: int = 8769, rate_hz: int = 30, offset_ms: int = 0, gain: float = 1.0) -> dict:
    """Block until one WAV finishes. Serialize calls when integrating a dialogue queue."""
    if not 10 <= rate_hz <= 60 or not -500 <= offset_ms <= 500:
        raise ValueError("rate_hz は10〜60、offset_ms は−500〜500にしてください。")
    if reply.audio_wav is None:
        raise ValueError("再生するWAVを指定してください。")
    expression = reply.expression()
    envelope = mouth_envelope(reply.audio_wav, gain)
    track = VisemeTrack(reply.visemes, envelope.duration_ms) if reply.visemes is not None else None
    neutral = dict(zip(CHANNELS, SILENCE)) if track is not None else {"jawOpen": 0.0, "mouthClose": 0, "mouthFunnel": 0}
    session = "reply-" + uuid4().hex[:10]
    speech_id, emotion_id = session + "-speech", session + "-emotion"
    frames_sent = 0
    peak = 0.0
    last_position = 0
    with PoseframeClient(port) as client:
        status = client.request("GET", "/api/status")
        if status.get("apiVersion") != 1:
            raise RuntimeError("Poseframe 外部API v1が必要です。")
        with WindowsWavePlayer(reply.audio_wav) as player:
            def send_speech(values: dict) -> None:
                client.put_face(speech_id, values,
                                priority=20, duration=280, fade_in=0, fade_out=90)

            def send_emotion() -> None:
                client.put_face(emotion_id, expression, priority=5, duration=2200, fade_in=140, fade_out=240)

            try:
                send_emotion()
                send_speech(neutral)
                player.play()
                last_emotion = last_progress = next_tick = time.perf_counter()
                previous = neutral
                last_speech = last_emotion
                while player.playing():
                    now = time.perf_counter()
                    if now < next_tick:
                        time.sleep(next_tick - now)
                        now = time.perf_counter()
                    position = player.position_ms()
                    if position != last_position:
                        last_position, last_progress = position, now
                    elif now - last_progress > 2:
                        raise RuntimeError("WAVの再生位置が進まないため停止しました。")

                    position_ms = position - offset_ms
                    level = envelope.at(position_ms)
                    values = (track.at(position_ms, level, gain) if track is not None
                              else {**neutral, "jawOpen": round(level, 1)})
                    if any(abs(value - previous[name]) >= .8 for name, value in values.items()) or now - last_speech >= .10:
                        send_speech(values)
                        previous, last_speech = values, now
                        frames_sent += 1
                        peak = max(peak, values["jawOpen"])
                    if now - last_emotion >= 1.15:
                        send_emotion()
                        last_emotion = now
                    # Sample the player again after a slow API call, without replaying missed poses.
                    next_tick = max(next_tick + 1 / rate_hz, now)
                send_speech(neutral)
                last_position = max(last_position, player.position_ms())
                if last_position < envelope.duration_ms - 160:
                    raise RuntimeError("WAVの再生が終了位置より前で停止しました。")
            finally:
                for cue in (speech_id, emotion_id):
                    with suppress(RuntimeError):
                        client.release(cue)
    return {"durationMs": round(envelope.duration_ms), "positionMs": last_position,
            "jawUpdates": frames_sent, "peakJawOpen": round(peak, 1),
            "lipSync": "visemes" if track is not None else "amplitude"}


def load_replies(path: Path, *, synthesize: bool = False) -> list[Reply]:
    source = json.loads(path.read_text(encoding="utf-8-sig"))
    if isinstance(source, dict):
        source = [source]
    if not isinstance(source, list) or not source:
        raise ValueError("返答のJSONオブジェクトか、その配列を指定してください。")
    replies = []
    for item in source:
        if not isinstance(item, dict) or not isinstance(item.get("text"), str):
            raise ValueError("各返答に text の文字列が必要です。")
        if not synthesize and not isinstance(item.get("audio_wav"), str):
            raise ValueError("WAVから再生する返答には audio_wav の文字列が必要です。")
        audio_wav = None if synthesize else path.parent / item["audio_wav"]
        cues = read_visemes(item["visemes"]) if not synthesize and "visemes" in item else None
        reply = Reply(item["text"], audio_wav, item.get("emotion", "neutral"), item.get("intensity", 1.0), cues)
        reply.expression()
        replies.append(reply)
    return replies


def main() -> None:
    parser = argparse.ArgumentParser(description="TTSのWAVと返答の感情をPoseframeへ送ります。")
    parser.add_argument("replies", nargs="?", type=Path, default=Path(__file__).with_name("demo.json"))
    parser.add_argument("--port", type=int, default=8769, help="Poseframeの外部APIポート")
    parser.add_argument("--rate-hz", type=int, default=30, help="口の更新頻度の上限（10〜60）")
    parser.add_argument("--offset-ms", type=int, default=0, help="口を遅らせる場合は正の値、早める場合は負の値")
    parser.add_argument("--gain", type=float, default=1.0, help="口の開きの倍率")
    parser.add_argument("--voicevox-speaker", type=int, help="ローカルのVOICEVOXで再合成するスタイルID")
    parser.add_argument("--voicevox-port", type=int, default=50021, help="ローカルのVOICEVOXエンジンのポート")
    parser.add_argument("--dry-run", action="store_true", help="WAVと感情を解析する。再生とAPI送信は行わない")
    args = parser.parse_args()
    try:
        synthesize = args.voicevox_speaker is not None
        replies = load_replies(args.replies, synthesize=synthesize)
        with (TemporaryDirectory(prefix="poseframe-tts-") if synthesize else nullcontext()) as directory:
            for index, reply in enumerate(replies):
                if index and not args.dry_run:
                    time.sleep(.55)
                print(f"[{reply.emotion}] {reply.text}", flush=True)
                if synthesize:
                    wav = Path(directory) / f"reply-{index}.wav"
                    start = time.perf_counter()
                    cues = synthesize_voicevox(reply.text, wav, args.voicevox_speaker, args.voicevox_port)
                    reply = replace(reply, audio_wav=wav, visemes=cues)
                    print(json.dumps({"ttsPreparationMs": round((time.perf_counter() - start) * 1000)}), flush=True)
                if args.dry_run:
                    envelope = mouth_envelope(reply.audio_wav, args.gain)
                    track = VisemeTrack(reply.visemes, envelope.duration_ms) if reply.visemes is not None else None
                    info = {"durationMs": round(envelope.duration_ms), "peakJawOpen": round(max(envelope.values), 1),
                            "expression": {key: weight for key, weight in reply.expression().items() if weight}}
                    if track is not None:
                        info["visemes"] = len(track.cues)
                        info["vowels"] = sorted({cue.vowel for cue in track.cues} & set("aiueo"))
                else:
                    info = play_reply(reply, port=args.port, rate_hz=args.rate_hz, offset_ms=args.offset_ms, gain=args.gain)
                print(json.dumps(info, ensure_ascii=False), flush=True)
    except KeyboardInterrupt:
        parser.exit(130, "中断しました。\n")
    except (OSError, RuntimeError, ValueError, TypeError, wave.Error) as exc:
        parser.exit(1, f"エラー {exc}\n")


if __name__ == "__main__":
    main()
