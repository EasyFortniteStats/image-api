# Shop images

All endpoints accept the same localized entries. The caller supplies the displayed names, prices, banner text and date. The legacy `locale` query parameter can be omitted.

| POST route | Body | Result |
| --- | --- | --- |
| `/shop` | `title`, `date`, `sections`, optional `creatorCodeTitle` and `creatorCode` | Full shop with the date and optional creator badge |
| `/shop/layout` | `id`, `name`, `sections` | One named group with one or more rows. A matching row heading is suppressed. |

Use the same row objects in both requests. A row holds up to four tiles. Widths are 1, 2, 3 or 4. Two consecutive 0.5 entries stack vertically. An unpaired half tile uses a column before the next full tile. Empty or overflowing rows and shops over 256 rows return HTTP 400.

For `POST /shop/layout`, optionally pass `sectionBackgroundPath` relative to `data/images`. The caller matches `sectionID` in [Epic's shop feed](https://fortnitecontent-website-prod07.ol.epicgames.com/content/api/pages/fortnite-game/mp-item-shop) to the layout ID and saves `metadata.background.customTexture` on the shared volume. The renderer applies lighter shading to this artwork. A custom `backgroundImagePath` takes priority and keeps its usual contrast. If the selected file is missing or unreadable the layout uses the blue gradient. Full shops ignore `sectionBackgroundPath`.

Both routes size cards for a single Discord gallery image. The grid targets a 1.55:1 viewing area, slightly narrower than the [measured 566 × 350 desktop container](https://faizo.net/writing/measuring-discord-message-rendering/#media-gallery-layout-measured). Rows stay intact and read down each column. When fewer than half the columns would reach the bottom, the full shop favors wrapping onto one more row for a fuller bottom edge. Short layouts can use narrower columns, so the exact aspect ratio varies with the offers.

## Creator code and branding

For `POST /shop`, send both `creatorCodeTitle` (the localized label) and `creatorCode` to show the creator badge and `#AD` disclosure. The renderer fits the two lines independently and preserves the code's capitalization. Omit the code or send a blank value for the ad-free version. Both versions use the same card positions.

Full shops and layouts share a centered footer with the bot logo and `EasyFnStats.com`.

## Render examples

These two layout previews use the section textures assigned by Epic on December 26, 2026.

![DC Titans with the snowy scene behind the heading and offer cards](examples/dc-titans.jpg)

![The Sidekick Squad with the seasonal wrapping paper background](examples/sidekick-squad.jpg)

### Earlier examples

These two `POST /shop/layout` responses use the same two Winterfest rows. The personalized request adds a custom background and marks The Sleigh Team Bundle and AJ1 Mid 'Holidays' as owned.

| Public layout | Personalized layout |
| --- | --- |
| ![Winterfest with prices and a bundle discount](examples/winterfest.jpg) | ![Winterfest with mint outlines and two Owned labels](examples/winterfest-owned.jpg) |

The [full shop preview](examples/full-shop.jpg) shows all 397 offers from the December 24, 2026 snapshot. The [Game Time Glory detail](examples/game-time.jpg) and [previous v4 render](examples/game-time-v4.jpg) show the same six offers cropped from `POST /shop` responses.

## Image size and delivery

Send `Accept: image/jpeg` for mobile delivery. JPEG uses quality 89 and an opaque background. Existing callers without a format preference still receive PNG with transparent outer corners. Store the file using the extension that matches the response type.

Each response is smaller than 10,000,000 bytes. To limit working memory, the renderer initially fits JPEG within 70 megapixels and PNG within 12 megapixels. Small rows and layouts keep their original dimensions. If the encoded file exceeds the budget, the renderer draws the same cards and text at a smaller scale and checks again. No entries are dropped.

## Artwork placement

Send the unlocalized cosmetic type in `entries[].imageType` (for example `outfit`, `pickaxe`, `emote`, `wrap`, `shoe` or `sidekick`). Use `bundle` for groups, `car-bundle` for vehicle artwork and `track` for album covers. Missing types and `default` still work.

The renderer uses the original artwork canvas to keep related poses at the same scale. Single-tile portraits with a translucent background design stay inside the rounded card. Cutouts can extend into the row gap. Equipment and bundles keep a side margin so outer items remain visible. These rules apply to the primary display art. Fallback icons stay inside the card.

## Personalization

Add these optional fields at the top level of any request.

```json
{
  "ownedOfferIds": ["v2:/example-offer-id"],
  "ownedLabel": "Owned",
  "backgroundImagePath": "winter.png"
}
```

- Match `ownedOfferIds` to the exact `entries[].id` values (offer IDs). Mark a bundle only when the entire offer is owned. The caller resolves ownership. No account or locker data is needed.
- The checkmark and localized `ownedLabel` replace the price and promotion on owned cards. Omit the list or send an empty list for the public shop.
- `backgroundImagePath` is relative to `data/images`. The image is centered, cropped to cover and shaded behind the headings. Missing or unreadable files use the blue gradient.

## Caching

Each API process reuses rendered card artwork across both endpoints, output formats, locales, creator codes, backgrounds and ownership variants. A change to the artwork URLs, size, image type or colors rebuilds just the affected cards. The final image cache also accounts for the output format, localized content, background file modification time and size, and artwork versions. The caches have a ten-minute lifetime with separate limits of 256 MiB for cards and 96 MiB for final images. Responses with owned offers skip the final image cache. All responses tell HTTP caches not to store them.

Use `?forceNew=true` to re-fetch artwork and render again. Layout requests also accept `?isNewShop=true`. If primary artwork fails, the API tries the fallback URL. A degraded card and its output image are left uncached so the next request can recover.

## Local checks

With the image API running locally on port 5284, run `uv run --no-project tests/test_shop.py` from the repository root. Set `SHOP_PORT` to use another port and `API_KEY` if authentication is enabled. The tests use a temporary loopback artwork server and the bundled shop icons.
