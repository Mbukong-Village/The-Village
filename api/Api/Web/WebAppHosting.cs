namespace Api.Web;

/*
 * The API serves the built web app (DECISIONS.md 8), so the web app and the API are one site: one place
 * sets the security headers, the auth cookie is first-party, and production needs no CORS.
 *
 * - Files come from the web root (wwwroot; `dotnet publish` copies web/dist there).
 * - Vite's hashed files under /assets never change, so they're cached for a year; everything else,
 *   index.html above all, is revalidated on every load, so a new release shows at once.
 * - Any other GET or HEAD path (other methods get 405) without a file extension (a client route such as /communities/123) gets
 *   index.html. /api/... and /health never do: an unknown API path is a JSON 404, not the HTML page.
 * Without a web root (development with the Vite dev server, and most tests) this serves nothing extra.
 */
public static class WebAppHosting
{
    public static WebApplication UseWebApp(this WebApplication app)
    {
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = ctx =>
            {
                var headers = ctx.Context.Response.Headers;
                headers.CacheControl = ctx.Context.Request.Path.StartsWithSegments("/assets")
                    ? "public, max-age=31536000, immutable"
                    : "no-cache";
            },
        });
        return app;
    }

    public static WebApplication MapWebAppFallback(this WebApplication app)
    {
        // Unknown API paths: a problem+json 404 (more specific than the catch-all below, so it wins).
        app.MapFallback("/api/{**rest}", () => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "not_found"));
        // Client routes: the web app's index.html, never cached.
        app.MapFallbackToFile("{*path:nonfile}", "index.html", new StaticFileOptions
        {
            OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache",
        });
        return app;
    }
}
