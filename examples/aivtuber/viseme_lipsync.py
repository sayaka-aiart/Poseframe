"""Timed Japanese mouth shapes for the Poseframe reply sample."""

from bisect import bisect_right
from dataclasses import dataclass
import json
import math
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.parse import urlencode
from urllib.request import Request, urlopen
import wave


# Jaw opening, lip rounding, lip pursing, lateral stretch, lip closure.
CHANNELS = ("jawOpen", "mouthFunnel", "mouthPucker", "mouthStretch_L", "mouthStretch_R", "mouthClose")
SHAPES = {
    "a": (88, 0, 0, 9, 9, 0),
    "i": (24, 0, 0, 78, 78, 0),
    "u": (28, 14, 57, 0, 0, 0),
    "e": (54, 0, 0, 53, 53, 0),
    "o": (63, 72, 12, 0, 0, 0),
    "closed": (0, 0, 0, 0, 0, 48),
    "sil": (0, 0, 0, 0, 0, 0),
}
SILENCE = SHAPES["sil"]


@dataclass(frozen=True)
class Viseme:
    start_ms: float
    end_ms: float
    vowel: str


class VisemeTrack:
    def __init__(self, cues: tuple[Viseme, ...], duration_ms: float):
        previous_end = 0.0
        for cue in cues:
            if not 0 <= previous_end <= cue.start_ms < cue.end_ms <= duration_ms + 1:
                raise ValueError("visemes の区間はWAV内で時間順に並べ、重複を避けてください。")
            if cue.vowel not in SHAPES:
                raise ValueError(f"未対応の口形 {cue.vowel!r}。a / i / u / e / o / closed / sil を使ってください。")
            previous_end = cue.end_ms
        self.cues = cues
        self.starts = tuple(cue.start_ms for cue in cues)
        self.duration_ms = duration_ms

    def _shape_at(self, position_ms: float) -> tuple[int, ...]:
        index = bisect_right(self.starts, position_ms) - 1
        if index >= 0 and position_ms < self.cues[index].end_ms:
            return SHAPES[self.cues[index].vowel]
        return SILENCE

    def at(self, position_ms: float, level: float, gain: float) -> dict[str, float]:
        if not 0 <= position_ms < self.duration_ms:
            return dict(zip(CHANNELS, SILENCE))
        # Blend neighboring phonemes briefly while letting a long pause close the mouth.
        before = self._shape_at(position_ms - 16)
        center = self._shape_at(position_ms)
        after = self._shape_at(position_ms + 23)
        values = [a * .20 + b * .60 + c * .20 for a, b, c in zip(before, center, after)]
        values[0] = min(100, values[0] * gain * (.68 + .32 * min(1, level / 92)))
        return {name: round(value, 1) for name, value in zip(CHANNELS, values)}


def read_visemes(data) -> tuple[Viseme, ...]:
    if not isinstance(data, list):
        raise ValueError("visemes は start_ms、end_ms、vowel を持つオブジェクトの配列にしてください。")
    cues = []
    for item in data:
        if not isinstance(item, dict):
            raise ValueError("visemes の各要素はオブジェクトにしてください。")
        start, end, vowel = (item.get(key) for key in ("start_ms", "end_ms", "vowel"))
        if not all(type(number) in (int, float) and math.isfinite(number) for number in (start, end)) or not isinstance(vowel, str):
            raise ValueError("visemes には数値の start_ms・end_ms と文字列の vowel が必要です。")
        cues.append(Viseme(start, end, vowel))
    return tuple(cues)


def voicevox_visemes(query: dict, duration_ms: float) -> tuple[Viseme, ...]:
    # VOICEVOX quantizes each phoneme separately to 256 samples at 24 kHz.
    frame_ms = 1000 * 256 / 24000
    speed = query.get("speedScale", 1.0)

    def frames(seconds: float) -> int:
        return round(seconds * 1000 / (frame_ms * speed))

    cursor = frames(query["prePhonemeLength"])
    cues = []
    for phrase in query["accent_phrases"]:
        for mora in phrase["moras"]:
            onset_end = cursor + frames(mora.get("consonant_length") or 0)
            if mora.get("consonant") in {"m", "my", "b", "by", "p", "py"} and onset_end > cursor:
                cues.append(Viseme(cursor * frame_ms, onset_end * frame_ms, "closed"))
            vowel = mora["vowel"]
            end = onset_end + frames(mora["vowel_length"])
            if end > onset_end and vowel.lower() in {"a", "i", "u", "e", "o"}:
                cues.append(Viseme(onset_end * frame_ms, end * frame_ms, vowel.lower()))
            cursor = end
        pause = phrase.get("pause_mora")
        if pause is not None:
            seconds = query.get("pauseLength")
            if seconds is None:
                seconds = pause["vowel_length"]
            cursor += frames(seconds * query.get("pauseLengthScale", 1.0))
    # Match the query to this WAV before handing the timings to playback.
    expected_ms = (cursor + frames(query["postPhonemeLength"])) * frame_ms
    if abs(expected_ms - duration_ms) > frame_ms + 1:
        raise ValueError(f"VOICEVOXの音素長とWAVの尺が一致しません（{expected_ms:.0f} ms / {duration_ms:.0f} ms）。")
    return VisemeTrack(tuple(cues), duration_ms).cues


def synthesize_voicevox(text: str, wav_path: Path, speaker: int, port: int = 50021) -> tuple[Viseme, ...]:
    """Generate a WAV and its timing from the same local VOICEVOX AudioQuery."""
    base = f"http://127.0.0.1:{port}"

    def post(path: str, params: dict, body: dict | None = None) -> bytes:
        data = json.dumps(body).encode("utf-8") if body is not None else b""
        request = Request(f"{base}/{path}?{urlencode(params)}", data=data,
                          headers={"Content-Type": "application/json"})
        try:
            with urlopen(request, timeout=30) as response:
                return response.read()
        except HTTPError as exc:
            raise RuntimeError(f"VOICEVOXの {path} が失敗しました（HTTP {exc.code}）。") from exc
        except (URLError, TimeoutError) as exc:
            raise RuntimeError(f"VOICEVOXエンジン（127.0.0.1:{port}）に接続できません。") from exc

    query = json.loads(post("audio_query", {"text": text, "speaker": speaker}))
    # Keep the synthesis phoneme sequence identical to the one in AudioQuery.
    wav = post("synthesis", {"speaker": speaker, "enable_interrogative_upspeak": "false"}, query)
    wav_path.write_bytes(wav)
    with wave.open(str(wav_path), "rb") as audio:
        duration_ms = 1000 * audio.getnframes() / audio.getframerate()
    return voicevox_visemes(query, duration_ms)
