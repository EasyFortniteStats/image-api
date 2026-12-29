# Image API integration tests

Run from the repository root with the .NET 11 SDK, uv and [TurboJPEG](../README.md#locker-images). Set `IMAGE_API_TEST_FONT` to an absolute path to a local TrueType font. CI uses DejaVu Sans. If the variable is unset, the suite uses `Assets/Fonts/Segoe.ttf` from your checkout.

```sh
dotnet build EasyFortniteStats-ImageApi.csproj --configuration Release
IMAGE_API_TEST_FONT=/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf \
  uv run --directory tests/integration --locked pytest
```

To test an existing build, set `IMAGE_API_DLL` to the absolute path of its `EasyFortniteStats-ImageApi.dll` and skip the build step.

Pytest starts the API and an artwork server on temporary loopback ports. It supplies a test API key and keeps maps, font links and cached downloads in a temporary directory. Tests inspect the rendered images using the same font for every style, so they do not verify production typography.
