namespace SIMS.Application.Interfaces.Services;

public interface IHtmlToPdfService
{
    Task<byte[]> ConvertAsync(string html, CancellationToken cancellationToken = default);

    /// <summary>Letter landscape. Implementations without landscape support fall back to portrait.</summary>
    Task<byte[]> ConvertLandscapeAsync(string html, CancellationToken cancellationToken = default)
        => ConvertAsync(html, cancellationToken);
}
