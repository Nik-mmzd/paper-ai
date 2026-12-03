using Microsoft.AspNetCore.Http;

namespace PaperAi.Web.Platform;

/// <summary>
/// Keeps other web sites away from the interface. The server listens on this computer only and the host filter accepts
/// only local names (against DNS rebinding); this middleware also refuses requests that a page of another origin
/// makes, including the WebSocket of the interface. Embedding the interface page into other pages is already forbidden
/// by ASP.NET (antiforgery's <c>X-Frame-Options</c>) and Blazor (<c>frame-ancestors 'self'</c>).
/// </summary>
internal sealed class LocalPageGuard(RequestDelegate next)
{
    /// <summary>Host names the server answers to.</summary>
    public static readonly string[] AllowedHosts = ["localhost", "127.0.0.1", "[::1]"];

    /// <summary>Handles a request.</summary>
    public Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        var origin = request.Headers.Origin;
        if (origin.Count > 0 && !IsSameOrigin(origin.ToString(), request))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }

        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        // Sources opened from an issue need not learn the local address.
        headers["Referrer-Policy"] = "no-referrer";
        return next(context);
    }

    /// <summary>Whether the <c>Origin</c> header names the address the request came to.</summary>
    internal static bool IsSameOrigin(string origin, HttpRequest request) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri)
        && string.Equals(uri.Scheme, request.Scheme, StringComparison.OrdinalIgnoreCase)
        && string.Equals(uri.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase);
}
