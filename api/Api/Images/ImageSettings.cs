namespace Api.Images;

// "Images" in appsettings. Store picks where pictures live: Local (a folder, development), Azure (Blob
// Storage, production) or Fake (in memory, tests). Azure signs in with the app's managed identity
// (BlobServiceUri) or, for Azurite and local trials only, a connection string from an environment
// variable (Images__ConnectionString); never a key in appsettings.
public class ImageSettings
{
    public string Store { get; set; } = "Local";
    public long MaxBytes { get; set; } = 10 * 1024 * 1024;
    /** Pictures bigger than this (width × height) are refused before they're decoded. */
    public long MaxPixels { get; set; } = 40_000_000;
    public int MaxSide { get; set; } = 2048;
    public int ThumbnailSide { get; set; } = 400;
    public int JpegQuality { get; set; } = 85;
    /** How long a link to show a picture lasts. */
    public int LinkMinutes { get; set; } = 15;

    // Local
    public string? LocalPath { get; set; }
    /** Where the API is reached from the browser, for Local links (e.g. http://localhost:5190); empty = this site. */
    public string PublicBaseUrl { get; set; } = "";

    // Azure
    public string? BlobServiceUri { get; set; }
    public string Container { get; set; } = "images";
    public string? ConnectionString { get; set; }
}
