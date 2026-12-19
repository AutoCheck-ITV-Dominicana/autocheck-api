// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

namespace AutoCheck.Api.Features.Vehiculos.Common;

public sealed record VehicleResponse(Guid Id, string Matricula, string Vin, int Anio, Guid ModeloId, Guid ColorId, long Version, DateTimeOffset? ArchivadoUtc,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    VehicleCatalogLabels? Catalogo = null);

public sealed record VehicleCatalogLabels(Guid? MarcaId, string? Marca, string Modelo, string Color, bool ModeloActivo, bool ColorActivo);
