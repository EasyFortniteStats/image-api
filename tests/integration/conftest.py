from __future__ import annotations

import os
import re
import subprocess
import time
from collections.abc import Iterator
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from random import Random
from tempfile import TemporaryDirectory
from threading import Event, Thread

import httpx
import pytest
from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
DEFAULT_DLL = ROOT / "bin/Release/net11.0/EasyFortniteStats-ImageApi.dll"
FONT_NAMES = (
    "Poppins.ttf",
    "Fortnite.ttf",
    "Fortnite-74Regular.otf",
    "Fortnite-75Medium.otf",
    "Fortnite-76Bold.otf",
    "Fortnite-76BoldItalic.otf",
    "Fortnite-86Bold.otf",
    "Fortnite-86BoldItalic.otf",
)


def prepare_assets(root: Path, output: Path) -> None:
    # Production fonts aren't distributed with the API. Use one local face for all styles.
    font = Path(os.environ.get("IMAGE_API_TEST_FONT", ROOT / "Assets/Fonts/Segoe.ttf"))
    if not font.is_file():
        pytest.fail("Set IMAGE_API_TEST_FONT to a local TrueType font")
    fonts = root / "Assets/Fonts"
    fonts.mkdir(parents=True)
    for name in FONT_NAMES:
        (fonts / name).symlink_to(font.resolve())
    (root / "Assets/Images").symlink_to(
        output / "Assets/Images", target_is_directory=True
    )

    maps = root / "data/images/map"
    maps.mkdir(parents=True)
    terrain = Image.new("RGB", (512, 512), "black")
    terrain.save(maps / "test.png")
    # Mark Last Point and Banana Sands on the terrain to check the close-up crop.
    terrain.paste("blue", (40, 205, 43, 209))
    terrain.paste("blue", (106, 75, 110, 78))
    terrain.save(maps / "coast.png")
    (maps / "invalid.png").write_bytes(b"invalid")

    # High-contrast noise makes a full locker page expensive to encode as JPEG.
    items = root / "data/images/locker/items"
    items.mkdir(parents=True)
    pixels = bytes(Random(0).choices((0, 255), k=256 * 256 * 3))
    Image.frombytes("RGB", (256, 256), pixels).save(items / "noise.png")


def wait_for_api(process: subprocess.Popen[bytes], log: Path) -> str:
    deadline = time.monotonic() + 30
    while process.poll() is None and time.monotonic() < deadline:
        match = re.search(
            r"Now listening on: (http://127\.0\.0\.1:\d+)", log.read_text()
        )
        if match:
            return match[1]
        time.sleep(0.05)
    pytest.fail(f"Image API failed to start (exit {process.poll()})\n{log.read_text()}")


@pytest.fixture(scope="session")
def api() -> Iterator[httpx.Client]:
    dll = Path(os.environ.get("IMAGE_API_DLL", DEFAULT_DLL)).resolve()
    if not dll.is_file():
        pytest.fail(
            f"Missing {dll}. Set IMAGE_API_DLL to a compiled Image API assembly."
        )

    with TemporaryDirectory() as directory:
        root = Path(directory)
        prepare_assets(root, dll.parent)
        log = root / "server.log"
        key = "test-only"
        with (
            log.open("wb") as output,
            subprocess.Popen(
                ["dotnet", str(dll), "--urls", "http://127.0.0.1:0"],
                cwd=root,
                env={**os.environ, "API_KEY": key, "NO_PROXY": "127.0.0.1"},
                stdout=output,
                stderr=subprocess.STDOUT,
            ) as process,
        ):

            def show_server_error(response: httpx.Response) -> None:
                if response.is_server_error:
                    pytest.fail(
                        f"{response.status_code} from {response.url}\n{log.read_text()[-9000:]}"
                    )

            try:
                with httpx.Client(
                    base_url=wait_for_api(process, log),
                    headers={"Authorization": key},
                    event_hooks={"response": [show_server_error]},
                    trust_env=False,
                    timeout=30,
                ) as client:
                    yield client
            finally:
                process.terminate()
                try:
                    process.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    process.kill()


@pytest.fixture
def artwork_gate() -> tuple[Event, Event]:
    return Event(), Event()


@pytest.fixture
def artwork(artwork_gate: tuple[Event, Event]) -> Iterator[tuple[str, list[str]]]:
    entered, release = artwork_gate
    requests: list[str] = []
    icon = (ROOT / "Assets/Images/Shop/vbucks_icon.png").read_bytes()

    class Handler(BaseHTTPRequestHandler):
        def do_GET(self) -> None:
            requests.append(self.path)
            if self.path == "/hold.png":
                entered.set()
                if not release.wait(timeout=15):
                    self.send_error(504)
                    return
            # Simulate a transient upstream decode failure.
            data = b"invalid" if requests == ["/retry.png"] else icon
            self.send_response(200)
            self.send_header("Content-Type", "image/png")
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            self.wfile.write(data)

    with ThreadingHTTPServer(("127.0.0.1", 0), Handler) as server:
        thread = Thread(target=server.serve_forever, args=(0.05,))
        thread.start()
        try:
            yield f"http://127.0.0.1:{server.server_port}", requests
        finally:
            server.shutdown()
            thread.join()
