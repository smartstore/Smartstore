using Smartstore.IconKit.Sources;
using Smartstore.IconKit.Sprites;

namespace Smartstore.IconKit.Cache;

public sealed class IconCacheRecovery : IIconCacheRecovery
{
    private readonly IIconSpritePlanner _planner;

    public IconCacheRecovery(IIconSpritePlanner planner)
    {
        _planner = planner;
    }

    /// <inheritdoc />
    public IReadOnlyCollection<IconCacheArtifact> GetCurrentFiles(
        IconCatalog catalog,
        IReadOnlySet<string> files,
        IReadOnlyCollection<IconCacheArtifact> knownFiles = null)
    {
        var prefixes = files.Select(file => file[..(file.LastIndexOf('-') + 1)]).ToHashSet(StringComparer.Ordinal);
        var result = new List<IconCacheArtifact>();

        foreach (var kit in catalog.Kits.Values)
        {
            var prefix = $"kits/{kit.Name}-";
            if (!prefixes.Contains(prefix)) continue;

            // Use the same selection as the manifest, even when an older index lists other variants.
            var library = catalog.SelectLibrary(kit.DefaultLibrary);
            var variant = catalog.SelectVariant(library, null, kit);
            if (variant == null) continue;

            var index = _planner.GetIndex(catalog, library.Manifest.SystemName, variant.Manifest.Name);
            if (index.CanGenerate(kit.Name))
            {
                var file = prefix + index.Plans[kit.Name].Value.Revision + ".svg";
                if (files.Contains(file))
                {
                    result.Add(new("kit", kit.Name, library.Manifest.SystemName, variant.Manifest.Name, file));
                }
            }
        }

        foreach (var library in catalog.Libraries.Values.Distinct().Where(x => !x.IsProvider))
        {
            foreach (var variant in library.Variants.Values.Distinct())
            {
                var name = library.Manifest.SystemName;
                var style = variant.Manifest.Name;
                var prefix = $"browser/{name}-{style}-";
                if (!prefixes.Contains(prefix)) continue;

                var file = prefix + _planner.GetLibrarySprite(catalog, name, style).Revision + ".svg";
                if (files.Contains(file))
                {
                    result.Add(new("browser", null, name, style, file));
                }
            }
        }

        if (prefixes.Contains("kits/manifest-"))
        {
            var file = "kits/manifest-" + _planner.GetManifest(catalog).Revision + ".json";
            if (files.Contains(file))
            {
                result.Add(new("manifest", null, null, null, file));
            }
        }

        return result;
    }
}
