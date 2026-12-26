using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

internal static class ImageAssets
{
    public const string Logo = "Assets/Images/Logo.png";
    public const string Discord = "Assets/Images/DiscordLogo.png";
    public const string Verified = "Assets/Images/Stats/Verified.png";
    public const string DropMarker = "Assets/Images/Map/Markers/0.png";

    // Licensed faces are supplied at deployment. Keep fallback faces in the same
    // application-owned cache so all renderers use the same fonts and lifetime.
    public static ValueTask<SKTypeface> DisplayFont(this SharedAssets assets) =>
        assets.GetFont("Assets/Fonts/Fortnite-86BoldItalic.otf",
            static () => SKTypeface.FromFamilyName("Noto Sans", SKFontStyle.BoldItalic));

    public static ValueTask<SKTypeface> BoldFont(this SharedAssets assets) =>
        assets.GetFont("Assets/Fonts/Fortnite-76Bold.otf",
            static () => SKTypeface.FromFamilyName("Noto Sans", SKFontStyle.Bold));

    public static ValueTask<SKTypeface> MediumFont(this SharedAssets assets) =>
        assets.GetFont("Assets/Fonts/Fortnite-75Medium.otf",
            static () => SKTypeface.FromFamilyName("Noto Sans", SKFontStyle.Bold));

    public static ValueTask<SKTypeface> RegularFont(this SharedAssets assets) =>
        assets.GetFont("Assets/Fonts/Fortnite-74Regular.otf",
            static () => SKTypeface.FromFamilyName("Noto Sans"));
}
