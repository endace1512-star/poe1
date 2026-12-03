using Microsoft.Extensions.FileProviders;

namespace Poe1.Infrastructure;

/// <summary>The web UI's files: bundled in the exe, with downloaded leveling data layered on top.</summary>
public sealed class WebFiles
{
    public IFileProvider Bundled { get; }
    /// <summary>Downloaded files, mirroring the web root (leveling-data/…, layouts/…). Served before the bundled copy.</summary>
    public string OverrideDir { get; }
    public IFileProvider Served { get; }

    public WebFiles(IFileProvider bundled, AppPaths paths)
    {
        Bundled = bundled;
        OverrideDir = Path.Combine(paths.DataDir, "web-override");
        Directory.CreateDirectory(OverrideDir);
        Served = new CompositeFileProvider(new PhysicalFileProvider(OverrideDir), bundled);
    }
}
