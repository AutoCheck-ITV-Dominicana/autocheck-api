// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using AutoCheck.Api.Features.Vehiculos.Common;
using AutoCheck.Api.Features.Vehiculos.ConsultarCatalogo;

namespace AutoCheck.Api.Features.Vehiculos.SolicitarCatalogo;

public sealed record CatalogRequestInput(string Tipo, string Nombre, Guid? MarcaId, string? Marca);
public sealed record CatalogRequestResponse(Guid Id, string Tipo, string Nombre, string? Marca, string Estado,
    Guid? CatalogoId, string? Motivo, CatalogResponse? Opcion = null);

public static class CatalogRequestEndpoints
{
    public static void MapCatalogRequests(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/catalogos/solicitudes").RequireAuthorization("SesionActiva").WithTags("Vehiculos");
        group.MapGet("", Read).Document<PageResponse<CatalogRequestResponse>>("ListarSolicitudesCatalogo", "IU-01");
        group.MapPost("", Submit).WithMetadata(new MutationAudit("SOLICITAR_CATALOGO", SkipUnchanged: true))
            .Document<CatalogRequestResponse>("SolicitarCatalogo", "IU-01");
    }

    private static async Task<IResult> Read(Guid? id, int? pagina, int? tamano, AutoCheckDb db, AppActor actor, CancellationToken ct)
    {
        actor.RequireRole(Roles.Citizen);
        var page = PageSettings.Create(pagina, tamano, null, null, null, "fecha", true, "fecha");
        var requests = await db.CatalogRequests.AsNoTracking()
            .Where(x => x.OwnerId == actor.Id && (id == null || x.Id == id))
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((page.Page - 1) * page.Size).Take(page.Size)
            .Select(x => new
            {
                Request = x,
                Option = db.Catalog.Where(item => item.Id == x.CatalogItemId && item.Active &&
                    (item.Type != "modelos" || db.Catalog.Any(brand => brand.Id == item.ParentId && brand.Active)))
                    .Select(item => new CatalogResponse(item.Id, item.Name, item.ParentId)).FirstOrDefault()
            }).ToArrayAsync(ct);
        var rows = requests.Select(x => Response(x.Request) with
        {
            Estado = x.Request.Status == "DISPONIBLE" && x.Option is null ? "PENDIENTE" : x.Request.Status,
            CatalogoId = x.Option?.Id,
            Opcion = x.Option
        });
        return TypedResults.Ok(new PageResponse<CatalogRequestResponse>(rows.ToImmutableArray(), page.Page, null));
    }

    private static async Task<IResult> Submit(CatalogRequestInput input, HttpContext http, AutoCheckDb db,
        AppActor actor, Mutation mutation, TimeProvider clock)
    {
        actor.RequireRole(Roles.Citizen);
        Validate(input);

        var result = await mutation.RunTyped<CatalogRequestResponse>(http, input, async ct =>
        {
            await db.LockAsync("user:" + actor.Id, ct);
            await VehicleCatalog.LockForSelection(db, ct);
            if (!await db.Users.AnyAsync(x => x.Id == actor.Id && x.Role == Roles.Citizen && x.Active && x.ArchivedAt == null, ct))
            {
                AppActor.Deny();
            }
            var (brandId, brandName, brandKey) = await FindBrand(input, db, ct);
            var key = VehicleCatalog.Normalize(input.Nombre);
            var match = input.Tipo == "colores" || brandId is not null
                ? await db.Catalog.FirstOrDefaultAsync(x => x.Type == input.Tipo && x.Active && x.SearchName == key && x.ParentId == brandId, ct)
                : null;
            var previous = await FindPrevious(db, actor.Id, input.Tipo, key, brandKey, match?.Id, ct);
            if (previous is not null)
            {
                return (200, PreviousResponse(previous, match?.Id), null);
            }
            var row = new CatalogRequest
            {
                OwnerId = actor.Id, Type = input.Tipo, Name = input.Nombre.Trim(), SearchName = key, BrandId = brandId,
                BrandName = brandName, BrandKey = brandKey, CreatedAt = clock.GetUtcNow(),
                CatalogItemId = match?.Id, Status = match is null ? "PENDIENTE" : "DISPONIBLE",
                ReviewedAt = match is null ? null : clock.GetUtcNow()
            };
            db.CatalogRequests.Add(row);
            return (200, Response(row), null);
        });
        return TypedResults.Ok(result.Body!);
    }

    private static Task<CatalogRequest?> FindPrevious(AutoCheckDb db, Guid owner, string type, string nameKey,
        string brandKey, Guid? match, CancellationToken ct) =>
        db.CatalogRequests.Where(x => x.OwnerId == owner && x.Type == type &&
                x.SearchName == nameKey && x.BrandKey == brandKey && (x.Status == "PENDIENTE" ||
                    (x.Status == "DISPONIBLE" && ((match != null && x.CatalogItemId == match) ||
                        !db.Catalog.Any(item => item.Id == x.CatalogItemId && item.Active &&
                            (item.Type != "modelos" || db.Catalog.Any(brand => brand.Id == item.ParentId && brand.Active)))))))
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);

    private static CatalogRequestResponse PreviousResponse(CatalogRequest previous, Guid? match) =>
        previous.Status == "DISPONIBLE" && previous.CatalogItemId != match
            ? Response(previous) with { Estado = "PENDIENTE", CatalogoId = null }
            : Response(previous);

    private static void Validate(CatalogRequestInput input)
    {
        var name = input.Nombre?.Trim() ?? "";
        var brandName = input.Marca?.Trim();
        var model = input.Tipo == "modelos";
        if (input.Tipo is not ("modelos" or "colores") || name.Length is < 1 or > 80 ||
            (model && (input.MarcaId is null) == string.IsNullOrWhiteSpace(brandName)) ||
            (!model && (input.MarcaId is not null || brandName is not null)) ||
            brandName?.Length > 80 || !ValidName(name) || (brandName is not null && !ValidName(brandName)))
        {
            throw ApiContract.Invalid("Indica el modelo y su marca, o el nombre del color.");
        }
    }

    private static async Task<(Guid? Id, string? Name, string Key)> FindBrand(CatalogRequestInput input, AutoCheckDb db, CancellationToken ct)
    {
        if (input.Tipo != "modelos")
        {
            return (null, null, "");
        }
        var proposed = input.Marca?.Trim();
        var key = VehicleCatalog.Normalize(proposed ?? "");
        var brand = await db.Catalog.SingleOrDefaultAsync(x => x.Type == "marcas" && x.Active &&
            (input.MarcaId == null ? x.SearchName == key : x.Id == input.MarcaId), ct);
        if (brand is null && input.MarcaId is not null)
        {
            throw ApiContract.Invalid("La marca ya no está disponible.");
        }
        var name = brand?.Name ?? proposed;
        return (brand?.Id, name, VehicleCatalog.Normalize(name ?? ""));
    }

    private static bool ValidName(string name) => name.Any(char.IsLetterOrDigit)
        && name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '.' or '/' or '+' or '(' or ')' or '&' or '\'');
    private static CatalogRequestResponse Response(CatalogRequest row) =>
        new(row.Id, row.Type, row.Name, row.BrandName, row.Status, row.CatalogItemId, row.Reason);
}
