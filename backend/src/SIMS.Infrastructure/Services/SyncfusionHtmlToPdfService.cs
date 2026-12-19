using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using SIMS.Application.Interfaces.Services;
using Syncfusion.HtmlConverter;
using Syncfusion.Drawing;
using Syncfusion.Pdf;
using Syncfusion.Pdf.Graphics;

namespace SIMS.Infrastructure.Services;

// Scoped: one Chromium process is started on first use and reused for every conversion in the
// request (a policy packet converts dozens of forms), then closed when the scope is disposed.
public class SyncfusionHtmlToPdfService : IHtmlToPdfService, IDisposable
{
    // Only pages with script need the extra wait for it to run; static forms render on load.
    private const int ScriptDelayMs = 1500;

    private readonly object _gate = new();
    private HtmlToPdfConverter? _converter;

    // Identical merged HTML renders to an identical PDF. Most packet forms are fixed wording, so after
    // the first packet they come from this process-wide cache without touching the browser at all.
    private const int MaxCachedDocuments = 300;
    private static readonly ConcurrentDictionary<string, byte[]> Cache = new();

    public Task<byte[]> ConvertAsync(string html, CancellationToken cancellationToken = default)
        => Task.FromResult(ConvertCached(html, landscape: false));

    public Task<byte[]> ConvertLandscapeAsync(string html, CancellationToken cancellationToken = default)
        => Task.FromResult(ConvertCached(html, landscape: true));

    private byte[] ConvertCached(string html, bool landscape)
    {
        var key = CacheKey(html, landscape);
        if (Cache.TryGetValue(key, out var cached))
            return cached;

        var pdf = Convert(html, landscape);
        // Simple bound: the cache only holds rendered output, so dropping it all is safe.
        if (Cache.Count >= MaxCachedDocuments)
            Cache.Clear();
        Cache[key] = pdf;
        return pdf;
    }

    internal static string CacheKey(string html, bool landscape)
        => (landscape ? "L:" : "P:") + System.Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(html)));

    private byte[] Convert(string html, bool landscape)
    {
        lock (_gate)
        {
            _converter ??= new HtmlToPdfConverter(HtmlRenderingEngine.Blink) { ReuseBrowserProcess = true };
            _converter.ConverterSettings = new BlinkConverterSettings
            {
                PdfPageSize = PdfPageSize.Letter,
                Orientation = landscape ? PdfPageOrientation.Landscape : PdfPageOrientation.Portrait,
                Margin = new PdfMargins { All = 0 },
                EnableJavaScript = true,
                AdditionalDelay = html.Contains("<script", StringComparison.OrdinalIgnoreCase) ? ScriptDelayMs : 0,
                MediaType = MediaType.Print,
                ViewPortSize = new Size(landscape ? 1056 : 816, 0),
            };

            try
            {
                using var document = _converter.Convert(html, string.Empty);
                using var stream = new MemoryStream();
                document.Save(stream);
                return stream.ToArray();
            }
            catch
            {
                // Don't reuse a browser process that may be in a bad state.
                CloseConverter();
                throw;
            }
        }
    }

    private void CloseConverter()
    {
        try { _converter?.Close(); }
        catch { /* the process may already be gone */ }
        _converter = null;
    }

    public void Dispose()
    {
        lock (_gate)
            CloseConverter();
        GC.SuppressFinalize(this);
    }
}
