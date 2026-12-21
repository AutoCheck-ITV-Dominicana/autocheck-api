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
        HttpContext http, TimeProvider clock, IValidator<CatalogEntryInput> validator, CancellationToken ct)
    {
        RequireGlobalAdmin(actor);
        var validation = await validator.ValidateAsync(input, ct);
        if (!validation.IsValid)
        {
            throw ApiContract.Invalid(validation.Errors[0].ErrorMessage);
        }

        var name = input.Nombre.Trim().Normalize();
        var key = VehicleCatalog.Normalize(name);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockAsync("user:" + actor.Id, ct);
        await db.LockAsync(VehicleCatalog.LockKey, ct);
        await actor.RevalidateAuthority(db, clock, ct);
        RequireGlobalAdmin(actor);
        var id = Guid.NewGuid();
        var now = clock.GetUtcNow();
        var result = await db.Database.SqlQuery<string>(
            $"SELECT autocheck.create_vehicle_catalog_entry({id}, {input.Tipo}, {name}, {key}, {input.MarcaId}, {now}, {actor.Id}, {actor.SessionId}, {http.TraceIdentifier}, {http.Connection.RemoteIpAddress}) AS \"Value\"").SingleAsync(ct);
        switch (result)
        {
            case "CREADO":
                break;
            case "SESION_EXPIRADA":
                throw new ApiException(401, "SESION_EXPIRADA", "La sesión expiró o fue revocada.");
            case "ACCESO_DENEGADO":
                AppActor.Deny();
                break;
            case "MARCA_INVALIDA":
                throw ApiContract.Invalid("La marca seleccionada ya no está disponible.");
            case "SOLICITUD_INVALIDA":
                throw ApiContract.Invalid("Indica un nombre válido para el catálogo.");
            case "REGISTRO_DUPLICADO":
                throw ApiContract.Conflict("REGISTRO_DUPLICADO", "Ya existe una opción con ese nombre en el catálogo.");
            default:
                throw new InvalidOperationException("Resultado de publicación desconocido.");
        }
        var response = new CatalogResponse(id, name, input.MarcaId);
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
