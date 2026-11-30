"""Speak English with offline Kokoro voices through the downloader's local engine protocol."""

import argparse
import base64
import json
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent / "python-libs"))
import numpy as np
import sherpa_onnx


VOICE_IDS = {"low": 5, "high": 3, "neutral": 7}
SAMPLE_RATE = 22050


def open_voice_model(model: Path):
    kokoro = sherpa_onnx.OfflineTtsKokoroModelConfig(
        model=str(model / "model.int8.onnx"),
        voices=str(model / "voices.bin"),
        tokens=str(model / "tokens.txt"),
        data_dir=str(model / "espeak-ng-data"),
    )
    config = sherpa_onnx.OfflineTtsConfig(
        model=sherpa_onnx.OfflineTtsModelConfig(kokoro=kokoro, num_threads=2),
    )
    if not config.validate():
        raise ValueError("The Kokoro model files are incomplete.")
    return sherpa_onnx.OfflineTts(config)


def render(engine, text: str, voice: str, rate: float) -> np.ndarray:
    text = " ".join(text.replace("\u2581", " ").split())
    if voice not in VOICE_IDS or not text or len(text) > 2048 or not 0.65 <= rate <= 2.0:
        raise ValueError("Invalid narration request.")
    audio = engine.generate(text, sid=VOICE_IDS[voice], speed=rate)
    samples = np.asarray(audio.samples, dtype=np.float32)
    if samples.size == 0 or not np.isfinite(samples).all():
        raise ValueError("The voice model returned no usable speech.")
    if audio.sample_rate != SAMPLE_RATE:
        length = round(samples.size * SAMPLE_RATE / audio.sample_rate)
        samples = np.interp(np.linspace(0, samples.size - 1, length), np.arange(samples.size), samples)
    return np.asarray(np.clip(samples, -1.0, 1.0) * 30000, dtype="<i2")


def serve(engine) -> None:
    for line in sys.stdin:
        try:
            request = json.loads(line)
            samples = render(engine, request["text"], request["voice"], float(request["rate"]))
            print(base64.b64encode(samples.tobytes()).decode("ascii"), flush=True)
        except (KeyError, TypeError, ValueError) as error:
            print(f"Character voices: {error}", file=sys.stderr, flush=True)
            # One line per request keeps the caller synchronized after a failed cue.
            print("", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--model", type=Path, required=True, help="Extracted Kokoro model folder")
    parser.add_argument("--serve", action="store_true", required=True)
    args = parser.parse_args()
    sys.stdin.reconfigure(encoding="utf-8")
    serve(open_voice_model(args.model))
