using Syncfusion.DocIO.DLS;

namespace SIMS.Infrastructure.Services;

/// <summary>
/// The API container (Linux) has no Microsoft core fonts. Without a mapping, DocIO falls back to
/// whatever it finds, so a document styled in Arial comes out partly serif. The Dockerfile installs
/// the metric-compatible Liberation fonts; this maps the common Office font names onto them.
/// The event only fires for fonts that are not installed, so machines that have Arial are unaffected.
/// </summary>
internal static class DocIoFontSubstitution
{
    private static readonly Dictionary<string, string> Substitutes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Arial"] = "Liberation Sans",
        ["Helvetica"] = "Liberation Sans",
        ["Calibri"] = "Liberation Sans",
        ["Segoe UI"] = "Liberation Sans",
        ["Verdana"] = "Liberation Sans",
        ["Tahoma"] = "Liberation Sans",
        ["Times New Roman"] = "Liberation Serif",
        ["Times"] = "Liberation Serif",
        ["Cambria"] = "Liberation Serif",
        ["Georgia"] = "Liberation Serif",
        ["Courier New"] = "Liberation Mono",
        ["Courier"] = "Liberation Mono",
    };

    public static void Apply(WordDocument document)
        => document.FontSettings.SubstituteFont += (_, args) =>
        {
            if (Substitutes.TryGetValue(args.OriginalFontName.Trim(), out var alternate))
                args.AlternateFontName = alternate;
        };
}
