"""Run against the local image API with uv run --no-project tests/test_shop.py."""

import json
import os
import struct
import unittest
import zlib
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
from http.client import HTTPConnection
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path
from random import Random
from tempfile import TemporaryDirectory
from threading import Thread
from typing import ClassVar
from uuid import uuid4

ASSETS = Path("Assets/Images/Shop")
ICON = (ASSETS / "vbucks_icon.png").read_bytes()
AD = (ASSETS / "ad_banner.png").read_bytes()


def rgba_png(rows: list[bytes]) -> bytes:
    def chunk(kind: bytes, data: bytes) -> bytes:
        return (
            struct.pack(">I", len(data))
            + kind
            + data
            + struct.pack(">I", zlib.crc32(kind + data))
        )

    header = struct.pack(">IIBBBBB", len(rows[0]) // 4, len(rows), 8, 6, 0, 0, 0)
    return (
        b"\x89PNG\r\n\x1a\n"
        + chunk(b"IHDR", header)
        + chunk(b"IDAT", zlib.compress(b"".join(b"\0" + row for row in rows)))
        + chunk(b"IEND", b"")
    )


def portrait(inset: int, first_row: bool = True) -> bytes:
    """A 96px square PNG with a solid figure and a translucent band of variable width."""

    clear = bytes(4)
    padding = clear * inset
    pattern = padding + b"\x00\xff\xff\x80" * (96 - 2 * inset) + padding
    figure = clear * 40 + b"\xff\x00\x00\xff" * 16 + clear * 40
    rows = [pattern if first_row else clear * 96] + [pattern] * 8 + [figure] * 87
    return rgba_png(rows)


class Images(BaseHTTPRequestHandler):
    hits: ClassVar[Counter[str]] = Counter()
    files: ClassVar[dict[str, bytes]] = {}

    def do_GET(self) -> None:
        self.hits[self.path] += 1
        data = self.files.get(self.path, ICON)
        self.send_response(200)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def log_message(self, format: str, *args: object) -> None:
        pass


class ShopTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        server = HTTPServer(("127.0.0.1", 0), Images)
        cls.addClassCleanup(server.server_close)
        Thread(target=server.serve_forever, daemon=True).start()
        cls.addClassCleanup(server.shutdown)
        cls.origin = f"http://127.0.0.1:{server.server_port}"

    origin: ClassVar[str]

    def setUp(self) -> None:
        self.path = f"/{uuid4().hex}"
        self.entry: dict[str, object] = {
            "id": "offer",
            "name": "Example",
            "size": 1,
            "regularPrice": "500",
            "finalPrice": "500",
            "imageUrl": self.origin + self.path,
            "fallbackImageUrl": self.origin + "/fallback",
        }
        self.row: dict[str, object] = {
            "id": "row",
            "name": "Featured",
            "entries": [self.entry],
        }
        self.shop: dict[str, object] = {
            "title": "Shop",
            "date": "Today",
            "sections": [self.row],
        }

    def layout(self, *rows: dict[str, object]) -> dict[str, object]:
        return {"id": "group", "name": "Featured", "sections": list(rows) or [self.row]}

    def render(
        self,
        route: str,
        body: dict[str, object],
        status: int = 200,
        *,
        accept: str = "*/*",
    ) -> bytes:
        conn = HTTPConnection(
            "127.0.0.1", int(os.getenv("SHOP_PORT", "5284")), timeout=30
        )
        try:
            headers = {"Content-Type": "application/json", "Accept": accept}
            if key := os.getenv("API_KEY"):
                headers["Authorization"] = key
            conn.request("POST", "/shop" + route, json.dumps(body), headers)
            response = conn.getresponse()
            data = response.read()
            self.assertEqual(response.status, status, data[:256])
            if status == 200:
                jpeg = accept == "image/jpeg"
                self.assertEqual(
                    response.getheader("Content-Type"),
                    "image/jpeg" if jpeg else "image/png",
                )
                self.assertTrue(
                    data.startswith(b"\xff\xd8\xff" if jpeg else b"\x89PNG\r\n\x1a\n")
                )
                self.assertLess(len(data), 10_000_000)
                self.assertIn("no-store", response.getheader("Cache-Control") or "")
            return data
        finally:
            conn.close()

    def test_output_format_only_changes_the_final_image_cache(self) -> None:
        jpeg = self.render("", self.shop, accept="image/jpeg")
        png = self.render("", self.shop)
        self.assertTrue(jpeg == self.render("", self.shop, accept="image/jpeg"))
        self.assertTrue(png == self.render("", self.shop, accept="image/png"))
        self.assertTrue(
            png == self.render("", self.shop, accept="image/jpeg;q=0.1, image/png")
        )
        self.assertEqual(Images.hits[self.path], 1)

    def test_detailed_artwork_stays_under_the_download_limit(self) -> None:
        # A noisy cover forces the encoder to retry even with a capped canvas.
        rng = Random(42)
        pixels = bytearray(rng.randbytes(256 * 360 * 4))
        pixels[3::4] = b"\xff" * (256 * 360)
        Images.files[self.path] = rgba_png(
            [bytes(pixels[i : i + 1024]) for i in range(0, len(pixels), 1024)]
        )
        row = {**self.row, "entries": [self.entry] * 4}
        shop = {**self.shop, "sections": [row] * 48}
        png = self.render("", shop)
        width, height = struct.unpack_from(">II", png, 16)
        self.assertLess(width * height, 11_900_000)
        self.render("", shop, accept="image/jpeg")
        self.assertEqual(Images.hits[self.path], 1)

    def test_shared_artwork_and_private_overlays(self) -> None:
        with ThreadPoolExecutor(4) as pool:
            jobs = [
                pool.submit(self.render, "/layout", self.layout()) for _ in range(4)
            ]
            images = [job.result() for job in jobs]
        self.assertEqual(len(set(images)), 1)
        self.assertTrue(
            self.render("/layout", self.layout(self.row, self.row)) != images[0]
        )
        self.render("/layout", self.layout(), accept="image/jpeg")
        self.render("/section", self.row, 404)
        public = self.render("", self.shop)
        owned = {**self.shop, "ownedOfferIds": ["offer"]}
        personal = self.render("", owned)
        self.assertTrue(public != personal)
        self.assertTrue(
            public == self.render("", {**owned, "ownedOfferIds": ["other"]})
        )
        self.assertTrue(
            personal != self.render("", {**owned, "ownedLabel": "Im Besitz"})
        )
        self.assertTrue(public == self.render("", self.shop))
        self.assertTrue(public != self.render("", {**self.shop, "title": "Store"}))
        for change in (
            {"finalPrice": "250"},
            {"name": "Other"},
            {"banner": {"text": "New", "colors": ["#ffff00", "#000000"]}},
        ):
            row = {**self.row, "entries": [{**self.entry, **change}]}
            self.assertTrue(images[0] != self.render("/layout", self.layout(row)))
        self.assertEqual(Images.hits[self.path], 1)

    def test_fallback_recovers_and_refresh_reaches_other_routes(self) -> None:
        Images.files[self.path] = b"invalid"
        fallback_hits = Images.hits["/fallback"]
        degraded = self.render("", self.shop)
        self.assertEqual(Images.hits["/fallback"], fallback_hits + 1)
        Images.files[self.path] = AD
        recovered = self.render("", self.shop)
        self.assertTrue(recovered != degraded)
        Images.files[self.path] = ICON
        self.render("/layout?isNewShop=true", self.layout())
        self.assertTrue(recovered != self.render("", self.shop))
        self.assertEqual(Images.hits[self.path], 3)
        Images.files[self.path] = b"invalid"
        self.render("?forceNew=true", self.shop)
        Images.files[self.path] = AD
        self.assertTrue(recovered == self.render("", self.shop))
        self.assertEqual(Images.hits[self.path], 5)
        self.entry["imageUrl"] = self.origin + "/other" + self.path
        self.render("", self.shop)
        self.assertEqual(Images.hits["/other" + self.path], 1)

    def test_portrait_crop_ignores_logo_width_and_clips_above_the_card(self) -> None:
        self.entry["imageType"] = "outfit"
        Images.files[self.path] = portrait(3)
        wide = self.render("/layout", self.layout())
        # Both the outer logos and the first row are beyond the close portrait crop.
        Images.files[self.path] = portrait(23, first_row=False)
        narrow = self.render("/layout?forceNew=true", self.layout())
        self.assertTrue(wide == narrow)
        self.entry["imageType"] = "default"
        self.assertTrue(wide == self.render("/layout", self.layout()))
        # Changing type with the same URL must select a different cached frame.
        self.entry["imageType"] = "bundle"
        self.assertTrue(wide != self.render("/layout", self.layout()))

    def test_background_changes_without_reloading_artwork(self) -> None:
        root = Path("data/images")
        root.mkdir(parents=True, exist_ok=True)
        with TemporaryDirectory(dir=root) as folder:
            path = Path(folder) / "test.png"
            layout = {
                **self.layout(),
                "backgroundImagePath": f"{path.parent.name}/{path.name}",
            }
            missing = self.render("/layout", layout)
            path.write_bytes(AD)
            custom = self.render("/layout", layout)
            self.assertTrue(missing != custom)
            path.write_bytes(ICON)
            self.assertTrue(custom != self.render("/layout", layout))
            self.assertEqual(Images.hits[self.path], 1)
        self.render(
            "/layout", {**self.layout(), "backgroundImagePath": "../test.png"}, 400
        )

    def test_row_validation_and_stacked_tiles(self) -> None:
        for sizes in ([], [0], [1.5], [4, 1], [0.5, 4]):
            entries = [{**self.entry, "size": size} for size in sizes]
            self.render("/layout", self.layout({**self.row, "entries": entries}), 400)
        self.assertEqual(Images.hits[self.path], 0)
        half = {**self.entry, "size": 0.5}
        self.render(
            "/layout", self.layout({**self.row, "entries": [half, half, self.entry]})
        )
        self.assertEqual(Images.hits[self.path], 2)


if __name__ == "__main__":
    unittest.main()
