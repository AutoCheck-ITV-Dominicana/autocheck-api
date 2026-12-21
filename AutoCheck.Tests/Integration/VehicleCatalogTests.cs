// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using System.Net;
using System.Net.Http.Json;
using AutoCheck.Api.Features.Vehiculos.Common;
using AutoCheck.Api.Features.Vehiculos.ConsultarCatalogo;
using AutoCheck.Api.Features.Vehiculos.CrearEntradaCatalogo;
using AutoCheck.Api.Features.Vehiculos.SolicitarCatalogo;
using AutoCheck.Api.Infrastructure;
using AutoCheck.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace AutoCheck.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class VehicleCatalogTests : DatabaseTest
{
    protected override async Task BeforeMigrations(AutoCheckDb db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            DO $roles$ BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'autocheck_api') THEN
                    CREATE ROLE autocheck_api NOLOGIN NOSUPERUSER NOBYPASSRLS;
                END IF;
            EXCEPTION WHEN duplicate_object THEN NULL;
            END $roles$;
            """);
    }

    [IntegrationFact]
    public async Task DatabaseFunctionRejectsNonAdminAndMismatchedSession()
    {
        var citizenSession = await WithDb(db => db.Sessions.SingleAsync(x => x.UserId == CitizenId));
        var id = Guid.NewGuid();
        var now = App.Clock.Now;
        var denied = await WithDb(db => db.Database.SqlQuery<string>($"""
            SELECT autocheck.create_vehicle_catalog_entry({id}, 'marcas', 'Marca', 'marca', NULL,
                {now}, {CitizenId}, {citizenSession.Id}, 'test', NULL) AS "Value"
            """).SingleAsync());
        Assert.Equal("ACCESO_DENEGADO", denied);
        var expired = await WithDb(db => db.Database.SqlQuery<string>($"""
            SELECT autocheck.create_vehicle_catalog_entry({id}, 'marcas', 'Marca', 'marca', NULL,
                {now}, {AdminId}, {citizenSession.Id}, 'test', NULL) AS "Value"
            """).SingleAsync());
        Assert.Equal("SESION_EXPIRADA", expired);
        Assert.False(await WithDb(db => db.Catalog.AnyAsync(x => x.Id == id)));
        Assert.False(await WithDb(db => db.Audit.AnyAsync(x => x.Entity == id.ToString())));
    }
    [IntegrationFact]
    public async Task RuntimeRoleHasOnlyScopedCatalogMutationPrivileges()
    {
        Assert.True(await WithDb(db => db.Database.SqlQueryRaw<bool>("""
            SELECT (
                has_function_privilege('autocheck_api',
                    'autocheck.create_vehicle_catalog_entry(uuid,text,text,text,uuid,timestamptz,uuid,uuid,text,inet)', 'EXECUTE')
                AND NOT has_table_privilege('autocheck_api', 'autocheck."CatalogItem"', 'INSERT, UPDATE, DELETE')
                AND NOT has_table_privilege('autocheck_api', 'autocheck."CatalogRequest"', 'UPDATE')
            ) AS "Value"
            """).SingleAsync()));
    }
    [IntegrationFact]
    public async Task CitizenCanSelectNewlyPublishedModelAndSeeItsNames()
    {
        const string requests = "/api/catalogos/solicitudes";
        var brand = Guid.Parse("20000000-0000-0000-0000-000000000001");
        var color = Guid.Parse("20000000-0000-0000-0000-000000000003");
        var payload = new CatalogRequestInput("modelos", "Raíze", brand, null);
        var created = await Submit(Citizen, payload);
        Assert.Equal("PENDIENTE", created.Estado);
        Assert.Equal(created.Id, (await Submit(Citizen, payload)).Id);
        using var forbidden = await Inspector.GetAsync(requests);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var modelId = Guid.NewGuid();
        var before = await Citizen.GetFromJsonAsync<PageResponse<CatalogResponse>>($"/api/catalogos/modelos?padreId={brand}&q=raize");
        Assert.Empty(before!.Items);
        using var rejected = await Citizen.PostAsJsonAsync("/api/vehiculos", new VehicleRequest("CAT124", "JH4KA8260MC000125", 2024, modelId, color));
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);

        using var published = await Administrator.PostAsJsonAsync("/api/catalogos/entradas", new CatalogEntryInput("modelos", "Raíze", brand));
        Assert.Equal(HttpStatusCode.Created, published.StatusCode);
        modelId = (await published.Content.ReadFromJsonAsync<CatalogResponse>())!.Id;
        var audit = await WithDb(db => db.Audit.SingleAsync(x => x.Operation == "CREAR_ENTRADA_CATALOGO"));
        Assert.Equal(AdminId, audit.ActorId);
        Assert.Equal(modelId.ToString(), audit.Entity);
        Assert.Equal("CONFIRMADO", audit.Outcome);
        Assert.Equal(App.Clock.Now, audit.At);
        Assert.False(string.IsNullOrWhiteSpace(audit.Correlation));
        var available = await Citizen.GetFromJsonAsync<PageResponse<CatalogRequestResponse>>($"{requests}?id={created.Id}");
        Assert.Equal(modelId, Assert.Single(available!.Items).Opcion?.Id);
        var models = await Citizen.GetFromJsonAsync<PageResponse<CatalogResponse>>($"/api/catalogos/modelos?padreId={brand}&q=RAIZE");
        Assert.Equal(modelId, Assert.Single(models!.Items).Id);

        using var saved = await Citizen.PostAsJsonAsync("/api/vehiculos", new VehicleRequest("CAT124", "JH4KA8260MC000125", 2024, modelId, color));
        Assert.Equal(HttpStatusCode.Created, saved.StatusCode);
        var vehicle = await saved.Content.ReadFromJsonAsync<VehicleResponse>();
        var detail = await Citizen.GetFromJsonAsync<VehicleResponse>($"/api/vehiculos/{vehicle!.Id}");
        Assert.Equal("Raíze", detail!.Catalogo?.Modelo);
        Assert.Equal("Blanco", detail.Catalogo?.Color);
        var list = await Citizen.GetFromJsonAsync<PageResponse<VehicleResponse>>("/api/vehiculos?matricula=CAT124");
        Assert.Equal(brand, Assert.Single(list!.Items).Catalogo?.MarcaId);

        await WithDb(async db =>
        {
            var model = await db.Catalog.SingleAsync(x => x.Id == modelId);
            model.Active = false;
            return await db.SaveChangesAsync();
        });
        var repeated = await Submit(Citizen, payload);
        Assert.Equal(created.Id, repeated.Id);
        Assert.Equal("PENDIENTE", repeated.Estado);
        Assert.Null(repeated.CatalogoId);
        var pending = await Citizen.GetFromJsonAsync<PageResponse<CatalogRequestResponse>>(requests);
        Assert.Equal(created.Id, Assert.Single(pending!.Items).Id);
    }

    [IntegrationFact]
    public async Task OnlyGlobalAdminCreatesBrandsAndColorsAndAuditIsCommitted()
    {
        const string path = "/api/catalogos/entradas";
        var brand = new CatalogEntryInput("marcas", "Marca Prúeba", null);
        var color = new CatalogEntryInput("colores", "Caoba", null);
        using var citizen = await Citizen.PostAsJsonAsync(path, brand);
        using var inspector = await Inspector.PostAsJsonAsync(path, color);
        Assert.Equal(HttpStatusCode.Forbidden, citizen.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, inspector.StatusCode);

        using var invalid = await Administrator.PostAsJsonAsync(path, new CatalogEntryInput("modelos", "Modelo", null));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var createdBrand = await Administrator.PostAsJsonAsync(path, brand);
        using var createdColor = await Administrator.PostAsJsonAsync(path, color);
        Assert.Equal(HttpStatusCode.Created, createdBrand.StatusCode);
        Assert.Equal(HttpStatusCode.Created, createdColor.StatusCode);

        using var duplicate = await Administrator.PostAsJsonAsync(path, brand with { Nombre = "marca prueba" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var count = await WithDb(db => db.Audit.CountAsync(x => x.ActorId == AdminId && x.Operation == "CREAR_ENTRADA_CATALOGO"));
        Assert.Equal(2, count);

        await WithDb(async db =>
        {
            var admin = await db.Users.SingleAsync(x => x.Id == AdminId);
            admin.CenterId = CenterId;
            return await db.SaveChangesAsync();
        });
        using var scoped = await Administrator.PostAsJsonAsync(path, color with { Nombre = "Borgoña" });
        Assert.Equal(HttpStatusCode.Forbidden, scoped.StatusCode);
    }

    [IntegrationFact]
    public async Task ExpandedCatalogKeyIsValidatedBeforeWrites()
    {
        const string path = "/api/catalogos/entradas";
        using var invalid = await Administrator.PostAsJsonAsync(path, new CatalogEntryInput("marcas", new string('\uAC01', 54), null));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var valid = await Administrator.PostAsJsonAsync(path, new CatalogEntryInput("marcas", new string('\uAC01', 53), null));
        Assert.Equal(HttpStatusCode.Created, valid.StatusCode);
        using var duplicate = await Administrator.PostAsJsonAsync(path, new CatalogEntryInput("marcas", new string('\uAC01', 53), null));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(1, await WithDb(db => db.Audit.CountAsync(x => x.ActorId == AdminId && x.Operation == "CREAR_ENTRADA_CATALOGO")));
    }

    [IntegrationFact]
    public async Task InactiveBrandCannotReceiveModel()
    {
        var brand = Guid.Parse("20000000-0000-0000-0000-000000000001");
        await WithDb(async db =>
        {
            var item = await db.Catalog.SingleAsync(x => x.Id == brand);
            item.Active = false;
            return await db.SaveChangesAsync();
        });
        using var response = await Administrator.PostAsJsonAsync("/api/catalogos/entradas", new CatalogEntryInput("modelos", "Modelo nuevo", brand));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await WithDb(db => db.Audit.CountAsync(x => x.Operation == "CREAR_ENTRADA_CATALOGO")));
    }
    private static async Task<CatalogRequestResponse> Submit(HttpClient client, CatalogRequestInput input)
    {
        using var result = await client.PostAsJsonAsync("/api/catalogos/solicitudes", input);
        result.EnsureSuccessStatusCode();
        return (await result.Content.ReadFromJsonAsync<CatalogRequestResponse>())!;
    }
}
