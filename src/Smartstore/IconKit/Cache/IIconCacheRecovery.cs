#nullable enable

using Smartstore.IconKit.Sources;

namespace Smartstore.IconKit.Cache;

/// <summary>
/// Identifies cache files that still match the current icon sources.
/// </summary>
public interface IIconCacheRecovery
{
    /// <summary>
    /// Checks existing filenames against the supplied catalog and returns the files that are still current.
    /// Does not create or delete files. The lifecycle uses the result to rebuild or validate its index.
    /// </summary>
    /// <param name="catalog">The current libraries, variants and kit definitions used to check file revisions.</param>
    /// <param name="files">Paths of existing files relative to the icon cache folder, including current and older revisions.</param>
    /// <param name="knownFiles">Optional entries from the previous index. The catalog determines which revisions are current.</param>
    IReadOnlyCollection<IconCacheArtifact> GetCurrentFiles(
        IconCatalog catalog,
        IReadOnlySet<string> files,
        IReadOnlyCollection<IconCacheArtifact>? knownFiles = null);
}
