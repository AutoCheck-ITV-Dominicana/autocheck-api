// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using AutoCheck.Api.Features.Inspecciones.Common;
using AutoCheck.Api.Features.Vehiculos.Common;

namespace AutoCheck.Api.Features.Vehiculos.ConsultarCatalogo;

public interface IData
{
    Task<PageResponse<CatalogResponse>> Read(Query query, PageSettings settings, CancellationToken ct);
}
public sealed class Handler(IData data)
{
    public Task<PageResponse<CatalogResponse>> Execute(Query query, CancellationToken ct)
    {
        if (query.Tipo is not ("marcas" or "modelos" or "colores" or "categorias" or DefectCatalog.CategoryType or DefectCatalog.SubcategoryType))
        {
            throw ApiContract.Missing();
        }
        var vehicleCatalog = VehicleCatalog.Contains(query.Tipo);
        if (query.Q is { Length: > 80 } || (!vehicleCatalog && query.Q is not null))
        {
            throw ApiContract.Invalid("Búsqueda de catálogo inválida.");
        }
        string[] orders = vehicleCatalog && query.Tipo != "modelos" ? ["nombre", "frecuencia"] : ["nombre"];
        var settings = PageSettings.Create(query.Pagina, query.Tamano, query.Orden, query.Direccion, null, "nombre", query.Orden == "frecuencia", orders);
        return data.Read(query, settings, ct);
    }
}
