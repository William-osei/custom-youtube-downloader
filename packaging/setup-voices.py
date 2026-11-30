"""Install optional English Kokoro voices for Custom YouTube Downloader."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tarfile
import tempfile
from urllib.request import urlopen


MODEL = "kokoro-int8-en-v0_19"
MODEL_URL = f"https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/{MODEL}.tar.bz2"
MODEL_SHA256 = "c9f0dd393615805b0bab050c340834d5e684e732aec91c0e860cd30e982c08bd"


def install(tools: Path) -> None:
    target = tools / "character-voices"
    if target.exists():
        raise SystemExit(f"A voice engine already exists in {target}.")
    tools.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="cyd-voices-", dir=tools) as temporary:
        temporary = Path(temporary)
        payload = temporary / "payload"
        payload.mkdir()
        archive = temporary / "model.tar.bz2"
        print("Downloading the English voice model (99 MiB)…", flush=True)
        with urlopen(MODEL_URL, timeout=60) as response, archive.open("wb") as output:
            shutil.copyfileobj(response, output)
        with archive.open("rb") as source:
            if hashlib.file_digest(source, "sha256").hexdigest() != MODEL_SHA256:
                raise ValueError("The downloaded model did not match its published checksum.")
        with tarfile.open(archive) as package:
            package.extractall(payload, filter="data")
        subprocess.run([sys.executable, "-m", "pip", "install", "--disable-pip-version-check",
                        "--only-binary=:all:", "--target", str(payload / "python-libs"),
                        "sherpa-onnx==1.13.8", "numpy==2.5.5"], check=True)
        entry = Path(__file__).resolve().with_name("character-voices.py")
        shutil.copy2(entry, payload / entry.name)
        (payload / "engine.json").write_text(json.dumps({
            "executable": str(Path(sys.executable).resolve()),
            "arguments": [str(target / entry.name), "--model", str(target / MODEL)],
            "version": f"{MODEL}-{MODEL_SHA256[:12]}",
        }, indent=2), encoding="utf-8")
        if target.exists():
            raise FileExistsError("A voice engine was installed while setup was running.")
        payload.rename(target)
    print(f"English character voices installed in {target}.")


if __name__ == "__main__":
    if sys.version_info < (3, 12):
        raise SystemExit("Python 3.12 or newer is required.")
    parser = argparse.ArgumentParser(description=__doc__)
    if sys.platform == "darwin":
        default_tools = Path.home() / "Library/Application Support/Custom YouTube Downloader/tools"
    elif sys.platform.startswith("linux"):
        config_home = Path(os.environ.get("XDG_CONFIG_HOME", ""))
        if not config_home.is_absolute():
            config_home = Path.home() / ".config"
        default_tools = config_home / "custom-youtube-downloader/tools"
    else:
        default_tools = Path.cwd() / "tools"
    parser.add_argument("--tools", type=Path, default=default_tools, help="Override the downloader tools folder")
    install(parser.parse_args().tools.resolve())
