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
    assert any(pixel == pytest.approx((255, 230, 76), abs=2) for pixel in row)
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


def test_locker_export_includes_a_bounded_preview(
    api: httpx.Client, locker: dict[str, object]
) -> None:
    locker["items"] = [ITEM] * 24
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
    with Image.open(BytesIO(thumbnail.split(b"\r\n\r\n", 1)[1])) as preview:
        assert preview.format == "JPEG"
        assert max(preview.size) == 1600
        assert_footer(preview)


def test_large_locker_lossless_overrides_page_quality(
    api: httpx.Client, locker: dict[str, object]
) -> None:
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
    assert public.size == (1232, 829)
    assert_blue_gradient(public)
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
    assert creator.crop((0, 338, *creator.size)) == public.crop((0, 338, *public.size))
    assert render(api, "/shop", shop) == public
    assert requests == ["/item.png"]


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


def test_creator_code_and_translated_label_fit_independently(
    api: httpx.Client, artwork: tuple[str, list[str]]
) -> None:
    origin, requests = artwork
    shop = {
        "title": "Item Shop",
        "date": "Today",
        "creatorCodeTitle": "Creator code",
        "creatorCode": "EASYFNSTATS",
        "sections": [{"id": "daily", "entries": [shop_entry(origin + "/item.png")]}],
    }
    image = render(api, "/shop", shop).convert("RGB")
    localized = render(
        api, "/shop", {**shop, "creatorCodeTitle": "Unterstütze einen Creator"}
    )
    changed = render(api, "/shop", {**shop, "creatorCode": "LONG-CREATOR.CODE"})
    label = ImageChops.difference(image, localized.convert("RGB")).getbbox()
    # Locate the yellow badge on the blue header. Its label can recenter when
    # a different code changes the badge width, even with the same translation.
    header = image.crop((0, 0, image.width, 338))
    badge = ImageChops.subtract(
        header.getchannel("G"), header.getchannel("B")
    ).getbbox()
    assert label is not None and badge is not None
    assert min(label[0], badge[0]) > image.width // 2
    assert label[3] < badge[1] < badge[3] < header.height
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
    header = max(338, round(width * 0.07))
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
