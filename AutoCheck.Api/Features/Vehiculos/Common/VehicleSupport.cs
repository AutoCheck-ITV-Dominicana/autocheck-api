// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using AutoCheck.Api.Features.Vehiculos;
using AutoCheck.Api.Features.Vehiculos.Common;

namespace AutoCheck.Api.Features.Vehiculos.Common;

public static class VehicleSupport
{
    public static VehicleResponse Response(Vehicle v) => new(v.Id, v.Plate, v.Vin, v.Year, v.ModelId, v.ColorId, v.Version, v.ArchivedAt);
    public static async Task<bool> CanRead(AutoCheckDb db, AppActor actor, Vehicle v, CancellationToken ct) => v.OwnerId == actor.Id || await db.Appointments.AnyAsync(x => x.VehicleId == v.Id && ((actor.Role == Roles.Inspector && actor.CenterId == x.CenterId && x.InspectorId == actor.Id) || (actor.Role == Roles.Admin && (actor.CenterId == null || actor.CenterId == x.CenterId))), ct);
    public static void Configure(RouteHandlerBuilder b) => b.Interactive().Validated<VehicleRequest>();
    public static async Task<bool> CatalogValid(AutoCheckDb db, VehicleRequest request, CancellationToken ct, Vehicle? current = null)
    {
        await VehicleCatalog.LockForSelection(db, ct);
        var currentModel = current?.ModelId;
        var currentColor = current?.ColorId;
        var modelValid = await db.Catalog.AnyAsync(model => model.Id == request.ModeloId && model.Type == "modelos" &&
            (model.Id == currentModel ||
                (model.Active && db.Catalog.Any(brand => brand.Id == model.ParentId && brand.Type == "marcas" && brand.Active))), ct);
        return modelValid && await db.Catalog.AnyAsync(color => color.Id == request.ColorId && color.Type == "colores" &&
            (color.Active || color.Id == currentColor), ct);
    }

    public static void Apply(Vehicle v, VehicleRequest r)
    {
        v.Plate = r.Matricula.Trim().ToUpperInvariant();
        v.Vin = r.Vin.Trim().ToUpperInvariant();
        v.Year = r.Anio;
        v.ModelId = r.ModeloId;
        v.ColorId = r.ColorId;
    }
}
