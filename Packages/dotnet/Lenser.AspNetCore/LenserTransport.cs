using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using TylerSmart.Lenser.Protocol;

namespace TylerSmart.Lenser.AspNetCore;

public interface ILenserTransport
{
    Task SendBatchAsync(LenserBatchPayload batch, CancellationToken cancellationToken = default);
}

public sealed class HttpLenserTransport(
    IHttpClientFactory httpClientFactory,
    IOptions<LenserOptions> options
) : ILenserTransport
{
    public static readonly HttpRequestOptionsKey<bool> LenserInternalMarker = new(
        "Lenser.SdkInternalRequest"
    );

    public static readonly HttpRequestOptionsKey<bool> SuppressTraceParentMarker = new(
        "Lenser.SuppressTraceParent"
    );

    public async Task SendBatchAsync(
        LenserBatchPayload batch,
        CancellationToken cancellationToken = default
    )
    {
        var opts = options.Value;
        if (
            string.IsNullOrWhiteSpace(opts.Endpoint) || string.IsNullOrWhiteSpace(opts.IngestionKey)
        )
        {
            return;
        }

        var ingestUri = new Uri($"{opts.Endpoint.TrimEnd('/')}/api/ingest");
        var client = httpClientFactory.CreateClient("LenserSdkInternal");

        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using var _ = LenserSuppressionScope.Begin();
                using var request = new HttpRequestMessage(HttpMethod.Post, ingestUri)
                {
                    Content = JsonContent.Create(batch),
                };
                request.Options.Set(LenserInternalMarker, true);
                request.Headers.Add("X-Lenser-Key", opts.IngestionKey.Trim());

                using var response = await client.SendAsync(request, cancellationToken);
                if (response.IsSuccessStatusCode || (int)response.StatusCode < 500)
                {
                    return;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch
            {
                // Telemetry shipping failures must never impact host applications
            }

            if (attempt < 2)
            {
                try
                {
                    await Task.Delay(
                        TimeSpan.FromMilliseconds(150 * (attempt + 1)),
                        cancellationToken
                    );
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }
}
