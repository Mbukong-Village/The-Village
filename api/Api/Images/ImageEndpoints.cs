namespace Api.Images;

public static class ImageEndpoints
{
    // Serves Local-store pictures to signed links (LocalImageStore). No sign-in: the link is the permission,
    // like a blob SAS. Anything wrong with the token is the same 404.
    public static RouteGroupBuilder MapImageEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/image-files/{token}", (string token, IImageStore store, HttpContext http, TimeProvider clock) =>
        {
            if (store is not LocalImageStore local || token.Length > 1024) return Results.NotFound();
            var path = local.FileFor(token);
            if (path is null) return Results.NotFound();
            var left = (local.ExpiresAt(token) ?? clock.GetUtcNow()) - clock.GetUtcNow();
            http.Response.Headers.CacheControl = $"private, max-age={Math.Max(0, (int)left.TotalSeconds)}";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(path, "image/jpeg");
        }).AllowAnonymous().ExcludeFromDescription();
        return api;
    }
}
