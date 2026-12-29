from base64 import b64encode
from io import BytesIO
from itertools import pairwise

import httpx
import pytest
from PIL import Image, ImageChops
from test_api import GOLD, MINT, assert_blue_gradient, assert_footer, render


def test_sprite_collection(api: httpx.Client) -> None:
    artwork = BytesIO()
    Image.new("RGB", (512, 512), "lime").save(artwork, "WEBP", lossless=True)
    entry: dict[str, object] = {
        "name": "Entengeist",
        "image": b64encode(artwork.getvalue()).decode(),
        "rarity": "epic",
        "count": 2,
        "xp": 0,
        "starter": True,
        "inRotation": True,
    }
    body: dict[str, object] = {
        "playerName": "Player",
        "userName": "Handle",
        "seasons": [
            {
                "name": "Chapter 8 Season 1",
                "points": "1,234 extraction points",
                "items": [entry],
            },
            {"name": "Chapter 7 Season 3", "items": [{"name": "Missing", "count": 1}]},
        ],
    }
    original = render(api, "/sprites", body, "JPEG")
    assert_blue_gradient(original)
    assert_footer(original)
    pixel = original.getpixel((original.width // 2, original.height // 3))
    assert isinstance(pixel, tuple) and pixel[1] > 220

    for key, value in (
        ("xp", None),
        ("count", 1),
        ("equipped", True),
        ("image", "YmFk"),
    ):
        previous = entry.get(key)
        entry[key] = value
        edited = render(api, "/sprites", body, "JPEG")
        assert ImageChops.difference(original, edited).getbbox()
        entry[key] = previous if previous is not None else False

    stamped: list[bytes] = []
    for stamps in range(4):
        entry["stamps"] = stamps
        image = render(api, "/sprites", body, "JPEG")
        stamped.append(image.crop((0, 226, image.width, image.height // 2)).tobytes())
    assert len(set(stamped)) == 4


@pytest.mark.parametrize(
    "seasons",
    [
        [],
        [None],
        [{"name": "Season", "items": []}],
        [{"name": "Season", "items": [None]}],
        [{"name": "Season", "items": [{"name": "Nox", "count": 0}]}],
        [{"name": "Season", "items": [{"name": "Nox", "count": 1, "xp": -1}]}],
        [{"name": "Season", "items": [{"name": "Nox", "count": 1}] * 513}],
    ],
)
def test_invalid_sprite_collection(api: httpx.Client, seasons: list[object]) -> None:
    response = api.post("/sprites", json={"playerName": "Player", "seasons": seasons})
    assert response.status_code == 400


@pytest.mark.parametrize("deck", [True, False])
@pytest.mark.parametrize("mastered", [True, False])
def test_sprite_progress_strip(api: httpx.Client, deck: bool, mastered: bool) -> None:
    progress = {"level": 2, "earned": 300, "required": 600}
    item: dict[str, object] = {
        "name": "Frozen Adventure Sprite",
        "count": 2,
        "mastered": mastered,
        "xp": 700,
        "levelProgress": progress,
    }
    # Four cards keep the grid at its native scale.
    body: dict[str, object] = {
        "deck": deck,
        "playerName": "Player",
        "seasons": [{"name": "Season", "items": [item] * 4}],
    }
    half = render(api, "/sprites", body, "JPEG")
    color = GOLD if mastered else MINT
    assert half.getpixel((50, 505)) == pytest.approx(color, abs=8)
    # Status is conveyed by the color and icon, leaving room for the localized
    # level and XP on one line. Neither should affect the art or the name.
    body["ownedLabel"] = "Im Besitz"
    body["masteredLabel"] = "Gemeistert"
    previous = render(api, "/sprites", body, "JPEG")
    assert half.crop((44, 226, 300, 538)) == previous.crop((44, 226, 300, 538))
    body["levelLabel"] = "Stufe"
    localized = render(api, "/sprites", body, "JPEG")
    assert ImageChops.difference(half, localized).crop((88, 504, 166, 538)).getbbox()
    progress.update(level=1, earned=0, required=400)
    item["xp"] = 0
    start = render(api, "/sprites", body, "JPEG")
    assert ImageChops.difference(start, localized).crop((172, 504, 300, 538)).getbbox()
    # Stay clear of JPEG blocks shared with the changed text.
    assert start.crop((44, 226, 300, 492)) == half.crop((44, 226, 300, 492))
    assert start.crop((44, 504, 78, 538)) == half.crop((44, 504, 78, 538))


@pytest.mark.parametrize("deck", [True, False])
def test_mastered_sprite_at_level_cap(api: httpx.Client, deck: bool) -> None:
    item = {
        "name": "Duck Sprite",
        "count": 2,
        "mastered": True,
        "xp": 4000,
        "levelProgress": {"level": 5},
    }
    body = {
        "deck": deck,
        "playerName": "Player",
        "seasons": [{"name": "Season", "items": [item] * 4}],
    }
    capped = render(api, "/sprites", body, "JPEG")
    assert capped.getpixel((50, 505)) == pytest.approx(GOLD, abs=8)
    # The level label and localized total XP remain visible at the cap.
    localized = render(
        api, "/sprites", {**body, "levelLabel": "Stufe", "locale": "de"}, "JPEG"
    )
    change = ImageChops.difference(capped, localized)
    assert change.crop((88, 504, 166, 538)).getbbox()
    assert change.crop((172, 504, 300, 538)).getbbox()


@pytest.mark.parametrize("deck", [True, False])
def test_sprite_ownership_strips(api: httpx.Client, deck: bool) -> None:
    card = {"name": "Stitchup", "count": 1, "xp": 0}
    items = [card, {**card, "mastered": True}, {**card, "mastered": False}, card]
    body = {
        "deck": deck,
        "playerName": "Player",
        "seasons": [{"name": "Season", "items": items}],
    }
    image = render(api, "/sprites", body, "JPEG")
    # Unknown mastery stays owned. Only confirmed mastery gets a gold strip.
    for i, color in enumerate((MINT, GOLD, MINT, MINT)):
        for x in (7, 249):
            assert image.getpixel((44 + 270 * i + x, 520)) == pytest.approx(
                color, abs=8
            )
    localized = render(
        api,
        "/sprites",
        {**body, "ownedLabel": "Im Besitz", "masteredLabel": "Vollständig gemeistert"},
        "JPEG",
    )
    diff = ImageChops.difference(image, localized)
    assert diff.crop((44, 504, 300, 538)).getbbox()
    assert diff.crop((314, 504, 570, 538)).getbbox()
    # The long label anchors the icon to the left inset. The crown has three
    # distinct tips and a solid base, even at the native card size.
    crown = localized.getchannel("R").crop((321, 510, 359, 531))
    for y, sections in ((8, 3), (15, 1)):
        row = crown.crop((0, y, crown.width, y + 1)).tobytes()
        ink = [value < 120 for value in row]
        assert sum(dark and not prev for prev, dark in pairwise(ink)) == sections


@pytest.mark.parametrize(
    "overrides",
    [
        {"count": 0},
        {"mastered": None},
        {"xp": None},
        {"xp": 5},
        {"levelProgress": {"level": 2}},
        {"levelProgress": {"level": 2, "earned": 0}},
        {"levelProgress": {"level": 2, "required": 600}},
        {"levelProgress": {"level": 5}},
        {"mastered": True, "levelProgress": {"level": 5, "earned": 0, "required": 100}},
        {"mastered": True, "levelProgress": {"level": 6}},
        {"levelProgress": {"level": 5, "earned": 1, "required": 100}},
        {"levelProgress": {"level": 1, "earned": 100, "required": 100}},
        {"levelProgress": {"level": 1, "earned": 0, "required": 0}},
    ],
)
def test_invalid_sprite_progress(
    api: httpx.Client, overrides: dict[str, object]
) -> None:
    card = {
        "name": "Dirk",
        "count": 1,
        "mastered": False,
        "xp": 100,
        "levelProgress": {"level": 1, "earned": 100, "required": 400},
        **overrides,
    }
    body = {
        "deck": True,
        "playerName": "Player",
        "seasons": [{"name": "Season", "items": [card]}],
    }
    assert api.post("/sprites", json=body).status_code == 400


def test_calendar_departures_and_combined_totals(api: httpx.Client) -> None:
    first: dict[str, object] = {"name": "Water", "inRotation": True}
    last: dict[str, object] = {"name": "Earth", "inRotation": True}
    later: dict[str, object] = {"name": "Leaves tomorrow", "date": "2027-01-09", "items": [last]}
    body: dict[str, object] = {
        "deck": True,
        "calendar": True,
        "seasons": [{"name": "Leaves today", "date": "2027-01-08", "items": [first]}, later],
    }
    public = render(api, "/sprites", body, "JPEG")
    later["name"] = "Leaves next week"
    assert ImageChops.difference(
        public, render(api, "/sprites", body, "JPEG")
    ).getbbox()
    last.update(count=1, mastered=False)
    body.update(
        playerName="Player",
        deckTotals={"total": 2, "found": 1, "mastered": 0, "unmastered": 1},
    )
    render(api, "/sprites", body, "JPEG")
    assert api.post("/sprites", json={**body, "calendar": False}).status_code == 400
    invalid = {"total": 2, "found": 0, "mastered": 0, "unmastered": 0}
    assert api.post("/sprites", json={**body, "deckTotals": invalid}).status_code == 400
    later.update(upcoming=True, name="Expected next week")
    assert api.post("/sprites", json=body).status_code == 400
    last["inRotation"] = False
    render(api, "/sprites", body, "JPEG")
    first["inRotation"] = False
    assert api.post("/sprites", json=body).status_code == 400


@pytest.mark.parametrize(
    "sizes",
    [
        # Full calendar, available only, and expanded variants from the same rotation.
        [(3, 3, 4), (7,), (1,), (2,), (5,), (1,), (2,), (10, 14)],
        [(3, 4), (10, 14)],
        [(3, 17, 23), (43,), (1,), (2,), (17,), (1,), (2,), (21, 22)],
    ],
)
def test_calendar_gallery_fit(api: httpx.Client, sizes: list[tuple[int, ...]]) -> None:
    groups: list[dict[str, object]] = []
    for day, counts in enumerate(sizes, 1):
        for index, count in enumerate(counts):
            upcoming = day < len(sizes) and (len(counts) == 1 or len(counts) == 3 and index == 0)
            groups.append(
                {
                    "date": f"2027-01-{day:02}",
                    "name": "Expected" if upcoming else "Leaving",
                    "upcoming": upcoming,
                    "points": "09:00 UTC",
                    "items": [{"name": "Nox", "inRotation": not upcoming}] * count,
                }
            )
    body = {"calendar": True, "deck": True, "seasons": groups}
    image = render(api, "/sprites", body, "JPEG")
    assert 1.4 <= image.width / image.height <= 1.7
    assert image.width * image.height <= 18_000_000
    assert_footer(image)


def test_calendar_unknowns_share_the_day_and_exclude_progress(
    api: httpx.Client,
) -> None:
    mystery: dict[str, object] = {
        "name": "New Sprite",
        "unrevealed": True,
        "additional": 2,
    }
    family: dict[str, object] = {
        "name": "Water",
        "inRotation": True,
        "additional": 6,
        "groupFound": 1,
        "groupMastered": 0,
    }
    leaves: dict[str, object] = {
        "name": "Leaving",
        "date": "2027-01-08",
        "items": [family],
    }
    body: dict[str, object] = {
        "deck": True,
        "calendar": True,
        "playerName": "Player",
        "deckTotals": {"total": 7, "found": 1, "mastered": 0, "unmastered": 1},
        "seasons": [
            {
                "name": "Expected",
                "date": "2027-01-08",
                "items": [mystery],
                "upcoming": True,
            },
            leaves,
        ],
    }
    same_day = render(api, "/sprites", body, "JPEG")
    # Sample the two status stripes beside the shared date.
    top = same_day.width // 12 + 100
    assert same_day.getpixel((252, top)) == pytest.approx(MINT, abs=10)
    assert same_day.getpixel((252, top + 340)) == pytest.approx((255, 133, 125), abs=10)
    leaves["date"] = "2027-01-09"
    assert render(api, "/sprites", body, "JPEG").height > same_day.height
    mystery["count"] = 1
    assert api.post("/sprites", json=body).status_code == 400
    mystery["count"] = 0
    family["groupFound"] = 8
    assert api.post("/sprites", json=body).status_code == 400


def test_season_deck(api: httpx.Client) -> None:
    # Keep catalog order even when the last Sprite has higher XP or is equipped.
    items: list[dict[str, object]] = [
        {"name": name, "rarity": "rare"} for name in ("Zee", "Nox", "Fin", "Chiri")
    ]
    body: dict[str, object] = {
        "deck": True,
        "seasons": [{"name": "Chapter 8 Season 1", "items": items}],
    }
    public = render(api, "/sprites", body, "JPEG")
    assert_blue_gradient(public)
    assert_footer(public)
    body["playerName"] = "Player"
    empty = render(api, "/sprites", body, "JPEG")
    assert empty.height > public.height
    items[-1].update(count=2, xp=100, equipped=True)
    body["ownedLabel"] = "Im Besitz"
    owned = render(api, "/sprites", body, "JPEG")
    difference = ImageChops.difference(empty, owned)
    assert difference.crop((0, 0, owned.width, 140)).getbbox()
    assert not difference.crop((0, 200, 820, owned.height)).getbbox()
    assert difference.crop((860, 225, owned.width, 540)).getbbox()
    body["ownedLabel"] = "Owned"
    localized = render(api, "/sprites", body, "JPEG")
    assert ImageChops.difference(owned, localized).getbbox()
    del body["playerName"]
    assert api.post("/sprites", json=body).status_code == 400
    items[-1]["count"] = 0
    assert api.post("/sprites", json=body).status_code == 400
    items[-1] = {"name": "Chiri"}
    body["seasons"] = [{"name": "Season", "items": items}] * 2
    assert api.post("/sprites", json=body).status_code == 400


def test_personal_deck_across_seasons(api: httpx.Client) -> None:
    current = {"name": "Infinite", "items": [{"name": "Nox", "count": 2, "mastered": True}]}
    old = {"name": "Runners", "items": [{"name": "Water"}]}
    body: dict[str, object] = {
        "deck": True,
        "playerName": "Player",
        "seasons": [current, old],
        "deckTotals": {"total": 2, "found": 1, "mastered": 1, "unmastered": 0},
    }
    full = render(api, "/sprites", body, "JPEG")
    body["missingLabel"] = "Fehlt"
    translated = render(api, "/sprites", body, "JPEG")
    diff = ImageChops.difference(full, translated).getbbox()
    assert diff and diff[1] > full.height // 2
    body["seasons"] = [old]
    missing = render(api, "/sprites", body, "JPEG")
    assert missing.height < full.height
    del body["deckTotals"]
    recalculated = render(api, "/sprites", body, "JPEG")
    assert ImageChops.difference(missing, recalculated).crop((0, 0, missing.width, 140)).getbbox()


def test_deck_keeps_each_family_on_one_line(api: httpx.Client) -> None:
    items = [
        {
            "name": f"{style} {name}",
            "familyName": name,
            "dexNumber": dex,
            "variantLabel": style,
        }
        for dex, name in enumerate(("Nox", "Specks", "Stitchup", "Dirk"), 70)
        for style in ("Base", "Frozen", "Infinite")
    ]
    body = {"deck": True, "seasons": [{"name": "Infinite", "items": items}]}

    def deck() -> Image.Image:
        return render(api, "/sprites", body, "JPEG")

    original = deck()
    assert_footer(original)
    # First and last card in a family occupy one line, including after a wrap.
    for start in range(0, len(items), 3):
        bounds: list[tuple[int, int, int, int]] = []
        for card in (items[start], items[start + 2]):
            label = card["variantLabel"]
            card["variantLabel"] = "Translated"
            diff = ImageChops.difference(original, deck()).getbbox()
            assert diff
            bounds.append(diff)
            card["variantLabel"] = label
        assert bounds[0][2] < bounds[1][0]
        assert abs(bounds[0][1] - bounds[1][1]) <= 16
    # A singleton filter falls back to the full localized card name.
    items[:] = items[2:3]
    single = deck()
    items[0]["variantLabel"] = "Translated"
    assert deck() == single
    items[0]["name"] = "Translated Nox"
    assert deck() != single


def test_deck_backgrounds_and_missing_label(api: httpx.Client) -> None:
    items: list[dict[str, object]] = [
        {"name": "Fin", "rarity": "mythic"},
        {"name": "Nox", "rarity": "legendary"},
        {"name": "Stitchup", "rarity": "rare"},
        {"name": "Chiri", "rarity": "epic"},
    ]
    body: dict[str, object] = {
        "deck": True,
        "seasons": [{"name": "Season", "items": items}],
    }

    def deck() -> Image.Image:
        return render(api, "/sprites", body, "JPEG")

    public = deck()
    # Sample the gold and orange backdrops above the centered artwork.
    mythic = public.getpixel((68, 170))
    legendary = public.getpixel((338, 170))
    assert isinstance(mythic, tuple) and isinstance(legendary, tuple)
    assert mythic[0] > mythic[1] > 170 and mythic[2] < 100
    assert mythic[1] > legendary[1] + 45
    body["missingLabel"] = "Fehlt"
    items[0]["rarityLabel"] = "Legacy label"
    assert deck().tobytes() == public.tobytes()

    body["playerName"] = "Player"
    items[2].update(count=1, mastered=True)
    items[3].update(count=2, mastered=False)
    localized = deck()
    # The two unowned cards share a subdued backdrop and a full slate strip.
    # Sample outside the name and lock so the check works across locales.
    for left in (44, 314):
        backdrop = localized.getpixel((left + 24, 252))
        assert isinstance(backdrop, tuple)
        assert backdrop[2] > backdrop[0] and max(backdrop) < 150
        for offset in (8, 248):
            assert localized.getpixel((left + offset, 518)) == pytest.approx(
                (44, 64, 99), abs=8
            )
    del body["missingLabel"]
    difference = ImageChops.difference(localized, deck())
    # Missing labels change under the first two names only.
    assert difference.crop((44, 490, 300, 538)).getbbox()
    assert difference.crop((314, 490, 570, 538)).getbbox()
    assert not difference.crop((584, 226, localized.width, 538)).getbbox()


def test_deck_counters_count_unique_variants(api: httpx.Client) -> None:
    card: dict[str, object] = {
        "name": "Stitchup",
        "count": 1,
        "xp": 0,
        "mastered": False,
    }
    body: dict[str, object] = {
        "deck": True,
        "playerName": "Player",
        "seasons": [{"name": "Season", "items": [card, {"name": "Nox"}]}],
    }

    def deck() -> Image.Image:
        return render(api, "/sprites", body, "JPEG")

    archived = deck()
    card["inRotation"] = False
    assert deck() == archived
    card["inRotation"] = True
    found = deck()
    header = (0, 0, found.width, 140)
    body["summonLabel"] = "Beschwören"
    translated = deck()
    assert ImageChops.difference(translated, found).crop(header).getbbox()
    assert translated.crop((0, 226, found.width, found.height)) == found.crop(
        (0, 226, found.width, found.height)
    )
    card["count"] = 255
    assert api.post("/sprites", json=body).status_code == 400
    card["count"] = 2
    available = deck()
    assert available == archived
    # Only the small dust icon changes on the cards.
    diff = ImageChops.difference(available, found)
    assert diff.crop((182, 226, 280, 320)).getbbox()
    assert not diff.crop((280, 226, found.width, found.height)).getbbox()
    assert not diff.crop((0, 320, found.width, found.height)).getbbox()
    card["equipped"] = True
    equipped = deck()
    card["count"] = 1
    assert deck() == equipped
    card["equipped"] = False
    del body["summonLabel"]
    card["mastered"] = True
    mastered = deck()
    change = ImageChops.difference(mastered, found)
    assert change.crop(header).getbbox()
    assert change.crop((0, 225, found.width, found.height)).getbbox()
    card["mastered"] = None
    unknown = deck().crop(header).tobytes()
    assert unknown not in (
        found.crop(header).tobytes(),
        mastered.crop(header).tobytes(),
    )
    card.clear()
    card.update(name="Stitchup", mastered=True)
    assert api.post("/sprites", json=body).status_code == 400


@pytest.mark.parametrize("mastered", [True, False])
def test_filtered_deck_keeps_season_counters(api: httpx.Client, mastered: bool) -> None:
    items: list[dict[str, object]] = [
        {"name": "Stitchup", "count": 2, "mastered": mastered},
        {"name": "Snowbud"},
    ]
    body: dict[str, object] = {
        "playerName": "Player",
        "deck": True,
        "seasons": [{"name": "Season", "items": items}],
    }
    original = render(api, "/sprites", body, "JPEG")
    header = (0, 0, original.width, 140)
    # One and two cards share the same canvas size and background gradient.
    totals = {
        "total": 2,
        "found": 1,
        "mastered": int(mastered),
        "unmastered": int(not mastered),
    }
    for card in items:
        body["seasons"] = [{"name": "Season", "items": [card]}]
        body["deckTotals"] = totals
        filtered = render(api, "/sprites", body, "JPEG")
        assert filtered.crop(header).tobytes() == original.crop(header).tobytes()
        assert (
            filtered.crop((0, 226, original.width, 460)).tobytes()
            != original.crop((0, 226, original.width, 460)).tobytes()
        )
    # A missing card cannot belong to a fully owned season.
    body["deckTotals"] = {"total": 2, "found": 2, "mastered": 1, "unmastered": 1}
    assert api.post("/sprites", json=body).status_code == 400
    body["deckTotals"] = totals
    del body["playerName"]
    assert api.post("/sprites", json=body).status_code == 400
