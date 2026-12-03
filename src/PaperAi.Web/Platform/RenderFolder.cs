using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;

namespace PaperAi.Web.Platform;

/// <summary>
/// Serves rendered issues (the render folder with template assets) to the preview frame and to a tab of their own,
/// from the same origin as the interface, so that the browser can print the frame.
/// </summary>
internal static class RenderFolder
{
    /// <summary>Request path of the render folder.</summary>
    public const string RequestPath = "/render";

    /// <summary>Address of the render folder relative to the interface page (its base is the site root).</summary>
    public const string BaseUrl = "render/";

    /// <summary>Makes links of a page open in a new tab: in the preview frame a news site would refuse to load.</summary>
    internal const string LinkTarget = "<base target=\"_blank\">";

    /// <summary>Serves <paramref name="renderDirectory"/> under <see cref="RequestPath"/>.</summary>
    public static IApplicationBuilder UseRenderFolder(this IApplicationBuilder app, string renderDirectory)
    {
        Directory.CreateDirectory(renderDirectory);
        var files = new PhysicalFileProvider(Path.GetFullPath(renderDirectory));
        app.Map(RequestPath, branch =>
        {
            branch.Use(async (context, next) =>
            {
                // The provider refuses paths outside the folder and hidden files.
                var file = context.Request.Path.HasValue ? files.GetFileInfo(context.Request.Path.Value) : null;
                if ((HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
                    && file is { Exists: true, IsDirectory: false, PhysicalPath: { } path }
                    && (path.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".htm", StringComparison.OrdinalIgnoreCase)))
                {
                    var page = WithLinkTarget(await File.ReadAllBytesAsync(path, context.RequestAborted));
                    context.Response.ContentType = "text/html";
                    context.Response.ContentLength = page.Length;
                    context.Response.Headers.CacheControl = "no-cache";
                    if (HttpMethods.IsGet(context.Request.Method))
                        await context.Response.Body.WriteAsync(page, context.RequestAborted);
                    return;
                }

                await next(context);
            });
            branch.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = files,
                OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache",
            });
        });
        return app;
    }

    /// <summary>
    /// Adds <see cref="LinkTarget"/> before <c>&lt;/head&gt;</c>. Works on bytes, so the page keeps its encoding; a
    /// page without a head is returned as it is.
    /// </summary>
    internal static byte[] WithLinkTarget(byte[] page)
    {
        // Latin-1 maps every byte to one character, so character positions are byte positions.
        var end = Encoding.Latin1.GetString(page).IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        if (end < 0)
            return page;
        var insert = Encoding.ASCII.GetBytes(LinkTarget);
        var result = new byte[page.Length + insert.Length];
        page.AsSpan(0, end).CopyTo(result);
        insert.CopyTo(result.AsSpan(end));
        page.AsSpan(end).CopyTo(result.AsSpan(end + insert.Length));
        return result;
    }
}
