using System.Text.RegularExpressions;

namespace MillPulse.Api.Web;

/// <summary>
/// Serves the built Angular app from wwwroot, so the page, the API and the hub share one origin: the sign-in cookie
/// stays SameSite=Strict and nothing needs CORS. Development uses the Angular dev server instead; a published API
/// carries the build (see the PublishWebApp target in the project file).
/// </summary>
public static partial class WebApp
{
    /// <summary>
    /// The page loads scripts, styles, images and connections from its own origin only, and no other site may frame
    /// it. Angular adds component styles as style elements while it runs, so styles may be inline; scripts may not.
    /// </summary>
    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; " +
        "connect-src 'self'; font-src 'self'; worker-src 'self'; manifest-src 'self'; object-src 'none'; " +
        "base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    private const string Forever = "public, max-age=31536000, immutable";
    private const string CheckEachTime = "no-cache";

    /// <summary>Headers for every response: no content-type guessing, no framing, no referrer to other sites.</summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) => app.Use((context, next) =>
    {
        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "same-origin";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        return next(context);
    });

    /// <summary>Serves the app's files if there is a build in wwwroot. Returns whether there is.</summary>
    public static bool UseWebApp(this WebApplication app)
    {
        if (!app.Environment.WebRootFileProvider.GetFileInfo("index.html").Exists)
        {
            return false;
        }

        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = context =>
            {
                var headers = context.Context.Response.Headers;
                // Bundles carry a hash of their content in their names, so a name never changes meaning. Everything
                // else (index.html, the service worker and its manifest, icons) is checked again on each visit.
                headers.CacheControl = Fingerprinted().IsMatch(context.File.Name) ? Forever : CheckEachTime;
                headers.ContentSecurityPolicy = ContentSecurityPolicy;
            },
        });
        return true;
    }

    /// <summary>
    /// App addresses (/operator, /reports, /maintenance...) get index.html and Angular's router takes over. Unknown
    /// addresses under /api and /hubs stay 404s.
    /// </summary>
    public static void MapWebAppFallback(this WebApplication app)
    {
        var index = app.Environment.WebRootFileProvider.GetFileInfo("index.html");
        app.MapFallback("{*path:nonfile}", IResult (HttpContext context) =>
            {
                var path = context.Request.Path;
                if (path.StartsWithSegments("/api") || path.StartsWithSegments("/hubs"))
                {
                    return TypedResults.NotFound();
                }

                context.Response.Headers.CacheControl = CheckEachTime;
                context.Response.Headers.ContentSecurityPolicy = ContentSecurityPolicy;
                return TypedResults.PhysicalFile(index.PhysicalPath!, "text/html; charset=utf-8");
            })
            .AllowAnonymous()
            .ExcludeFromDescription();
    }

    /// <summary>Angular's output names: main-ONH7UHNS.js, chunk-BHR_5ozj.js, styles-CDITTEKH.css.</summary>
    [GeneratedRegex(@"-[A-Za-z0-9_-]{8}\.(js|css)$")]
    private static partial Regex Fingerprinted();
}
