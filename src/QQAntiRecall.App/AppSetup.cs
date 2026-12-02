using Avalonia;
using TKCode.Arc;
using TKCode.Arc.Fonts;

namespace QQAntiRecall.App;

/// <summary>
/// Configures the shared Avalonia and TKCode.Arc services for runtime and headless hosts.
/// </summary>
public static class AppSetup
{
    /// <summary>
    /// Registers Arc fonts, Arc controls, and the blue system-following theme.
    /// </summary>
    /// <param name="builder">Avalonia application builder to configure.</param>
    /// <returns>The same builder for fluent composition.</returns>
    public static AppBuilder UseAntiRecallArc(this AppBuilder builder) =>
        builder
            .WithArcFonts()
            .UseArc(arc => arc
                .UseArcControls()
                .WithTheme(theme => theme
                    .Appearance(ArcAppearance.Light)
                    .Accent(ArcAccentPreset.Blue)));
}
