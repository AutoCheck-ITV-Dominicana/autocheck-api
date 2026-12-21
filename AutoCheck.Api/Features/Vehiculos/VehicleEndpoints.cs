// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using AutoCheck.Api.Features.Vehiculos.ActualizarVehiculo;
using AutoCheck.Api.Features.Vehiculos.ConsultarCatalogo;
using AutoCheck.Api.Features.Vehiculos.CrearEntradaCatalogo;
using AutoCheck.Api.Features.Vehiculos.ListarVehiculos;
using AutoCheck.Api.Features.Vehiculos.ObtenerVehiculo;
using AutoCheck.Api.Features.Vehiculos.RegistrarVehiculo;

using AutoCheck.Api.Features.Vehiculos.SolicitarCatalogo;

namespace AutoCheck.Api.Features.Vehiculos;

public static class VehicleEndpoints
{
    public static void MapVehicles(this IEndpointRouteBuilder routes)
    {
        routes.MapConsultarCatalogo();
        routes.MapCatalogRequests();
        routes.MapCrearEntradaCatalogo();
        var g = routes.MapGroup("/api/vehiculos").WithTags("Vehiculos").RequireAuthorization("SesionActiva");
        g.MapListarVehiculos();
        AutoCheck.Api.Features.Vehiculos.ArchivarVehiculo.ArchivarVehiculoEndpoint.MapArchivarVehiculo(g);
        g.MapObtenerVehiculo();
        g.MapRegistrarVehiculo();
        g.MapActualizarVehiculo();
    }
}
