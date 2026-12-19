// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

namespace AutoCheck.Api.Features.Vehiculos.ConsultarCatalogo;

public sealed record Query(string Tipo, [Microsoft.AspNetCore.Mvc.FromQuery(Name = "padreId")] Guid? PadreId, int? Pagina, int? Tamano, string? Orden, string? Direccion, string? Q = null);
public sealed record CatalogResponse(Guid Id, string Nombre, Guid? PadreId);
