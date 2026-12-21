// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using AutoCheck.Api.Features.Auth.Common;

namespace AutoCheck.Api.Features.Auth.RegistrarCiudadano;

public interface IData
{
    Task<RegistrationResponse> Execute(RegisterRequest request, HttpContext http, Func<CancellationToken, Task<ProviderRegistration>> createIdentity, CancellationToken ct);
}
public sealed class Handler(IData data, IIdentityProvider provider, IEmailDeliverabilityValidator emailValidator)
{
    public async Task<RegistrationResponse> Execute(RegisterRequest request, HttpContext http, CancellationToken ct)
    {
        var normalized = request with { Correo = ApiContract.NormalizeEmail(request.Correo), Nombre = request.Nombre.Trim(), Cedula = DominicanCedula.Normalize(request.Cedula) };
        if (!await emailValidator.IsDeliverable(normalized.Correo, ct))
        {
            throw ApiContract.Invalid("El dominio del correo no admite mensajes.");
        }
        return await data.Execute(normalized, http, token => provider.Register(normalized.Correo, normalized.Contrasena, token), ct);
    }
}
