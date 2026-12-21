using Windows.System;

namespace Capta.Services;

/// <summary>Author links shown in the app.</summary>
public static class Links
{
    public static readonly Uri GitHub = new("https://github.com/stephenstirling");
    public static readonly Uri Website = new("https://github.com/stephenstirling/capta");
    public static readonly Uri PrivacyPolicy = new("https://github.com/stephenstirling/capta/blob/main/docs/privacy.md");
    public static readonly Uri BuyMeACoffee = new("https://buymeacoffee.com/stephenstirling");

    public static readonly Uri Releases = new("https://github.com/stephenstirling/capta/releases/latest");
    public static readonly Uri License = new("https://github.com/stephenstirling/capta/blob/main/LICENSE");

    public static Task OpenAsync(Uri uri) => Launcher.LaunchUriAsync(uri).AsTask();
}
