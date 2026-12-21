// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using AutoCheck.Api.Features.Vehiculos.Common;

namespace AutoCheck.Api.Features.Vehiculos.ObtenerVehiculo;

public sealed class Data(AutoCheckDb db, AppActor actor) : IData
{
    public async Task<Snapshot?> Read(Query query, CancellationToken ct)
    {
        var vehicles = db.Vehicles.AsNoTracking().Where(x => x.Id == query.Id && x.ArchivedAt == null);
        var row = await VehicleCatalog.WithLabels(db, vehicles).SingleOrDefaultAsync(ct);
        if (row is null)
        {
            return null;
        }

        var canRead = await VehicleSupport.CanRead(db, actor, row.Vehicle, ct);
        return new(VehicleSupport.Response(row.Vehicle) with { Catalogo = row.Labels }, canRead);
    }
}
