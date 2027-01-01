# EasyFortniteStats ImageAPI

This is the internal API written in C# to generate the images for the [EasyFortniteStats Discord Bot](https://easyfnstats.com).

## Usage

This api isn't intended to be used in any other Discord related projects. Also commercial use is not allowed. This project can be used in following cases:

- Private non-commercial use
- Public non-commercial projects (with credit)
- Educational use
- Open source projects (with credit)

## Image branding

Stats, shop, locker and Sprite images share a vertical blue gradient, rounded cards,
gold accents (`#FFE64C`) and a centered footer with the bot logo and `EasyFnStats.com`.
Stats and shop requests can supply a custom background in place of the gradient.
PNG frames have transparent corners. Shop and locker JPEGs keep the gradient to the edges.

## Locker images

Regular `POST /locker` pages of up to 500 items and Discord previews stay strictly
below 20,000,000 bytes per JPEG. Pages of up to 200 items start at quality 100.
Larger pages sample the artwork starting at quality 98 through 400 items and
97 above that. The encoder checks the actual file size and searches for the
highest quality that fits. It reduces dimensions only if quality 90 is too large.
Previews start at quality 100 with a maximum side of 1,600 px.

Requests with `lossless=true`, `preview=true` or more than 500 items return a
full-resolution JPEG with a maximum side of 16,000 px. Portrait cards reserve
extra space for larger rarity and source labels. For large exports the encoder
samples one row of items spread across the locker to choose a single JPEG
quality that targets about 50 MB with full color resolution (4:4:4).
The target is flexible. The legacy `lossless` flag selects this export
mode and JPEG remains lossy. With `preview=true`, the response includes both
the original and the Discord preview as `multipart/mixed`.

The renderer works in 256-pixel-high strips, carrying unfinished cards into
the next strip. JPEG restart markers let the strips form one image. The
preview is reduced from the same pixels as each strip becomes available.
The API needs writable temporary storage for the compressed original while
it renders and sends the response. The file is deleted when its stream closes.

Each API instance renders one full locker export or one shop grid above
16 million pixels at a time. Regular locker pages use a separate slot.
Smaller shop grids can render alongside either.

Full exports require TurboJPEG for single-pass encoding. The Docker image
includes it. For local development, install `libturbojpeg0-dev` on Ubuntu
or `jpeg-turbo` via Homebrew on macOS. If the Homebrew library is outside
the dynamic loader's search path, set
`DYLD_FALLBACK_LIBRARY_PATH="$(brew --prefix jpeg-turbo)/lib:/usr/local/lib:/usr/lib"`
when launching the API.

## Ownership markers

Personalized shop and Sprite cards use a mint frame and a check mark for owned
items. Mastered Sprites use a gold frame and a crown.
Both `POST /shop` and `POST /shop/layout` accept `ownedOfferIds` and an
optional translated `ownedLabel`. The strip replaces prices, promotions and
timers only for matching offers. Shared artwork stays free of personal data.

## Sprite decks and collections

`POST /sprites` renders a JPEG under 10 MB with up to 512 cards.

For the timeline, set `deck` and `calendar` to true. Send up to 32 chronological
groups in `seasons`. Groups with the same ISO `date` share a day on the timeline.
Use `name` for the event label and `points` for the UTC time. Departures have
`inRotation: true`. Arrivals use `upcoming: true` and `inRotation: false`.
A grouped card has an `additional` count and can carry `groupFound` and
`groupMastered` for the visible family. Use `deckTotals` for all known variants
before applying ownership filters. Unrevealed cards are excluded from totals.

The calendar uses the shop's timer asset, Fortnite's `T_UI_SpriteCalendar_DateIcon`
and the `T_UI_IconLibrary_questionmark_128` texture referenced by
`MI_UI_SpriteCalendar_Card` for `unrevealed: true`.

For a collection, pass `playerName`, optional `userName` and one to eight
nonempty `seasons`. Only include found variants. The numeric `count` field
represents collection state. Use 1 for discovered (Summon) and 2 for in the
stash (Available). Set `inRotation` on each card only when the variant is
currently active. The Sprite Dust bottle appears for discovered, unequipped
variants with `inRotation: true`. Missing or false hides the marker.
Both states count as found, independently of mastery and rotation.
Each season has a `name`, optional formatted `points` label and `items`.
The bot sends the localized name, rarity and base64 WebP bytes from its
stored catalog. The renderer makes no external requests. Missing artwork
gets a placeholder, and an absent XP value remains distinct from zero.

```json
{
  "playerName": "Player",
  "seasons": [{
    "name": "Chapter 8 Season 1",
    "points": "1,200 extraction points",
    "items": [{
      "name": "Nox", "rarity": "legendary", "image": null,
      "count": 1, "mastered": true, "xp": 0, "stamps": 3, "starter": true, "equipped": false
    }]
  }]
}
```

For a deck, set `deck` to `true` and pass one complete season in dex order.
Omit player details and progress for public decks. With a `playerName`, each
`count` of 1 or 2 adds one found variant, and `mastered: true` adds one
mastered variant. A missing mastery flag on an owned card produces a
lower bound or a dash. Omit `count` or send zero for unowned variants.

For an owned card with known `mastered` and `xp`, set `levelProgress` to show
the current level and XP together in the status strip. For example, at 750 XP
the bot sends `{"level":2,"earned":350,"required":600}`. Mastery persists
after an XP reset. A mastered card can show level 1 with 0/400 XP and a crown.
At the cap, send `{"level":5}` with `mastered: true`. The strip shows the
total `xp` without a next-level target. Omit `levelProgress` when progress is
unknown. This works in decks and collections.

For filtered personalized decks, send only the matching cards and include
the full season's `deckTotals`, for example
`{"total":42,"found":7,"mastered":1,"unmastered":6}`. The two mastery
counts cover owned variants with known progress. The difference between
`found` and their sum represents unknown mastery. The bot handles empty
results in Discord without requesting an image.

Set `locale` to format XP totals. The stamp flags are 1 for First Edition and 2 for Victory Royale.
The optional top-level labels `title`, `foundLabel`, `masteredLabel`, `ownedLabel`,
`summonLabel`, `missingLabel`, `levelLabel`, `starter`, `equipped`, `firstEdition` and `victoryRoyale` default to English.
The card's `rarity` sets its background and accent. Personalized decks mute
the backgrounds of unowned Sprites and show a padlock on a slate Missing strip.
Public decks keep the full artwork and show names only. The mastery crown is
the bundled `T_UI_SpriteExtraction_Crown_Icon` texture referenced by
`/SpriteExtractionCoreUI/Art/Materials/MI_UI_SpriteExtraction_MasteredCrown_Icon`.

## Classic stats images

`POST /stats` returns the Classic PNG. Choose `type=Normal` (the default,
1505 × 964) for Battle Pass level, playtime and Teams, or `type=Competitive`
(1505 × 792) for the combined Battle Royale rank, earnings, Epic PR and Fortnite Tracker PR.
Both modes include the bot logo and EasyFnStats.com below the stats.

The fractional part of `battlePassLevel` sets the progress bar fill. The bar
uses a fixed gradient from `#FFE64C` to `#FFA735`. Older requests can still
include `battlePassLevelBarColors`, but the renderer ignores it.

Send precomputed totals for the selected `inputTypes`. Use `["global"]` or a
unique combination of `keyboardmouse`, `gamepad` and `touch`. Set `timeWindow`
to `lifetime` or `season`, with a `seasonLabel` such as `Ch. 6 Season 4` for
the latter. The renderer measures the player name and moves a verified
Discord handle onto a second line when needed.

Pass one `competitive.rank`, or null for an unranked player. Send
`competitive.earnings`, `competitive.epicPowerRanking` (Epic rating) and
`competitive.trackerPowerRanking` (Tracker points) as formatted strings.
Each PR has its own row and badge. Omit an unavailable value or pass null
to display a dash. Send `"0"` for a known zero. The previous bot's `inputType`
and duplicated `rankedStatsEntries` remain supported during rollout.
The legacy `competitive.powerRanking` supplies Tracker points when
`trackerPowerRanking` is absent or null.

`backgroundImagePath` is relative to `data/images`. Artwork is center-cropped
to fill the canvas. The renderer blurs the artwork once at quarter resolution
and draws it only inside the rounded panels. The header, text, icons and
gaps stay sharp. Missing or undecodable artwork falls back to blue.
The decoder tries to downsample large images and uses the same fallback
if the result would exceed 16,777,216 pixels.

For the intended typography, provide `Fortnite-86BoldItalic.otf`, `Fortnite-75Medium.otf`
and `Fortnite-74Regular.otf` in `Assets/Fonts`. Without these files the stats
renderer uses system fonts. The Dockerfile installs fontconfig and fallback
fonts for multilingual names.

With the API running locally, run `uv run --no-project tests/test_stats.py`.
Set `STATS_PORT` (default 5284) and `API_KEY` as needed.
Set `STATS_BACKGROUND` to an existing path under `data/images` to test custom artwork.

## Drop maps

`POST /utils/drop` takes a `locale`, integer Fortnite world coordinates `x` and
`y`, and an optional `locationName`. For example, send
`{"locale":"en","x":20981,"y":43212,"locationName":"Pitcher's Pit"}`.
Omit the name to render the marker and footer without a title.

Store the blank Fortnite-API terrain PNG at `data/images/map/{locale}.png`.
The response is a 1440 × 960 JPEG. The full island occupies the square on the
left. A 3× close-up on the right shows the landing area in the same Discord
gallery item. Near the map edges, the crop stops at the boundary and the gold
ring stays on the selected location. Recheck the Barrier Bay world size and
center offsets in `Utils/DropRenderer.cs` when the island changes.

## Progress bars

`POST /utils/progressBar` takes a fractional `progress` from 0 to 1 and
requires `gradientColors` with exactly two hex colors, start then end.
A missing or invalid gradient returns HTTP 400, even at zero progress.

- Battle Royale cyan — `{"progress": 0.252, "gradientColors": ["#2CB2FF", "#6BF9FF"]}`
- Battle Pass gold — `{"progress": 0.252, "gradientColors": ["#FFE64C", "#FFA735"]}`

The response is a transparent 1132 × 18 PNG for display at 566 × 9 px.
Display localized percentages and XP totals above the image in the client.
The API ignores legacy `text` and `barText` fields.

## Releases

Develop on `main` and target it with feature PRs. Version the Image API
independently of the bot. Use patch versions for fixes, minor versions for
backward-compatible additions and major versions for breaking API changes.

The legacy bot uses Image API 1.x. Pin its deployment to the digest of
`1.0.0` before rolling out breaking changes. Test the new bot against a
separately pinned `2.0.0-beta.1` once the breaking changes are ready.

Push one tag at a time on a tested commit. Pull requests, branch pushes to
`main` and `maintenance/*.x`, and manual runs only validate the image.

| Git tag in publication order | Docker tags besides the commit SHA | GitHub release |
| --- | --- | --- |
| `v1.0.0` | `1.0.0`, `1.0`, `1`, `stable`, `latest` | Latest |
| `v2.0.0-beta.1` | `2.0.0-beta.1`, `beta` | Prerelease |
| `v2.0.0` | `2.0.0`, `2.0`, `2`, `stable`, `latest` | Latest |
| `v1.0.1` | `1.0.1`, `1.0`, `1` | Maintenance |

Each alias follows the highest matching Git tag. A newer minor release keeps
its major alias when an older minor receives a patch. Retry failed releases
before publishing further tags. Use only `vMAJOR.MINOR.PATCH` or
`vMAJOR.MINOR.PATCH-beta.N`. For example, after testing a commit on main,

```sh
git fetch origin --tags
git tag -a v2.0.0-beta.1 origin/main -m "Image API 2.0.0 beta 1"
git push origin v2.0.0-beta.1
```

Create a maintenance branch only when an older line needs a fix. For the
first 1.x backport, branch from `v1.0.0` with
`git switch -c maintenance/1.x v1.0.0`. Apply and test the fix there,
then tag the tested commit as `v1.0.1`.

The workflow publishes `ghcr.io/easyfortnitestats/image-api` for
`linux/amd64`, including a `sha-<short SHA>` tag. Use the digest from the
Actions summary in each deployment. The old `beta` and `stable` branches
publish to Docker Hub. Avoid pushing to them and retire their credentials
once all consumers have migrated.
