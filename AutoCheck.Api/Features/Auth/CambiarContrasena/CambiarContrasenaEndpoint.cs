// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using System.Net.Http.Headers;
using AutoCheck.Api.Features.Auth.Common;
using Microsoft.AspNetCore.Http.HttpResults;

namespace AutoCheck.Api.Features.Auth.CambiarContrasena;

[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record ChangePasswordRequest(string NuevaContrasena)
{
    public override string ToString() => "ChangePasswordRequest [REDACTADO]";
}

public sealed class Validator : AbstractValidator<ChangePasswordRequest>
{
    public Validator() => AuthSupport.Password(RuleFor(x => x.NuevaContrasena));
}

public static class CambiarContrasenaEndpoint
{
    public static void MapCambiarContrasena(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/cambio-contrasena", HandleAsync).RequireAuthorization()
            .Document<object>("CambiarContrasena", "CU-02 / RS-09 / RS-10 / RS-03", 204)
            .Validated<ChangePasswordRequest>();

    private static async Task<NoContent> HandleAsync(ChangePasswordRequest request, HttpContext http,
        AppActor actor, Handler handler, CancellationToken ct)
    {
        var accessToken = AuthenticationHeaderValue.Parse(http.Request.Headers.Authorization.ToString()).Parameter!;
        var authId = Guid.Parse(http.User.FindFirst("sub")!.Value);
        await handler.Execute(request, authId, actor.SessionId, accessToken, http.TraceIdentifier, ct);
        return TypedResults.NoContent();
    }
}

public sealed class Handler(IIdentityProvider provider, PasswordResetRevocation revocation)
{
    public async Task Execute(ChangePasswordRequest request, Guid authId, Guid sessionId, string accessToken,
        string correlation, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var preparation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var operation = await revocation.PrepareForSession(authId, sessionId, correlation, preparation.Token);
        using var external = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        string outcome;
        try
        {
            var confirmed = await provider.Reset(accessToken, request.NuevaContrasena, external.Token);
            outcome = confirmed == authId ? PasswordResetStates.Completed : PasswordResetStates.Uncertain;
        }
        catch (RecoveryRejectedException)
        {
            outcome = PasswordResetStates.Rejected;
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or ApiException or JsonException)
        {
            outcome = PasswordResetStates.Uncertain;
        }

        using var finalization = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await revocation.Finish(operation, outcome, finalization.Token);
        if (outcome == PasswordResetStates.Rejected)
        {
            throw ApiContract.Invalid("No se pudo cambiar la contraseña.");
        }
        if (outcome == PasswordResetStates.Uncertain)
        {
            throw ApiContract.Unavailable();
        }
    }
}
