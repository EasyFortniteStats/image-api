from collections.abc import Mapping
from concurrent.futures import ThreadPoolExecutor
from io import BytesIO

import httpx
import pytest
from PIL import Image, ImageChops, JpegImagePlugin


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
        middle = image.getpixel((x, image.height // 2))
        lower = image.getpixel((x, image.height * 3 // 4))
        assert isinstance(middle, tuple) and isinstance(lower, tuple)
        assert middle[:3] == pytest.approx((16, 79, 196), abs=5)
        assert lower[:3] == pytest.approx((15, 58, 154), abs=5)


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
    ("progress", "width"), [(0, 0), (0.01, 20), (0.5, 250), (1, 500)]
)
def test_progress_fill(api: httpx.Client, progress: float, width: int) -> None:
    bar = render(
        api,
        "/utils/progressBar",
        {
            "text": "XP",
            "progress": progress,
            "gradientColors": ["#ff0000", "#0000ff"],
        },
    )
    assert bar.size == (568, 30)
    # Count filled pixels along the center line, excluding the label and translucent track.
    alpha = bar.getchannel("A").crop((0, 15, 500, 16))
    assert sum(alpha.histogram()[128:]) == width


def test_drop_marker_is_anchored_above_target(api: httpx.Client) -> None:
    # These coordinates land at (256, 256) after the API's fixed map offsets
    # of (-12200, 3200) on our small 512px fixture.
    drop = {"x": 3_812_500, "y": -1_000_000, "locale": "test"}
    result = render(api, "/utils/drop", drop, "JPEG")
    assert result.size == (512, 512)
    # All four random marker variants fit the same 128px box on the black map.
    bounds = result.getbbox()
    assert bounds is not None
    left, top, right, bottom = bounds
    assert 192 <= left < 256 < right <= 320
    assert 128 <= top < 192 < bottom <= 256


def test_missing_map(api: httpx.Client) -> None:
    response = api.post("/utils/drop", json={"locale": "missing", "x": 0, "y": 0})
    assert response.status_code == 400
    assert "Map file" in response.text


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
        "battlePassLevelBarColors": ["#ffff00", "#ff8800"],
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


def test_cached_stats_template_keeps_players_separate(
    api: httpx.Client, stats: dict[str, object]
) -> None:
    stats["teams"] = stats["overall"]
    first = render(api, "/stats", stats)
    other = render(api, "/stats", {**stats, "playerName": "Alex"})
    again = render(api, "/stats", stats)
    assert first.size == (1505, 807)
    assert_blue_gradient(first)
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
    assert background.getpixel((800, 80)) == (0, 0, 0, 255)
    assert default.getpixel((800, 80)) != background.getpixel((800, 80))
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
    assert image.size == (1505, 654)
    assert_footer(image)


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
    assert normal.size == (1480, 913)
    assert_blue_gradient(normal)
    assert_footer(normal)
    locker["items"] = [last, *middle, first]
    swapped = render(api, "/locker", locker, "JPEG")
    # Only the first card in each row should change.
    assert normal.crop((50, 183, 306, 496)) != swapped.crop((50, 183, 306, 496))
    assert normal.crop((50, 521, 306, 834)) != swapped.crop((50, 521, 306, 834))
    assert normal.crop((331, 183, 1430, 496)) == swapped.crop((331, 183, 1430, 496))


def test_large_locker_lossless_overrides_page_quality(
    api: httpx.Client, locker: dict[str, object]
) -> None:
    # 251 is the first page size for which the default JPEG quality drops below 100.
    locker["items"] = [{**ITEM, "id": str(i)} for i in range(251)]
    for query, maximum_quality in [("", False), ("?lossless=true", True)]:
        response = api.post("/locker" + query, json=locker)
        assert response.status_code == 200
        assert response.headers["content-type"] == "image/jpeg"
        # Read only the header of these large images. At quality 100 every
        # coefficient in the JPEG luminance quantization table is one.
        with Image.open(BytesIO(response.content)) as image:
            assert isinstance(image, JpegImagePlugin.JpegImageFile)
            assert (image.quantization[0] == [1] * 64) is maximum_quality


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
    assert public.size == (2492, 1047)
    assert_blue_gradient(public)
    assert_footer(public)
    assert render(api, "/shop", {**shop, "date": "Heute"}) != public
    assert render(api, "/shop", {**shop, "title": "Store"}) != public
    creator = render(
        api, "/shop", {**shop, "creatorCodeTitle": "Code", "creatorCode": "TEST"}
    )
    assert creator != public
    assert render(api, "/shop", shop) == public
    assert requests == ["/item.png"]


def test_long_shop_name_preserves_adjacent_card_and_price(
    api: httpx.Client, artwork: tuple[str, list[str]]
) -> None:
    origin, _ = artwork
    entry = shop_entry(origin + "/item.png")
    section = {"id": "long", "name": "Daily", "entries": [entry, entry]}
    short = render(api, "/shop/section", section)
    long = {**entry, "name": "星の翼 ✨ INTERGALACTICSTORMCHASER LEGENDARY EDITION"}
    section["entries"] = [long, entry]
    wrapped = render(api, "/shop/section", section)
    changes = ImageChops.difference(short, wrapped).getbbox(alpha_only=False)
    assert changes is not None
    left, top, right, bottom = changes
    assert 0 < left < right < 256
    assert 350 < top < bottom < 425


def test_shop_section_stacks_half_cards_and_shares_artwork(
    api: httpx.Client, artwork: tuple[str, list[str]]
) -> None:
    origin, requests = artwork
    entry = shop_entry(origin + "/item.png")
    section = {
        "id": "featured",
        "entries": [
            {**entry, "id": "top", "size": 0.5},
            {**entry, "id": "bottom", "size": 0.5},
            entry,
        ],
    }
    with ThreadPoolExecutor(max_workers=4) as pool:
        jobs = [pool.submit(render, api, "/shop/section", section) for _ in range(4)]
        images = [job.result() for job in jobs]
    image = images[0]
    assert image.size == (1096, 523)
    assert_footer(image)
    assert all(other == image for other in images[1:])
    alpha = image.getchannel("A")
    # The first column has a gap between cards. The second spans both rows.
    assert [alpha.getpixel((128, y)) for y in (100, 260, 340)] == [255, 0, 255]
    assert alpha.getpixel((408, 260)) == 255
    assert alpha.getpixel((688, 260)) == 0
    assert requests == ["/item.png"]


def test_shop_section_cache_tracks_banner_changes(
    api: httpx.Client, artwork: tuple[str, list[str]]
) -> None:
    origin, requests = artwork
    entry = shop_entry(origin + "/item.png")
    section = {"id": "special", "entries": [entry]}
    plain = render(api, "/shop/section", section)
    entry["banner"] = {"text": "New", "colors": ["#ffff00", "#000000"]}
    tagged = render(api, "/shop/section", section)
    assert tagged != plain
    assert render(api, "/shop/section?isNewShop=true", section) == tagged
    assert requests == ["/item.png"]


def test_shop_refresh_retries_invalid_artwork(
    api: httpx.Client, artwork: tuple[str, list[str]]
) -> None:
    origin, requests = artwork
    # The fixture returns corrupt data on the first request to this URL.
    entry = shop_entry(origin + "/retry.png")
    section = {"id": "retry", "entries": [entry]}
    placeholder = render(api, "/shop/section", section)
    recovered = render(api, "/shop/section?isNewShop=true", section)
    assert recovered != placeholder
    assert render(api, "/shop/section", section) == recovered
    assert requests == ["/retry.png", "/retry.png"]
