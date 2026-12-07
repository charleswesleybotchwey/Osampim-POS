using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Organisation.Domain;

namespace Osampim.Modules.Organisation.Services;

public static class TaxMapping
{
    public static TaxComponentInfo ToInfo(this TaxComponent t) => new(t.Code, t.Name, t.Rate, t.Mode.ToString(), t.ApplyOrder, t.IncludedInPrice);
    public static IReadOnlyList<TaxComponentInfo> ToInfos(this IEnumerable<TaxComponent> components) => components.Where(c => c.IsActive).Select(ToInfo).ToList();
}
