// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using AutoCheck.Api.Features.Vehiculos.Common;

namespace AutoCheck.Api.Features.Vehiculos.ConsultarCatalogo;

public sealed class Data(AutoCheckDb db) : IData
{
    public async Task<PageResponse<CatalogResponse>> Read(Query query, PageSettings settings, CancellationToken ct)
    {
        var q = db.Catalog.AsNoTracking().Where(x => x.Type == query.Tipo && (query.PadreId == null || x.ParentId == query.PadreId));
        if (VehicleCatalog.Contains(query.Tipo))
        {
            q = q.Where(x => x.Active && (x.Type != "modelos" ||
                db.Catalog.Any(brand => brand.Id == x.ParentId && brand.Type == "marcas" && brand.Active)));
        }
        if (query.Q is { } input && VehicleCatalog.Normalize(input) is { Length: > 0 } term)
        {
            q = q.Where(x => x.SearchName != null && x.SearchName.Contains(term));
        }
        var ordered = Order(q, settings);
        var items = await ordered.Skip((settings.Page - 1) * settings.Size).Take(settings.Size).Select(x => new CatalogResponse(x.Id, x.Name, x.ParentId)).ToArrayAsync(ct);
        return new(items.ToImmutableArray(), settings.Page, null);
    }
    private static IOrderedQueryable<CatalogItem> Order(IQueryable<CatalogItem> query, PageSettings settings)
    {
        if (settings.Order == "frecuencia")
        {
            var knownFirst = query.OrderBy(x => x.FleetCount == null);
            var ranked = settings.Descending ? knownFirst.ThenByDescending(x => x.FleetCount) : knownFirst.ThenBy(x => x.FleetCount);
            return ranked.ThenBy(x => x.Name).ThenBy(x => x.Id);
        }

        return settings.Descending
            ? query.OrderByDescending(x => x.Name).ThenByDescending(x => x.Id)
            : query.OrderBy(x => x.Name).ThenBy(x => x.Id);
    }
}
