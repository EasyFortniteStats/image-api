from collections.abc import Mapping
from concurrent.futures import ThreadPoolExecutor
from io import BytesIO
from itertools import groupby
from re import findall
from threading import Event

import httpx
import pytest
from PIL import Image, ImageChops, ImageOps, JpegImagePlugin

GOLD = (255, 230, 76)
BATTLE_ROYALE_GRADIENT = ["#2CB2FF", "#6BF9FF"]
BATTLE_PASS_GRADIENT = ["#FFE64C", "#FFA735"]


def render(
    api: httpx.Client, path: str, body: Mapping[str, object], fmt: str = "PNG"
) -> Image.Image:
    response = api.post(path, json=body)
    assert response.status_code == 200, response.content[:512]
    assert response.headers["content-type"] == f"image/{fmt.lower()}"
    image = Image.open(BytesIO(response.content))
    assert image.format == fmt
    image.load()
    return image


def assert_blue_gradient(image: Image.Image) -> None:
    # Sample both margins away from titles, cards and the footer. Allow JPEG rounding.
    for x in (8, image.width - 9):
        for y, expected in (
            (image.height // 10, (14, 109, 214)),
            (image.height // 2, (16, 79, 196)),
            (image.height * 3 // 4, (15, 58, 154)),
        ):
            pixel = image.getpixel((x, y))
            assert isinstance(pixel, tuple)
            assert pixel[:3] == pytest.approx(expected, abs=5)


def assert_card_corner(image: Image.Image, x: int, y: int, scale: float = 1) -> None:
    # An 18px corner meets the diagonal about 5px in. Leave room for JPEG bleed.
    outer, inner = round(3 * scale), round(7 * scale)
    background = image.getpixel((8, y + outer))
    assert image.getpixel((x + outer, y + outer)) == pytest.approx(background, abs=16)
    assert image.getpixel((x + inner, y + inner)) != pytest.approx(background, abs=25)


def assert_footer(image: Image.Image, height: int | None = None) -> None:
    # The white domain is offset by half the combined logo and gap width.
    height = height or max(32, round(image.width * 80 / 1505))
    band = image.crop((0, image.height - height, image.width, image.height))
    visible = band.convert("L")
    if "A" in band.getbands():
        # Transparent PNG corners can contain arbitrary RGB values.
        visible = ImageChops.multiply(visible, band.getchannel("A"))
    bounds = ImageChops.subtract(visible, Image.new("L", band.size, 210)).getbbox()
    assert bounds is not None
    left, top, right, bottom = bounds
    assert left < image.width // 2 < right
    assert 0.5 * height < left + right - image.width < height
    assert 0 < top < bottom < height


@pytest.mark.parametrize("key", [None, "invalid"])
def test_authentication_precedes_model_validation(
    api: httpx.Client, key: str | None
) -> None:
    request = api.build_request("POST", "/stats", json={})
    if key is None:
        del request.headers["Authorization"]
    else:
        request.headers["Authorization"] = key
    assert api.send(request).status_code == 401


@pytest.mark.parametrize(
    ("progress", "width"),
    [(-1, 0), (0, 0), (0.01, 11), (0.252, 285), (0.5, 566), (1, 1132), (2, 1132)],
)
def test_progress_fill(api: httpx.Client, progress: float, width: int) -> None:
    bar = render(
        api,
        "/utils/progressBar",
        {"progress": progress, "gradientColors": BATTLE_ROYALE_GRADIENT},
    )
    assert bar.size == (1132, 18)
    # Only the fill is opaque. Allow one antialiased pixel at the rounded end.
    alpha = bar.getchannel("A").crop((0, 9, 1132, 10))
    assert sum(alpha.histogram()[172:]) == pytest.approx(width, abs=1)


@pytest.mark.parametrize("progress", [1 / 80_000, 0.001, 0.005, 0.01, 0.015])
def test_small_progress_stays_inside_track(api: httpx.Client, progress: float) -> None:
    path = "/utils/progressBar"
    body = {"gradientColors": BATTLE_PASS_GRADIENT}
    empty = render(api, path, {**body, "progress": 0}).getchannel("A")
    bar = render(api, path, {**body, "progress": progress})
    alpha = bar.getchannel("A")
    for track, fill in zip(empty.tobytes(), alpha.tobytes(), strict=True):
        if track == 0:
            assert fill == 0
    bounds = ImageChops.difference(empty, alpha).getbbox()
    assert bounds is not None
    left, top, right, bottom = bounds
    assert right - left == pytest.approx(max(2, bar.width * progress), abs=1)
    assert bottom - top == pytest.approx(right - left, abs=1)


def test_progress_ignores_legacy_labels(api: httpx.Client) -> None:
    path = "/utils/progressBar"
    body = {"progress": 0.252, "gradientColors": BATTLE_PASS_GRADIENT}
    bar = render(api, path, body)
    assert bar == render(api, path, {**body, "text": "25.2%"})
    assert bar == render(api, path, {**body, "barText": "20,160 / 80,000 XP"})


@pytest.mark.parametrize(
    ("colors", "start", "end"),
    [
        (BATTLE_ROYALE_GRADIENT, (44, 178, 255), (107, 249, 255)),
        (BATTLE_PASS_GRADIENT, GOLD, (255, 167, 53)),
        (["#ff0000", "#0000ff"], (255, 0, 0), (0, 0, 255)),
    ],
)
def test_progress_gradient(
    api: httpx.Client,
    colors: list[str],
    start: tuple[int, int, int],
    end: tuple[int, int, int],
) -> None:
    bar = render(api, "/utils/progressBar", {"progress": 0.5, "gradientColors": colors})
    assert bar.size == (1132, 18)
    assert bar.getchannel("A").getpixel((0, 0)) == 0
    assert bar.getchannel("A").getpixel((1131, 17)) == 0
    assert bar.getpixel((900, 9)) == pytest.approx((134, 137, 156, 87), abs=2)
    assert bar.getpixel((1, 9)) == pytest.approx((*start, 255), abs=3)
    assert bar.getpixel((564, 9)) == pytest.approx((*end, 255), abs=3)


@pytest.mark.parametrize("progress", [0, 0.5])
def test_progress_requires_gradient(api: httpx.Client, progress: float) -> None:
    response = api.post("/utils/progressBar", json={"progress": progress})
    assert response.status_code == 400


@pytest.mark.parametrize(
    "colors",
    [
        None,
        [],
        ["#ff0000"],
        ["#ff0000", "#00ff00", "#0000ff"],
        ["#ff0000", "invalid"],
        [None, "#ff0000"],
    ],
)
def test_progress_rejects_invalid_colors(
    api: httpx.Client, colors: list[str | None] | None
) -> None:
    response = api.post(
        "/utils/progressBar",
        json={"progress": 0.5, "gradientColors": colors},
    )
    assert response.status_code == 400


@pytest.mark.parametrize(
    ("name", "x", "y", "px", "py", "lower_title"),
    [
        ("Banana Sands", -78_344, -104_792, 431, 305, True),
        ("Bluebell Cape", -76_976, 86_776, 440, 1613, False),
        ("Ripe Retreat", -43_704, -95_038, 668, 372, True),
        ("Pitcher's Pit", 20_981, 43_212, 1109, 1316, False),
    ],
)
def test_drop_uses_terrain_coordinates(
    api: httpx.Client, name: str, x: int, y: int, px: int, py: int, lower_title: bool
) -> None:
    drop = {"x": x, "y": y, "locale": "test", "locationName": name}
    result = render(api, "/utils/drop", drop, "JPEG")
    assert result.size == (1440, 960)
    assert_footer(result)

    # Independent Barrier Bay terrain positions are on the 2048px map.
    # On the black fixture the pin is above the target and the gold ring surrounds it.
    cx, cy = round(px * 960 / 2048), round(py * 960 / 2048)
    light = result.convert("L")
    head = light.crop((cx - 12, cy - 100, cx + 12, cy - 72))
    assert max(head.tobytes()) > 170
    for dx, dy in ((-31, 0), (31, 0), (0, 31)):
        patch = light.crop((cx + dx - 2, cy + dy - 2, cx + dx + 2, cy + dy + 2))
        assert max(patch.tobytes()) > 150

    top = light.crop((30, 30, 140, 100))
    bottom = light.crop((30, 780, 140, 860))
    assert (max(top.tobytes()) > 200) == (not lower_title)
    assert (max(bottom.tobytes()) > 200) == lower_title


def test_drop_without_location_name(api: httpx.Client) -> None:
    result = render(api, "/utils/drop", {"locale": "test", "x": 8500, "y": 500}, "JPEG")
    assert_footer(result)
    light = result.convert("L")
    assert max(light.crop((0, 0, 940, 100)).tobytes()) < 10
    assert max(light.crop((460, 380, 500, 430)).tobytes()) > 170


@pytest.mark.parametrize(
    ("x", "y", "cx", "cy"),
    [(-117_376, -28_392, 1192, 480), (-78_344, -104_792, 1200, 429)],
)
def test_drop_detail_tracks_coastal_landmarks(
    api: httpx.Client, x: int, y: int, cx: int, cy: int
) -> None:
    # Last Point and Banana Sands hit the west and north crop boundaries.
    result = render(api, "/utils/drop", {"locale": "coast", "x": x, "y": y}, "JPEG")
    blue = result.getchannel("B").getpixel((cx, cy))
    assert isinstance(blue, int) and blue > 200
    light = result.convert("L")
    for dx, dy in ((-64, 0), (64, 0), (0, -64), (0, 64)):
        edge = light.getpixel((cx + dx, cy + dy))
        assert isinstance(edge, int) and edge > 150


@pytest.mark.parametrize("locale", ["missing", "invalid"])
def test_unavailable_map(api: httpx.Client, locale: str) -> None:
    response = api.post("/utils/drop", json={"locale": locale, "x": 0, "y": 0})
    assert response.status_code == 400
    assert "Map file" in response.text


def test_drop_requires_locale_filename(api: httpx.Client) -> None:
    response = api.post("/utils/drop", json={"locale": "test/invalid", "x": 0, "y": 0})
    assert response.status_code == 400


@pytest.fixture
def stats() -> dict[str, object]:
    entry = {
        "matchesPlayed": "42",
        "wins": "5",
        "winRatio": "11.9",
        "kills": "74",
        "kd": "2",
    }
    return {
        "playerName": "Storm",
        "inputType": "keyboardmouse",
        "playtime": {"days": "1", "hours": "2", "minutes": "3"},
        "battlePassLevel": 42.5,
        "overall": entry,
        "solo": {**entry, "top25": "21"},
        "duos": {**entry, "top12": "10"},
        "trios": {**entry, "top6": "8"},
        "squads": {**entry, "top6": "6"},
    }


@pytest.mark.parametrize(
    ("mode", "reason"), [("Normal", "team stats"), ("Competitive", "competitive stats")]
)
def test_stats_require_mode_data(
    api: httpx.Client, stats: dict[str, object], mode: str, reason: str
) -> None:
    response = api.post(f"/stats?type={mode}", json=stats)
    assert response.status_code == 400
    assert reason in response.text


def test_battle_pass_uses_fixed_gradient(
    api: httpx.Client, stats: dict[str, object]
) -> None:
    stats["teams"] = stats["overall"]
    image = render(api, "/stats", stats)
    stats["battlePassLevelBarColors"] = ["#ff0000", "#0000ff"]
    assert render(api, "/stats", stats) == image

    # The level text sets the bar's starting point, which varies with the font.
    row = image.crop((790, 131, 1004, 132)).convert("RGB").get_flattened_data()
    assert any(pixel == pytest.approx(GOLD, abs=2) for pixel in row)
    assert any(pixel == pytest.approx((255, 167, 53), abs=2) for pixel in row)


def test_cached_stats_template_keeps_players_separate(
    api: httpx.Client, stats: dict[str, object]
) -> None:
    stats["teams"] = stats["overall"]
    first = render(api, "/stats", stats)
    other = render(api, "/stats", {**stats, "playerName": "Alex"})
    again = render(api, "/stats", stats)
    assert first.size == (1505, 964)
    assert_blue_gradient(first)
    assert_card_corner(first, 40, 228)
    assert first.getpixel((74, 233)) == (*GOLD, 255)  # Overall badge
    assert_footer(first)
    changes = ImageChops.difference(first, other).getbbox(alpha_only=False)
    assert changes is not None and changes[3] < 159
    assert first == again


def test_only_verified_stats_show_the_discord_handle(
    api: httpx.Client, stats: dict[str, object]
) -> None:
    stats.update(teams=stats["overall"], playerName="W" * 16)
    unverified = render(api, "/stats", stats)
    stats["userName"] = "w" * 32
    assert render(api, "/stats", stats) == unverified

    stats["isVerified"] = True
    verified = render(api, "/stats", stats)
    stats["userName"] = "w" * 31 + "m"
    changed = render(api, "/stats", stats)
    bounds = ImageChops.difference(verified, changed).getbbox(alpha_only=False)
    assert bounds is not None and bounds[3] < 159
    assert_footer(verified)


def test_custom_background_does_not_replace_default(
    api: httpx.Client, stats: dict[str, object]
) -> None:
    stats["teams"] = stats["overall"]
    default = render(api, "/stats", stats)
    custom = {**stats, "backgroundImagePath": "map/test.png"}
    background = render(api, "/stats", custom)
    # Sample the exposed gap between Overall and Solo, outside the header tint.
    gap = (446, 400)
    assert background.getpixel(gap) == (0, 0, 0, 255)
    assert default.getpixel(gap) != background.getpixel(gap)
    assert render(api, "/stats", custom) == background
    assert render(api, "/stats", stats) == default


def test_competitive_stats_without_teams(
    api: httpx.Client, stats: dict[str, object]
) -> None:
    stats["competitive"] = {
        "rankedStatsEntries": [
            {
                "rankingType": 0,
                "currentDivision": 21,
                "currentDivisionName": "Unreal",
                "highestDivision": 21,
                "highestDivisionName": "Unreal",
                "ranking": "#123",
            }
        ],
        "earnings": "$200",
        "powerRanking": "456",
    }
    image = render(api, "/stats?type=Competitive", stats)
    assert image.size == (1505, 792)
    assert_footer(image)


def test_competitive_pr_rows_are_independent(
    api: httpx.Client, stats: dict[str, object]
) -> None:
    def competitive(**scores: str) -> Image.Image:
        return render(api, "/stats?type=Competitive", {**stats, "competitive": scores})

    both = competitive(epicPowerRanking="39,190", trackerPowerRanking="1,234,567")
    assert both == competitive(
        epicPowerRanking="39,190", trackerPowerRanking="1,234,567", powerRanking="2"
    )
    for partial, top, bottom in (
        (competitive(trackerPowerRanking="1,234,567"), 38, 104),
        (competitive(epicPowerRanking="39,190"), 104, 170),
    ):
        bounds = ImageChops.difference(both, partial).getbbox(alpha_only=False)
        assert bounds is not None
        x1, y1, x2, y2 = bounds
        assert 1310 <= x1 < x2 <= 1465
        assert top <= y1 < y2 <= bottom


@pytest.fixture
def locker() -> dict[str, object]:
    return {
        "requestId": "test",
        "locale": "en",
        "playerName": "Storm",
        "userName": "Alex",
        "items": [],
    }


ITEM = {
    "id": "outfit",
    "name": "Example",
    "description": "Legendary outfit",
    "source": "1,500",
    "sourceType": 1,
    "rarity": "legendary",
    "rarityColor": "#FBC363",
}


def test_locker_preserves_item_order_across_rows(
    api: httpx.Client, locker: dict[str, object]
) -> None:
    first = {**ITEM, "id": "rare", "rarity": "rare"}
    last = {**ITEM, "id": "epic", "rarity": "epic"}
    middle = [{**ITEM, "id": str(i)} for i in range(4)]
    locker["items"] = [first, *middle, last]
    normal = render(api, "/locker", locker, "JPEG")
    assert normal.size == (1132, 1047)
    assert_blue_gradient(normal)
    assert_card_corner(normal, 22, 126, scale=1132 / 828)
    assert normal.getpixel((49, 40)) == pytest.approx(GOLD, abs=5)  # Locker badge
    assert_footer(normal)
    locker["items"] = [last, *middle, first]
    swapped = render(api, "/locker", locker, "JPEG")
    # Three columns, with the swapped items in opposing corners.
    assert normal.crop((32, 144, 360, 528)) != swapped.crop((32, 144, 360, 528))
    assert normal.crop((768, 576, 1104, 976)) != swapped.crop((768, 576, 1104, 976))
    assert normal.crop((400, 144, 720, 976)) == swapped.crop((400, 144, 720, 976))


@pytest.mark.parametrize("count", [1, 4, 8])
def test_long_locker_labels_stay_inside_their_regions(
    api: httpx.Client, locker: dict[str, object], count: int
) -> None:
    locker.update(playerName="W" * 16, userName="w" * 32, items=[ITEM] * count)
    original = render(api, "/locker", locker, "JPEG")
    for field, value in [("playerName", "W" * 15 + "M"), ("userName", "w" * 31 + "m")]:
        changed = render(api, "/locker", {**locker, field: value}, "JPEG")
        changes = ImageChops.difference(original, changed).getbbox()
        assert changes is not None and changes[3] <= 160

    title = "SUPERLONGUNBROKENITEMNAMEWITHNOSEPARATORS"
    locker["items"] = [{**ITEM, "name": title}] + [ITEM] * (count - 1)
    wrapped = render(api, "/locker", locker, "JPEG")
    changes = ImageChops.difference(original, wrapped).getbbox()
    # JPEG chroma subsampling can affect a pixel beyond a 16px block.
    assert changes is not None and changes[1] > 144
    if count > 1:
        assert changes[2] <= (576 if count == 4 else 289)
    assert_footer(wrapped, 71 if count == 1 else None)


def test_unicode_locker_names(api: httpx.Client, locker: dict[str, object]) -> None:
    locker.update(
        playerName="صقر ツ", userName="René", items=[{**ITEM, "name": "星の翼"}]
    )
    image = render(api, "/locker", locker, "JPEG")
    locker["userName"] = "Rene\u0301"
    assert render(api, "/locker", locker, "JPEG") == image
    locker["playerName"] = "عاصفة ツ"
    assert render(api, "/locker", locker, "JPEG") != image


@pytest.mark.parametrize("count", [24, 80])
def test_locker_export_includes_a_bounded_preview(
    api: httpx.Client, locker: dict[str, object], count: int
) -> None:
    locker["items"] = [ITEM] * count
    response = api.post("/locker?preview=true&lossless=true", json=locker)
    assert response.status_code == 200
    content_type = response.headers["content-type"]
    assert content_type.startswith("multipart/mixed")
    boundary = content_type.split("boundary=")[1].strip('"').encode()
    _, full, thumbnail, _ = response.content.split(b"--" + boundary)
    with Image.open(BytesIO(full.split(b"\r\n\r\n", 1)[1])) as original:
        assert isinstance(original, JpegImagePlugin.JpegImageFile)
        assert original.quantization[0] == [1] * 64
        assert max(original.size) > 1600
        assert_footer(original)
        reference = ImageOps.scale(
            original, 1600 / original.width, Image.Resampling.BILINEAR
        )
    preview_data = thumbnail.split(b"\r\n\r\n", 1)[1].removesuffix(b"\r\n")
    assert len(preview_data) < 20_000_000
    with Image.open(BytesIO(preview_data)) as preview:
        assert isinstance(preview, JpegImagePlugin.JpegImageFile)
        assert preview.quantization[0] == [1] * 64
        assert JpegImagePlugin.get_sampling(preview) == 0
        assert max(preview.size) == 1600
        assert_footer(preview)
        # Compare every scanline, including where two independently rendered strips meet.
        assert preview.size == reference.size
        diff = ImageChops.difference(reference, preview).convert("L").tobytes()
        width = preview.width
        assert (
            max(sum(diff[i : i + width]) for i in range(0, len(diff), width))
            < 15 * width
        )


def test_detailed_locker_page_fits_discord_upload(
    api: httpx.Client, locker: dict[str, object]
) -> None:
    item = {
        **ITEM,
        "id": "noise",
        "name": "Legendary Outfit",
        "description": "Legendary outfit from Season 1",
        "source": "Battle Pass Season 1",
    }
    locker["items"] = [item] * 500
    response = api.post("/locker", json=locker)
    assert response.status_code == 200
    # A full-quality version of this fixture exceeds 20 MB. Keep the highest fitting quality.
    assert 18_000_000 < len(response.content) < 20_000_000
    with Image.open(BytesIO(response.content)) as image:
        assert image.format == "JPEG"
        assert max(image.size) == 6144


def test_locker_page_and_export_keep_maximum_quality_when_it_fits(
    api: httpx.Client, locker: dict[str, object]
) -> None:
    locker["items"] = [{**ITEM, "id": str(i)} for i in range(251)]
    for query in ("", "?lossless=true"):
        response = api.post("/locker" + query, json=locker)
        assert response.status_code == 200
        assert response.headers["content-type"] == "image/jpeg"
        # Read only the header of these large images. At quality 100 every
        # coefficient in the JPEG luminance quantization table is one.
        with Image.open(BytesIO(response.content)) as image:
            assert isinstance(image, JpegImagePlugin.JpegImageFile)
            assert image.quantization[0] == [1] * 64
            if query:
                assert JpegImagePlugin.get_sampling(image) == 0
            else:
                assert len(response.content) < 20_000_000


def test_locker_export_preserves_resolution_beyond_discord_limit(
    api: httpx.Client, locker: dict[str, object]
) -> None:
    locker["items"] = [{**ITEM, "id": "noise"}] * 501
    response = api.post("/locker", json=locker)
    assert response.status_code == 200
    # Allow for differences in fonts and artwork. Exports can exceed the target.
    assert len(response.content) == pytest.approx(50_000_000, rel=0.2)
    with Image.open(BytesIO(response.content)) as image:
        assert isinstance(image, JpegImagePlugin.JpegImageFile)
        assert max(image.size) > 6144
        assert JpegImagePlugin.get_sampling(image) == 0
        assert image.quantization[0] != [1] * 64


@pytest.mark.parametrize("count", [4000, 10000])
def test_full_locker_decodes_across_restart_intervals(
    api: httpx.Client, locker: dict[str, object], count: int
) -> None:
    locker["items"] = [ITEM] * count
    response = api.post("/locker", json=locker)
    assert response.status_code == 200
    with JpegImagePlugin.JpegImageFile(BytesIO(response.content)) as image:
        assert max(image.size) == 16_000
        assert JpegImagePlugin.get_sampling(image) == 0
        restarts = findall(rb"\xff([\xd0-\xd7])", response.content)
        assert [code[0] for code in restarts] == [
            0xD0 + i % 8 for i in range((image.height - 1) // 256)
        ]
        # Decode to the very last partial strip without allocating a second 16k bitmap.
        image.draft("RGB", (1600, 900))
        image.load()
        assert_blue_gradient(image)
        assert_footer(image)


def test_full_locker_carries_cards_across_strips(
    api: httpx.Client, locker: dict[str, object]
) -> None:
    # This grid has a partial final row and a width that isn't a multiple of 8.
    locker["items"] = [ITEM] * 5
    original = render(api, "/locker?lossless=true", locker, "JPEG")
    assert original.width % 8
    assert_footer(original)
    for index in (0, 4):
        items = [ITEM] * 5
        items[index] = {**ITEM, "rarity": "rare"}
        changed = render(
            api, "/locker?lossless=true", {**locker, "items": items}, "JPEG"
        )
        bounds = ImageChops.difference(original, changed).getbbox()
        assert bounds is not None
        # The changed card background must extend across at least one restart.
        assert bounds[1] // 256 < bounds[3] // 256
        assert bounds[3] - bounds[1] > 280


def test_export_enlarges_both_labels_without_overlapping(
    api: httpx.Client, locker: dict[str, object]
) -> None:
    item = {
        **ITEM,
        "description": "RARE EMOTE",
        "rarityColor": "#00ffff",
        "sourceType": 0,
        "source": "SEASON 4",
    }
    locker["items"] = [item] * 6

    def line_heights(path: str) -> list[int]:
        image = render(api, path, locker, "JPEG")
        # Both grids are 1132 px wide. Isolate the first card below the diagonal.
        caption = image.getchannel("G").crop((50, 448, 344, 572))
        data = caption.tobytes()
        width = caption.width
        rows = (max(data[i : i + width]) > 150 for i in range(0, len(data), width))
        return [sum(1 for _ in group) for lit, group in groupby(rows) if lit]

    page = line_heights("/locker")
    export = line_heights("/locker?lossless=true")
    assert len(page) == len(export) == 3
    assert export[1] > page[1]
    assert export[2] > page[2]


def test_locker_reuses_downloaded_artwork(
    api: httpx.Client, locker: dict[str, object], artwork: tuple[str, list[str]]
) -> None:
    origin, requests = artwork
    locker["items"] = [ITEM]
    missing = render(api, "/locker", locker, "JPEG")
    locker["items"] = [{**ITEM, "imageUrl": origin + "/item.png"}]
    downloaded = render(api, "/locker", locker, "JPEG")
    assert missing != downloaded
    assert downloaded == render(api, "/locker", locker, "JPEG")
    assert requests == ["/item.png"]


def test_locker_retries_invalid_artwork(
    api: httpx.Client, locker: dict[str, object], artwork: tuple[str, list[str]]
) -> None:
    origin, requests = artwork
    item = {**ITEM, "id": "retry"}
    locker["items"] = [item]
    placeholder = render(api, "/locker", locker, "JPEG")
    locker["items"] = [{**item, "imageUrl": origin + "/retry.png"}]
    assert render(api, "/locker", locker, "JPEG") == placeholder
    assert render(api, "/locker", locker, "JPEG") != placeholder
    assert requests == ["/retry.png", "/retry.png"]


def shop_entry(url: str) -> dict[str, object]:
    return {
        "id": "offer",
        "name": "Example",
        "size": 1,
        "regularPrice": "500",
        "finalPrice": "250",
        "fallbackImageUrl": url,
    }


def test_large_shop_queues_locker_exports_but_allows_small_requests(
    api: httpx.Client,
    locker: dict[str, object],
    artwork: tuple[str, list[str]],
    artwork_gate: tuple[Event, Event],
) -> None:
    origin, requests = artwork
    entered, release = artwork_gate
    row = {"id": "large", "entries": [shop_entry(origin + "/hold.png")]}
    large = {"title": "Shop", "date": "Today", "sections": [row] * 36}
    small = {"id": "small", "entries": [shop_entry(origin + "/small.png")]}
    export = {**ITEM, "id": "queued-export", "imageUrl": origin + "/export.png"}
    locker["items"] = [ITEM]
    with ThreadPoolExecutor(max_workers=2) as pool:
        shop = pool.submit(api.post, "/shop", json=large)
        try:
            assert entered.wait(timeout=5)
            # A single-item full-resolution export must wait, even without a preview.
            queued = pool.submit(
                api.post, "/locker?lossless=true", json={**locker, "items": [export]}
            )
            assert api.post("/locker", json=locker, timeout=5).status_code == 200
            assert (
                api.post(
                    "/shop", json={**large, "sections": [small]}, timeout=5
                ).status_code
                == 200
            )
            assert "/small.png" in requests
            assert "/export.png" not in requests
            assert not queued.done()
        finally:
            release.set()
        assert shop.result().status_code == 200
        assert queued.result().status_code == 200
        assert "/export.png" in requests


def test_shop_reuses_artwork_across_locales_and_isolates_creator_code(
    api: httpx.Client, artwork: tuple[str, list[str]]
) -> None:
    origin, requests = artwork
    shop = {
        "title": "Shop",
        "date": "Today",
        "sections": [
            {
                "id": "daily",
                "name": "Daily",
                "entries": [shop_entry(origin + "/item.png")],
            }
        ],
    }
    public = render(api, "/shop", shop)
    assert public.size == (1232, 713)
    assert_blue_gradient(public)
    assert_card_corner(public, 80, 288)
    assert_footer(public)
    assert render(api, "/shop", {**shop, "date": "Heute"}) != public
    assert render(api, "/shop", {**shop, "title": "Store"}) != public
    creator = render(
        api, "/shop", {**shop, "creatorCodeTitle": "Code", "creatorCode": "TEST"}
    )
    assert creator != public
    assert (
        render(api, "/shop", {**shop, "creatorCodeTitle": "Code", "creatorCode": "  "})
        == public
    )
    assert creator.crop((0, 222, *creator.size)) == public.crop((0, 222, *public.size))
    assert render(api, "/shop", shop) == public
    assert requests == ["/item.png"]


@pytest.mark.parametrize(
    ("route", "left", "top"), [("/shop", 80, 288), ("/shop/layout", 40, 124)]
)
def test_shop_timers_are_localized_overlays_hidden_on_owned_offers(
    api: httpx.Client, artwork: tuple[str, list[str]], route: str, left: int, top: int
) -> None:
    origin, requests = artwork
    entry = shop_entry(origin + "/timer.png")
    entry["isSpecial"] = True
    body = {
        "id": "daily",
        "name": "Daily",
        "title": "Shop",
        "date": "Today",
        "sections": [{"id": "daily", "entries": [entry]}],
    }
    owned = {**body, "ownedOfferIds": ["offer"]}
    plain = render(api, route, body)
    personal = render(api, route, owned)
    entry["timer"] = {"text": "3\u202fj", "leavesNextReset": False}
    later = render(api, route, body)
    changes = ImageChops.difference(plain, later).getbbox(alpha_only=False)
    assert changes is not None
    x1, y1, x2, y2 = changes
    # Keep the header, discounted price and rightmost plus sign intact.
    assert left + 120 <= x1 < x2 <= left + 214
    assert top + 314 <= y1 < y2 < top + 354
    entry["timer"] = {"text": "3 days", "leavesNextReset": False}
    assert render(api, route, body) != later
    entry["timer"] = {"text": "1 Tg.", "leavesNextReset": True}
    urgent = render(api, route, body)
    pixel = urgent.getpixel((left + 202, top + 323))
    assert isinstance(pixel, tuple) and pixel[:3] == GOLD
    assert render(api, route, owned) == personal
    del entry["timer"]
    assert render(api, route, body) == plain
    assert requests == ["/timer.png"]


def test_section_background_is_layout_only_and_respects_custom_uploads(
    api: httpx.Client, artwork: tuple[str, list[str]]
) -> None:
    origin, requests = artwork
    row = {"id": "row", "entries": [shop_entry(origin + "/section.png")]}
    layout = {"id": "daily", "name": "Daily", "sections": [row]}
    route = "/shop/layout"
    default = render(api, route, layout)
    themed = {**layout, "sectionBackgroundPath": "map/test.png"}
    custom = {**layout, "backgroundImagePath": "map/test.png"}
    section = render(api, route, themed)
    upload = render(api, route, custom)
    # On a black fixture, less of the navy overlay means a lower blue channel.
    sample = (8, section.height // 2)
    light = section.getchannel("B").getpixel(sample)
    dark = upload.getchannel("B").getpixel(sample)
    assert isinstance(light, int) and isinstance(dark, int) and light < dark
    assert render(api, route, {**themed, **custom}) == upload
    missing = {**layout, "sectionBackgroundPath": "missing.png"}
    assert render(api, route, missing) == default
    invalid = {**layout, "sectionBackgroundPath": "../bad.png"}
    assert api.post(route, json=invalid).status_code == 400
    shop = {"title": "Shop", "date": "Today", "sections": [row]}
    assert render(api, "/shop", {**shop, **themed}) == render(api, "/shop", shop)
    assert requests == ["/section.png"]


def test_long_shop_name_preserves_adjacent_card_and_price(
    api: httpx.Client, artwork: tuple[str, list[str]]
) -> None:
    origin, _ = artwork
    entry = shop_entry(origin + "/item.png")
    section = {"id": "long", "name": "Daily", "entries": [entry, entry]}
    layout = {"id": "test", "name": "Daily", "sections": [section]}
    short = render(api, "/shop/layout", layout)
    long = {**entry, "name": "星の翼 ✨ INTERGALACTICSTORMCHASER LEGENDARY EDITION"}
    section["entries"] = [long, entry]
    wrapped = render(api, "/shop/layout", layout)
    changes = ImageChops.difference(short, wrapped).getbbox(alpha_only=False)
    assert changes is not None
    left, top, right, bottom = changes
    assert 40 < left < right < 296
    assert 370 < top < bottom < 444


@pytest.mark.parametrize(("rows", "height"), [(1, 222), (12, 338)])
def test_creator_code_and_translated_label_fit_independently(
    api: httpx.Client, artwork: tuple[str, list[str]], rows: int, height: int
) -> None:
    origin, requests = artwork
    shop = {
        "title": "Item Shop",
        "date": "Today",
        "creatorCodeTitle": "Creator code",
        "creatorCode": "EASYFNSTATS",
        "sections": [{"id": "daily", "entries": [shop_entry(origin + "/item.png")]}]
        * rows,
    }
    image = render(api, "/shop", shop).convert("RGB")
    localized = render(
        api, "/shop", {**shop, "creatorCodeTitle": "Unterstütze einen Creator"}
    )
    changed = render(api, "/shop", {**shop, "creatorCode": "LONG-CREATOR.CODE"})
    label = ImageChops.difference(image, localized.convert("RGB")).getbbox()
    # Locate the yellow badge on the blue header. Its label can recenter when
    # a different code changes the badge width, even with the same translation.
    header = image.crop((0, 0, image.width, height))
    badge = ImageChops.subtract(
        header.getchannel("G"), header.getchannel("B")
    ).getbbox()
    assert label is not None and badge is not None
    assert header.getpixel((badge[0] + 8, (badge[1] + badge[3]) // 2)) == GOLD
    assert min(label[0], badge[0]) > image.width // 2
    assert label[3] < badge[1] < badge[3] < header.height
    # The creator block should span roughly half the header, centered vertically.
    assert 0.4 * height < badge[3] - label[1] < 0.65 * height
    assert (badge[3] + label[1]) / 2 == pytest.approx(height / 2, abs=height * 0.05)
    assert badge[2] - badge[0] <= image.width // 3
    assert ImageChops.difference(image, changed.convert("RGB")).crop(badge).getbbox()
    assert requests == ["/item.png"]


def test_shop_fits_the_discord_gallery_without_losing_rows(
    api: httpx.Client, artwork: tuple[str, list[str]]
) -> None:
    origin, requests = artwork
    entry = {**shop_entry(origin + "/item.png"), "backgroundColors": ["#ff0000"]}
    row = {"id": "daily", "name": "Daily", "entries": [entry] * 4}
    shop = {"title": "Shop", "date": "Today", "sections": [row] * 12}
    image = render(api, "/shop", shop)
    # Three columns of four rows nearly fill a 566 x 350 gallery slot.
    assert image.size == (3504, 2276)
    assert image.getchannel("R").getpixel((3200, 1746)) == 255  # last card

    layout = {"id": "daily", "name": "Daily", "sections": [row] * 4}
    page = render(api, "/shop/layout", layout)
    # Four rows fit as two columns. The shared title takes up space only once.
    assert page.size == (2288, 998)
    assert_footer(page)
    assert page.getchannel("R").getpixel((2024, 532)) == 255
    assert requests == ["/item.png"]


@pytest.mark.parametrize(
    ("count", "columns", "depth", "bottom"),
    [(108, 9, 12, 9), (109, 8, 14, 5), (117, 9, 13, 9), (118, 10, 12, 8)],
)
def test_full_shop_wraps_instead_of_leaving_one_row_at_the_bottom(
    api: httpx.Client,
    artwork: tuple[str, list[str]],
    count: int,
    columns: int,
    depth: int,
    bottom: int,
) -> None:
    origin, _ = artwork
    entry = {**shop_entry(origin + "/item.png"), "backgroundColors": ["#ff0000"]}
    row = {"id": "daily", "entries": [entry]}
    shop = {"title": "Shop", "date": "Today", "sections": [row] * count}
    image = render(api, "/shop", shop)
    # The PNG pixel budget scales large shops. Sample the red fill inside each card.
    width = 96 + columns * 1136
    header = round(width * 0.07)  # These wide grids use the 7% minimum.
    height = header + depth * 442 - 16 + round(width * 80 / 1505)
    assert image.width / image.height == pytest.approx(width / height, abs=0.001)
    red = image.getchannel("R")
    for level in range(depth):
        y = round((header + 102 + level * 442) * image.height / height)
        occupied = [
            red.getpixel((round((112 + column * 1136) * image.width / width), y)) == 255
            for column in range(columns)
        ]
        expected = bottom if level == depth - 1 else columns
        assert occupied == [column < expected for column in range(columns)]


def test_shop_layout_measures_the_short_last_column(
    api: httpx.Client, artwork: tuple[str, list[str]]
) -> None:
    origin, _ = artwork
    entry = shop_entry(origin + "/item.png")
    row = {"id": "main", "entries": [entry] * 4}
    last = {"id": "last", "entries": [{**entry, "backgroundColors": ["#ff0000"]}]}
    layout = {"id": "daily", "name": "Daily", "sections": [row, row, last]}
    image = render(api, "/shop/layout", layout)
    assert image.size == (1472, 954)
    # The final card occupies its own narrow column beside the two full rows.
    assert image.getchannel("R").getpixel((1200, 140)) == 255


def test_shop_layout_stacks_half_cards_and_shares_artwork(
    api: httpx.Client, artwork: tuple[str, list[str]]
) -> None:
    origin, requests = artwork
    entry = shop_entry(origin + "/item.png")
    entry["backgroundColors"] = ["#ff0000"]
    section = {
        "id": "featured",
        "entries": [
            {**entry, "id": "top", "size": 0.5},
            {**entry, "id": "bottom", "size": 0.5},
            entry,
        ],
    }
    layout = {"id": "main", "name": "Featured", "sections": [section]}
    with ThreadPoolExecutor(max_workers=4) as pool:
        jobs = [pool.submit(render, api, "/shop/layout", layout) for _ in range(4)]
        images = [job.result() for job in jobs]
    image = images[0]
    assert image.size == (608, 516)
    assert_footer(image)
    assert all(other == image for other in images[1:])
    # Sample the red card fills away from the icon. Only the first column
    # exposes the blue canvas in the gap between the stacked half tiles.
    red = image.getchannel("R")
    assert red.getpixel((72, 140)) == 255
    gap = red.getpixel((72, 304))
    assert isinstance(gap, int) and gap < 40
    assert red.getpixel((72, 328)) == 255
    assert red.getpixel((344, 304)) == 255
    assert image.getchannel("A").getpixel((0, 0)) == 0
    assert requests == ["/item.png"] * 2  # one rendered card per tile size


def test_shop_layout_cache_tracks_banner_changes(
    api: httpx.Client, artwork: tuple[str, list[str]]
) -> None:
    origin, requests = artwork
    entry = shop_entry(origin + "/item.png")
    section = {"id": "special", "entries": [entry]}
    layout = {"id": "main", "name": "Special", "sections": [section]}
    plain = render(api, "/shop/layout", layout)
    entry["banner"] = {"text": "New", "colors": ["#ffff00", "#000000"]}
    tagged = render(api, "/shop/layout", layout)
    assert tagged != plain
    assert requests == ["/item.png"]
    assert render(api, "/shop/layout?isNewShop=true", layout) == tagged
    assert requests == ["/item.png"] * 2


def test_shop_refresh_retries_invalid_artwork(
    api: httpx.Client, artwork: tuple[str, list[str]]
) -> None:
    origin, requests = artwork
    # The fixture returns corrupt data on the first request to this URL.
    entry = shop_entry(origin + "/retry.png")
    section = {"id": "retry", "entries": [entry]}
    layout = {"id": "main", "name": "Retry", "sections": [section]}
    placeholder = render(api, "/shop/layout", layout)
    recovered = render(api, "/shop/layout?isNewShop=true", layout)
    assert recovered != placeholder
    assert render(api, "/shop/layout", layout) == recovered
    assert requests == ["/retry.png", "/retry.png"]


def activity_request(peaks: list[int | None]) -> dict[str, object]:
    return {
        "hourlyPeakPlayers": peaks,
        "dayLabels": ["Dec 26", "27", "28", "29", "30", "31", "Jan 1"],
        "title": "Hourly peak players",
        "period": "7 days · UTC",
    }


def test_island_activity_preserves_missing_hours(api: httpx.Client) -> None:
    peaks: list[int | None] = [100] * 168
    peaks[48:96] = [None] * 48
    peaks[120] = 150
    graph = render(api, "/utils/islandActivity", activity_request(peaks)).convert("RGB")
    assert graph.size == (1308, 576)
    assert graph.getpixel((0, 0)) == (32, 35, 45)
    # The cyan line is present on either side of the gap, never over it.
    for hour in (24, 72, 110):
        x = round((44 + 374 * hour / 168) * 3)
        column = graph.crop((x, 159, x + 1, 475))
        blue = column.getchannel("B").getextrema()[1]
        assert isinstance(blue, (int, float)) and (blue > 200) == (hour != 72)
    x = round((44 + 374 * 120 / 168) * 3)
    assert graph.getpixel((x, 159)) == (120, 230, 255)


@pytest.mark.parametrize("peak", [0, 1, 1_000_000])
def test_island_activity_single_point(api: httpx.Client, peak: int) -> None:
    graph = render(
        api, "/utils/islandActivity", activity_request([None] * 167 + [peak])
    )
    assert graph.size == (1308, 576)


@pytest.mark.parametrize("peaks", [[None] * 168, [-1] * 168, [0] * 167, [1] * 169])
def test_invalid_island_activity(api: httpx.Client, peaks: list[int | None]) -> None:
    response = api.post("/utils/islandActivity", json=activity_request(peaks))
    assert response.status_code == 400
