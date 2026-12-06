using System.IO.Compression;
using Microsoft.AspNetCore.ResponseCompression;

namespace GrifballWebApp.Server.Profile;

/// <summary>
/// Compresses a rendered Spartan's 3D model (a GLB, ~14.5 MB) on its way out: its mesh and animation data shrink by about
/// a third, its JPEG textures not at all. Nothing else is compressed here (the other responses keep what they had).
/// </summary>
public static class SpartanModelCompression
{
    public const string ModelType = "model/gltf-binary";

    public static IServiceCollection AddSpartanModelCompression(this IServiceCollection services)
    {
        services.AddResponseCompression(options =>
        {
            // A public file with nothing secret in it, so no BREACH-style guessing to fear over HTTPS
            options.EnableForHttps = true;
            options.MimeTypes = [ModelType];
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
        });
        // Compressed on every download (nothing keeps the result), so the fastest level: Brotli's takes ~0.1 s a model for
        // 10.3 MB of 14.5, where Optimal takes ~0.3 s for 9.7. A browser keeps the model for good (MyProfileController).
        services.Configure<BrotliCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);
        services.Configure<GzipCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);
        return services;
    }
}
