// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using System.Net.Http.Headers;
using AutoCheck.Api.Features.Auth.Common;
using Microsoft.AspNetCore.Http.HttpResults;

namespace AutoCheck.Api.Features.Auth.CambiarContrasena;

[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record ChangePasswordRequest(string ContrasenaActual, string NuevaContrasena)
{
    public override string ToString() => "ChangePasswordRequest [REDACTADO]";
}

public sealed class Validator : AbstractValidator<ChangePasswordRequest>
{
    public Validator()
    {
        RuleFor(x => x.ContrasenaActual).NotEmpty().MaximumLength(256);
        AuthSupport.Password(RuleFor(x => x.NuevaContrasena));
    }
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
        if (!AuthenticationHeaderValue.TryParse(http.Request.Headers.Authorization.ToString(), out var header)
            || !header.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(header.Parameter)
            || !Guid.TryParse(http.User.FindFirst("sub")?.Value, out var authId))
        {
            throw new ApiException(401, ApiErrorCode.SesionInvalida, "Sesión inválida.");
        }

        await handler.Execute(request, authId, actor.SessionId, header.Parameter, http.TraceIdentifier, ct);
        return TypedResults.NoContent();
    }
}

public sealed class Handler(IIdentityProvider provider, IPasswordResetRevocation revocation, AutoCheckDb db, TimeProvider clock)
{
    public async Task Execute(ChangePasswordRequest request, Guid authId, Guid sessionId, string accessToken,
        string correlation, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await VerifyCurrentPassword(authId, request.ContrasenaActual, correlation, ct);
        using var preparation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var operation = await revocation.PrepareForSession(authId, sessionId, correlation, preparation.Token);
        using var external = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        string outcome;
        try
        {
            var confirmed = await provider.ChangePassword(accessToken, request.ContrasenaActual, request.NuevaContrasena, external.Token);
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

    private async Task VerifyCurrentPassword(Guid authId, string password, string correlation, CancellationToken ct)
    {
        var account = await db.Users.AsNoTracking().Where(x => x.AuthId == authId)
            .Select(x => new { x.Id, x.Email }).SingleOrDefaultAsync(ct)
            ?? throw new ApiException(401, ApiErrorCode.SesionInvalida, "Sesión inválida.");

        var email = account.Email;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAsync("account:" + email, ct);
        var counter = await db.AccountLocks.FindAsync([email], ct);
        if (counter is null)
        {
            counter = new AccountLock { Email = email };
            db.AccountLocks.Add(counter);
        }

        var now = clock.GetUtcNow();
        if (counter.LockedUntil > now)
        {
            throw new ApiException(429, ApiErrorCode.CuentaBloqueada, "La cuenta está bloqueada temporalmente.");
        }
        if (counter.LockedUntil is not null)
        {
            counter.Failures = 0;
            counter.LockedUntil = null;
            db.Audit.Add(new() { At = now, Operation = "FIN_BLOQUEO", Entity = ApiContract.Hash(email), Outcome = "DESBLOQUEADO", Correlation = correlation });
        }

        ProviderSession? proof;
        try
        {
            proof = await provider.Login(email, password, ct);
        }
        catch (ApiException error) when (error.Code == ApiErrorCode.CorreoNoVerificado.Wire())
        {
            proof = null;
        }
        if (proof is not null)
        {
            // This provider-only proof never becomes a registered application session.
            await provider.Logout(proof.AccessToken, ct);
        }

        if (proof?.AuthId != authId)
        {
            now = clock.GetUtcNow();
            counter.Failures = checked(counter.Failures + 1);
            if (counter.Failures >= 5)
            {
                counter.LockedUntil = now.AddMinutes(15);
                db.Audit.Add(new() { At = now, Operation = "INICIO_BLOQUEO", Entity = ApiContract.Hash(email), Outcome = "BLOQUEADO", Correlation = correlation });
            }
            db.Audit.Add(new() { ActorId = account.Id, At = now, Operation = "CAMBIO_CONTRASENA_RECHAZADO", Entity = account.Id.ToString(), Outcome = "CREDENCIALES_INVALIDAS", Correlation = correlation });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            throw new ApiException(401, ApiErrorCode.CredencialesInvalidas, "La contraseña actual no es válida.");
        }

        counter.Failures = 0;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
