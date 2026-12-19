// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using AutoCheck.Api.Features.Vehiculos.Common;
using AutoCheck.Api.Features.Vehiculos.ConsultarCatalogo;

namespace AutoCheck.Api.Features.Vehiculos.CrearEntradaCatalogo;

public sealed record CatalogEntryInput(string Tipo, string Nombre, Guid? MarcaId);

public static class CrearEntradaCatalogoEndpoint
{
    public static void MapCrearEntradaCatalogo(this IEndpointRouteBuilder routes) =>
        routes.MapPost("/api/catalogos/entradas", Create).RequireAuthorization("SesionActiva").Interactive()
            .WithTags("Vehiculos").Document<CatalogResponse>("CrearEntradaCatalogo", "IU-03 / RS-03", 201);

    private static async Task<IResult> Create(CatalogEntryInput input, AutoCheckDb db, AppActor actor,
        HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        RequireGlobalAdmin(actor);
        var name = input.Nombre?.Trim().Normalize() ?? "";
        if (!VehicleCatalog.Contains(input.Tipo) || name.Length is < 1 or > 80 || !VehicleCatalog.ValidName(name) ||
            (input.Tipo == "modelos") != input.MarcaId.HasValue || input.MarcaId == Guid.Empty)
        {
            throw ApiContract.Invalid("Indica un nombre válido y selecciona la marca si estás registrando un modelo.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockAsync("user:" + actor.Id, ct);
        await db.LockAsync(VehicleCatalog.LockKey, ct);
        await actor.RevalidateAuthority(db, clock, ct);
        RequireGlobalAdmin(actor);
        if (input.MarcaId is { } brandId &&
            !await db.Catalog.AnyAsync(x => x.Id == brandId && x.Type == "marcas" && x.Active, ct))
        {
            throw ApiContract.Invalid("La marca seleccionada ya no está disponible.");
        }

        var id = Guid.NewGuid();
        var key = VehicleCatalog.Normalize(name);
        var now = clock.GetUtcNow();
        var created = await db.Database.SqlQuery<bool>(
            $"SELECT autocheck.create_vehicle_catalog_entry({id}, {input.Tipo}, {name}, {key}, {input.MarcaId}, {now}) AS \"Value\"").SingleAsync(ct);
        if (!created)
        {
            throw ApiContract.Conflict("REGISTRO_DUPLICADO", "Ya existe una opción con ese nombre en el catálogo.");
        }

        var response = new CatalogResponse(id, name, input.MarcaId);
        db.Audit.Add(new AuditEvent
        {
            ActorId = actor.Id, At = now, Operation = "CREAR_ENTRADA_CATALOGO", Entity = id.ToString(),
            Outcome = "CONFIRMADO", Correlation = http.TraceIdentifier,
            After = ApiReply.Serialize(new { input.Tipo, response.Nombre, response.PadreId })
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return TypedResults.Json(response, statusCode: StatusCodes.Status201Created);
    }

    private static void RequireGlobalAdmin(AppActor actor)
    {
        actor.RequireRole(Roles.Admin);
        if (actor.CenterId is not null)
        {
            AppActor.Deny();
        }
    }
}
