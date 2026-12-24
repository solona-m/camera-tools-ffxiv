using System.Collections.Generic;
using System.Globalization;

namespace CameraToolsXIV.Igcs;

/// <summary>
/// The Parallax DoF settings that work in FFXIV, and what the plugin says when a stack is
/// using the wrong aperture.
/// </summary>
/// <remarks>
/// The first three rows are also set for the user, as the add-on's starting values, by
/// <see cref="ParallaxDofDefaults"/>. The rest can only be recommended: Parallax DoF saves
/// its settings nowhere, neither in ReShade.ini nor in the preset.
/// <para>
/// Mirrors the table under "Suggested Parallax DoF settings" in the README; change both
/// together. Kept free of Dalamud so the harness can check the values and wording.
/// </para>
/// </remarks>
internal static class ParallaxDofGuidance
{
    /// <summary>The Blur Radius written to the add-on, in FFXIV world units.</summary>
    public const float BlurRadius = 0.003f;

    /// <summary>The Rangefinder Focus written to the add-on. Logarithmic; see the README.</summary>
    public const float RangefinderFocus = 15f;

    /// <summary>The Accumulation Interval and Delay written to the add-on, in frames.</summary>
    /// <remarks>
    /// The factory value is 1, which captures each sample before the game has drawn the
    /// camera move it belongs to, and so blurs the whole picture whatever the focus.
    /// </remarks>
    public const int AccumulationFrames = 4;

    /// <summary><see cref="BlurRadius"/>, as the user would type it.</summary>
    public const string RecommendedBlurRadius = "0.003";

    /// <summary>The row label of the setting the aperture warning is about.</summary>
    public const string BlurRadiusSetting = "Blur Radius";

    public static IReadOnlyList<(string Setting, string Value)> Recommended { get; } =
    [
        ("Accumulation Interval / Delay", "4 frames each"),
        ("Rangefinder Focus", "15 (adjust per shot)"),
        (BlurRadiusSetting, RecommendedBlurRadius),
        ("Bokeh Intensity / Gamma / Colour", "0.550 / 0.580 / 0.370"),
        ("Aperture", "Circular, aspect 1.000"),
        ("Sample Count", "1024 (about four minutes)"),
    ];

    /// <summary>What to do with the table, given whether the starting values were set.</summary>
    public static string DefaultsNote(bool set)
        => set
            ? "Accumulation Interval / Delay, Rangefinder Focus and Blur Radius start at 4, 15 and " +
              "0.003 without you typing them, and anything you change is kept. The rest you type " +
              "into Parallax DoF's own window."
            : "Type these into Parallax DoF's own window.";

    public static string WarningHeading(bool fromEndedSession)
        => fromEndedSession
            ? "Last stack's Blur Radius was far too large for FFXIV"
            : "Blur Radius is far too large for FFXIV";

    // Invariant throughout: the user types this number into Parallax DoF, and "0,003" on
    // a German locale is not what its slider takes.
    public static string WarningBody(float step)
        => string.Format(
            CultureInfo.InvariantCulture,
            "The add-on moved the camera {0:F2} world units (about {1:F0} cm) in one step. " +
            "FFXIV's unit is about a metre, so that aperture sees behind your subject and " +
            "blurs it along with the background. Set Blur Radius to {2} in Parallax DoF's " +
            "own window. The other values are " +
            "under \"Recommended Parallax DoF settings\" below. Using IgcsConnector and " +
            "meant to move this far? Ignore this.",
            step,
            step * 100f,
            RecommendedBlurRadius);

    public static string ChatMessage(float step)
        => string.Format(
            CultureInfo.InvariantCulture,
            "[Camera Tools] Parallax DoF is moving the camera {0:F2} world units per step, which " +
            "blurs your subject too. Set its Blur Radius to {1}; /camtools has the rest of the " +
            "settings. (IgcsConnector users moving this far on purpose can ignore this.)",
            step,
            RecommendedBlurRadius);
}
