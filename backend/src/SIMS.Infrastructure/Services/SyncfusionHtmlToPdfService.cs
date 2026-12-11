using SIMS.Application.Interfaces.Services;
using Syncfusion.HtmlConverter;
using Syncfusion.Drawing;
using Syncfusion.Pdf;
using Syncfusion.Pdf.Graphics;

namespace SIMS.Infrastructure.Services;

public class SyncfusionHtmlToPdfService : IHtmlToPdfService
{
    public Task<byte[]> ConvertAsync(string html, CancellationToken cancellationToken = default)
        => Task.FromResult(Convert(html, landscape: false));

    public Task<byte[]> ConvertLandscapeAsync(string html, CancellationToken cancellationToken = default)
        => Task.FromResult(Convert(html, landscape: true));

    private static byte[] Convert(string html, bool landscape)
    {
        var converter = new HtmlToPdfConverter(HtmlRenderingEngine.Blink);
        converter.ConverterSettings = new BlinkConverterSettings
        {
            PdfPageSize = PdfPageSize.Letter,
            Orientation = landscape ? PdfPageOrientation.Landscape : PdfPageOrientation.Portrait,
            Margin = new PdfMargins { All = 0 },
            EnableJavaScript = true,
            AdditionalDelay = 1500,
            MediaType = MediaType.Print,
            ViewPortSize = new Size(landscape ? 1056 : 816, 0),
        };

        using var document = converter.Convert(html, string.Empty);
        using var stream = new MemoryStream();
        document.Save(stream);

        return stream.ToArray();
    }
}
