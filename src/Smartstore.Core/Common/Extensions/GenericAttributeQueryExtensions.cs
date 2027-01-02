using Smartstore.Core.Common;
using Smartstore.Core.Identity;

namespace Smartstore;

public static class GenericAttributeQueryExtensions
{
    /// <summary>
    /// Excludes protected attributes from generic attribute management.
    /// </summary>
    public static IQueryable<GenericAttribute> ApplyProtectionFilter(this IQueryable<GenericAttribute> query)
    {
        var protectedKeys = SystemCustomerAttributeNames.ProtectedKeys;

        if (query.Provider is EnumerableQuery)
        {
            return query.Where(x => !x.KeyGroup.EqualsNoCase(nameof(Customer)) || !protectedKeys.Contains(x.Key, StringComparer.OrdinalIgnoreCase));
        }

        return query.Where(x => x.KeyGroup != nameof(Customer) || !protectedKeys.Contains(x.Key));
    }
}
