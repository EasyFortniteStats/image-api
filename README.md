# EasyFortniteStats ImageAPI

This is the internal API written in C# to generate the images for the [EasyFortniteStats Discord Bot](https://easyfnstats.com).

## Usage

This api isn't intended to be used in any other Discord related projects. Also commercial use is not allowed. This project can be used in following cases:

- Private non-commercial use
- Public non-commercial projects (with credit)
- Educational use
- Open source projects (with credit)

## Image branding

Stats, shop and locker images share a vertical blue gradient, rounded cards,
gold accents (`#FFE64C`) and a centered footer with the bot logo and `EasyFnStats.com`.
Stats and shop requests can supply a custom background in place of the gradient.
PNG frames have transparent corners. Shop and locker JPEGs keep the gradient to the edges.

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
