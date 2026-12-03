using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace PaperAi.Web.Platform;

/// <summary>
/// Ends the connections of open interface pages when the program stops. The server waits for open requests before it
/// stops, and the WebSocket of a page stays open as long as the page, so Ctrl+C with an open tab would take the whole
/// shutdown timeout. Aborted, the page shows its reconnection dialog at once; its attempts to reconnect while the
/// server is still stopping are refused.
/// </summary>
internal sealed class InterfaceConnections
{
    /// <summary>Path of the interface hub (Blazor Server).</summary>
    public const string HubPath = "/_blazor";

    private readonly RequestDelegate _next;
    private readonly CancellationToken _stopping;
    private readonly ConcurrentDictionary<HttpContext, byte> _open = new();

    /// <summary>Creates the middleware and subscribes to the stop of the program.</summary>
    public InterfaceConnections(RequestDelegate next, IHostApplicationLifetime lifetime)
    {
        _next = next;
        _stopping = lifetime.ApplicationStopping;
        _stopping.Register(AbortAll);
    }

    /// <summary>Handles a request.</summary>
    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments(HubPath))
        {
            await _next(context);
            return;
        }

        if (_stopping.IsCancellationRequested)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        _open[context] = 0;
        try
        {
            // Stopping may have begun between the check and the registration.
            if (_stopping.IsCancellationRequested)
                context.Abort();
            else
                await _next(context);
        }
        finally
        {
            _open.TryRemove(context, out _);
        }
    }

    private void AbortAll()
    {
        foreach (var context in _open.Keys)
            context.Abort();
    }
}
