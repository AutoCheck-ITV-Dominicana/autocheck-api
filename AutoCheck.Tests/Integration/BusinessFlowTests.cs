// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

// AutoCheck / INTEC, SRS 1.1. Acceptance evidence; history: Git.
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using AutoCheck.Api.Features.Certificados;
using AutoCheck.Api.Features.Certificados.Common;
using AutoCheck.Api.Features.Pagos;
using AutoCheck.Api.Features.Pagos.IniciarPago;
using AutoCheck.Api.Infrastructure;
using AutoCheck.Api.Infrastructure.Data;
using AutoCheck.Api.Infrastructure.Security;
using AutoCheck.Tests.Features.Certificados;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Bson;
using MongoDB.Driver;
using Npgsql;

namespace AutoCheck.Tests.Integration;

[Trait("Category", "Integration")]
public partial class BusinessFlowTests : DatabaseTest
{
    private static readonly string[] PublicCertificateFields = ["centro", "certificadoId", "emisionUtc", "resultado"];
    [IntegrationFact]
    public async Task PA01RegistrationValidatesAndPreventsDuplicateAccounts()
    {
        using var anonymous = App.CreateClient();
        const string cedula = "900-0000001-9";
        const string correo = "nuevo@example.test";
        const string contrasena = "Abc12345!";
        var missing = await Json(await anonymous.PostAsJsonAsync("/api/auth/registro",
            new { correo, contrasena, nombre = "Prueba" }), HttpStatusCode.BadRequest);
        Assert.True(missing.GetProperty("errors").TryGetProperty("Cedula", out _));
        foreach (var documento in new object?[] { null, "", "90000000010", "900-0000001-0", "９００-0000001-0", cedula + "\n", 90000000010L, new { value = cedula } })
        {
            var invalid = await Json(await anonymous.PostAsJsonAsync("/api/auth/registro",
                new { correo, contrasena, nombre = "Prueba", cedula = documento }), HttpStatusCode.BadRequest);
            Assert.True(invalid.GetProperty("errors").TryGetProperty("Cedula", out _));
        }
        var invalidPassword = await Json(await anonymous.PostAsJsonAsync("/api/auth/registro",
            new { correo, contrasena = "abcdefgh", nombre = "Prueba", cedula }), HttpStatusCode.BadRequest);
        Assert.True(invalidPassword.GetProperty("errors").TryGetProperty("Contrasena", out _));
        Assert.False(App.Identity.Accounts.ContainsKey(correo));

        var request = new { correo, contrasena, nombre = "Prueba", cedula };
        var valid = await Json(await anonymous.PostAsJsonAsync("/api/auth/registro", request), HttpStatusCode.Created);
        Assert.Equal("ACTIVA", valid.GetProperty("estado").GetString());
        var userId = valid.GetProperty("usuarioId").GetGuid();
        var detailRoute = $"/api/usuarios/{userId}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(detailRoute)).StatusCode);
        Assert.Equal(cedula, (await Json(await Administrator.GetAsync(detailRoute))).GetProperty("cedula").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await Citizen.GetAsync(detailRoute)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Inspector.GetAsync(detailRoute)).StatusCode);
        await Json(await anonymous.PostAsJsonAsync("/api/auth/registro", request), HttpStatusCode.Conflict);

        var duplicate = await Json(await anonymous.PostAsJsonAsync("/api/auth/registro",
            request with { correo = "duplicado@example.test", cedula = cedula.Replace("-", "") }), HttpStatusCode.Conflict);
        Assert.Equal("CEDULA_EXISTENTE", duplicate.GetProperty("codigo").GetString());
        Assert.True(duplicate.GetProperty("errors").TryGetProperty("cedula", out _));
        Assert.Equal(1, await WithDb(db => db.Users.CountAsync(user => user.Cedula == cedula)));
        Assert.False(App.Identity.Accounts.ContainsKey("duplicado@example.test"));

        var login = await Json(await anonymous.PostAsJsonAsync("/api/auth/login", new { correo, contrasena }));
        anonymous.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
        Assert.Equal(cedula, (await Json(await anonymous.GetAsync("/api/usuarios/me"))).GetProperty("cedula").GetString());
        var profile = await Json(await anonymous.PatchAsJsonAsync("/api/usuarios/me",
            new { nombre = "Prueba", celular = "8095551234", version = 1 }));
        Assert.False(profile.TryGetProperty("cedula", out _));
        var accessRoute = detailRoute + "/acceso";
        var access = await Json(await Administrator.GetAsync(accessRoute));
        Assert.False(access.TryGetProperty("cedula", out _));
        var accessUpdate = await Json(await Administrator.PatchAsJsonAsync(accessRoute,
            new { rol = "Ciudadano", permisos = Array.Empty<string>(), activo = true }));
        Assert.False(accessUpdate.TryGetProperty("cedula", out _));
        var list = await Json(await Administrator.GetAsync("/api/usuarios"));
        Assert.Contains(list.GetProperty("items").EnumerateArray(), user => user.GetProperty("cedula").GetString() == cedula);
        await WithDb(db => db.Users.Where(x => x.Id == AdminId).ExecuteUpdateAsync(
            changes => changes.SetProperty(x => x.CenterId, CenterId)));
        Assert.Equal(HttpStatusCode.Forbidden, (await Administrator.GetAsync(detailRoute)).StatusCode);
        var scopedList = await Json(await Administrator.GetAsync("/api/usuarios"));
        Assert.DoesNotContain(scopedList.GetProperty("items").EnumerateArray(), user => user.GetProperty("id").GetGuid() == userId);
        Assert.Equal(JsonValueKind.Null, (await Json(await Citizen.GetAsync("/api/usuarios/me"))).GetProperty("cedula").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.GetAsync("/api/usuarios")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.PostAsJsonAsync("/api/auth/login", new { correo, contrasena, cedula })).StatusCode);
    }

    [IntegrationFact]
    public async Task ConcurrentCitizenRegistrationsCreateOneIdentityForTheSameCedula()
    {
        using var anonymous = App.CreateClient();
        const string cedula = "900-0000003-5";
        var emails = new[] { "primero@example.test", "segundo@example.test" };
        var responses = await Task.WhenAll(emails.Select(correo => anonymous.PostAsJsonAsync("/api/auth/registro",
            new { correo, contrasena = "Abc12345!", nombre = "Ciudadano", cedula })));
        try
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
            var conflict = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
            var problem = await Json(conflict, HttpStatusCode.Conflict);
            Assert.Equal("CEDULA_EXISTENTE", problem.GetProperty("codigo").GetString());
            Assert.NotEmpty(problem.GetProperty("errors").GetProperty("cedula").EnumerateArray());
            Assert.Single(emails, App.Identity.Accounts.ContainsKey);
            Assert.Equal(1, await WithDb(db => db.Users.CountAsync(user => user.Cedula == cedula)));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [IntegrationFact]
    public async Task UncertainRegistrationKeepsTheDocumentReserved()
    {
        using var client = App.CreateClient();
        const string cedula = "900-0000005-0";
        var request = new { correo = "incierto@example.test", contrasena = "Abc12345!", nombre = "Prueba", cedula };
        App.Identity.AfterRegister = _ => throw new TimeoutException();

        await Json(await client.PostAsJsonAsync("/api/auth/registro", request), HttpStatusCode.ServiceUnavailable);
        Assert.True(App.Identity.Accounts.ContainsKey(request.correo));
        Assert.Equal(0, await WithDb(db => db.Users.CountAsync(x => x.Cedula == cedula)));

        App.Identity.AfterRegister = null;
        var conflict = await Json(await client.PostAsJsonAsync("/api/auth/registro",
            request with { correo = "otro-intento@example.test" }), HttpStatusCode.Conflict);
        Assert.Equal("CEDULA_EXISTENTE", conflict.GetProperty("codigo").GetString());
        Assert.NotEmpty(conflict.GetProperty("errors").GetProperty("cedula").EnumerateArray());
        Assert.False(App.Identity.Accounts.ContainsKey("otro-intento@example.test"));

        await Json(await client.PostAsJsonAsync("/api/auth/login", new { request.correo, request.contrasena }),
            HttpStatusCode.ServiceUnavailable);
        Assert.Equal(0, await WithDb(db => db.Users.CountAsync(x => x.Email == request.correo)));
    }

    [IntegrationFact]
    public async Task CedulaIndexConflictReturnsFieldErrorEvenForAnArchivedAccount()
    {
        using var client = App.CreateClient();
        const string cedula = "900-0000006-8";
        App.Identity.AfterRegister = async _ =>
        {
            await WithDb(async db =>
            {
                // Simulate an authoritative PostgreSQL import that does not use the API lock.
                var citizen = await db.Users.SingleAsync(x => x.Id == CitizenId);
                citizen.Cedula = cedula;
                citizen.Active = false;
                citizen.ArchivedAt = App.Clock.Now;
                return await db.SaveChangesAsync();
            });
        };

        var request = new { correo = "conflicto@example.test", contrasena = "Abc12345!", nombre = "Prueba", cedula };
        var conflict = await Json(await client.PostAsJsonAsync("/api/auth/registro", request), HttpStatusCode.Conflict);
        Assert.Equal("CEDULA_EXISTENTE", conflict.GetProperty("codigo").GetString());
        var errors = conflict.GetProperty("errors").GetProperty("cedula");
        Assert.NotEmpty(errors.EnumerateArray());
        Assert.DoesNotContain(cedula, conflict.GetRawText());

        var duplicate = await Json(await client.PostAsJsonAsync("/api/auth/registro",
            request with { correo = "otro-importado@example.test" }), HttpStatusCode.Conflict);
        Assert.Equal("CEDULA_EXISTENTE", duplicate.GetProperty("codigo").GetString());
        Assert.False(App.Identity.Accounts.ContainsKey("otro-importado@example.test"));
        Assert.Equal(CitizenId, await WithDb(db => db.Users.Where(x => x.Cedula == cedula).Select(x => x.Id).SingleAsync()));
    }

    [IntegrationFact]
    public async Task PA10OtherOwnerCannotReadHistoryEvenWithSpoofedAdminJWTRole()
    {
        using var anonymous = App.CreateClient();
        await Json(await anonymous.PostAsJsonAsync("/api/auth/registro", new { correo = "otro@example.test", contrasena = "Abc12345!", nombre = "Otro", cedula = "900-0000002-7" }), HttpStatusCode.Created);
        var login = await Json(await anonymous.PostAsJsonAsync("/api/auth/login", new { correo = "otro@example.test", contrasena = "Abc12345!" }));
        anonymous.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.GetAsync($"/api/vehiculos/{VehicleId}/historial")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Inspector.GetAsync($"/api/vehiculos/{VehicleId}/historial")).StatusCode);
    }

    [IntegrationFact]
    public async Task PA08AggregationIsIdempotentAndFiltersDoNotExposeOtherCenters()
    {
        var otherRamp = Guid.NewGuid();
        await WithDb(async db =>
        {
            db.Ramps.Add(new() { Id = otherRamp, CenterId = CenterId, Name = "R2" });
            for (var n = 0; n < 22; n++)
            {
                var payment = new PaymentAttempt
                {
                    UserId = CitizenId,
                    VehicleId = VehicleId,
                    CenterId = CenterId,
                    RampId = n == 0 ? otherRamp : RampId,
                    Starts = Starts.AddMinutes(n * 30),
                    Expires = App.Clock.Now.AddMinutes(5),
                    State = "APROBADO"
                };
                var appointment = new Appointment
                {
                    AttemptId = payment.Id,
                    UserId = CitizenId,
                    VehicleId = VehicleId,
                    CenterId = CenterId,
                    RampId = payment.RampId,
                    Starts = payment.Starts,
                    State = "COMPLETADA"
                };
                db.Payments.Add(payment);
                db.Appointments.Add(appointment);
                db.Inspections.Add(new() { AppointmentId = appointment.Id, OwnerId = CitizenId, VehicleId = VehicleId, CenterId = CenterId, RampId = payment.RampId, InspectorId = InspectorId, Closed = App.Clock.Now.AddHours(-8).AddSeconds(n / 2 - 5), Started = App.Clock.Now.AddHours(-9), State = "CERRADA", Result = n < 20 ? "Aprobado" : "Rechazado", Defects = n < 20 ? "[]" : "[{\"descripcion\":\"Prueba\",\"severidad\":\"Grave\",\"cantidad\":1}]", Serious = n < 20 ? 0 : 1, MaxMinor = 3, RuleVersion = "V1", MongoId = MongoDB.Bson.ObjectId.GenerateNewId().ToString() });
            }

            await db.SaveChangesAsync();
            return true;
        });
        for (var n = 0; n < 2; n++)
        {
            using var scope = App.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<AutoCheck.Api.Features.Reportes.Common.ReportConsolidator>().Run(default);
        }

        var metrics = await Json(await Administrator.GetAsync($"/api/reportes/inspecciones?desde=2026-11-10&hasta=2026-11-11&centroId={CenterId}"));
        Assert.Equal(22, metrics.GetProperty("cerradas").GetInt32());
        Assert.Equal(100d * 2 / 22, metrics.GetProperty("porcentajeRechazo").GetDouble());
        var empty = await Json(await Administrator.GetAsync($"/api/reportes/inspecciones?desde=2026-11-09&hasta=2026-11-09"));
        Assert.Equal("Sin datos", empty.GetProperty("estado").GetString());
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("porcentajeRechazo").ValueKind);
        var alert = await WithDb(db => db.Alerts.SingleAsync());
        var reference = await WithDb(async db => AutoCheck.Api.Features.Reportes.Common.AnomalyWindows.Build(await db.Inspections.ToListAsync()).Single());
        Assert.Equal(reference.FinalInspectionId, alert.FinalInspectionId);
        Assert.Equal(reference.InspectionIds, alert.InspectionIds);
        Assert.Equal(reference.From, alert.From);
        Assert.Equal(reference.To, alert.To);
        Assert.Equal(20, alert.Approved);
        Assert.Equal(3, await WithDb(db => db.Metrics.CountAsync()));
        var filtered = await Json(await Administrator.GetAsync($"/api/reportes/alertas?desde=2026-11-10&hasta=2026-11-11&rampaId={otherRamp}"));
        var item = Assert.Single(filtered.GetProperty("items").EnumerateArray());
        Assert.Equal(21, item.GetProperty("total").GetInt32());
        Assert.Equal(21, item.GetProperty("inspecciones").GetArrayLength());
        Assert.Equal(100d * 20 / 21, item.GetProperty("porcentaje").GetDouble());
        Assert.Equal(JsonValueKind.String, filtered.GetProperty("ultimaActualizacionUtc").ValueKind);
        using var history = await Citizen.GetAsync($"/api/vehiculos/{VehicleId}/historial?tamano=20");
        var historyBody = await history.Content.ReadAsByteArrayAsync();
        Assert.True(historyBody.Length <= 100 * 1024);
        Assert.True(history.Headers.CacheControl?.NoStore);
        Assert.Equal(20, (await Json(history)).GetProperty("items").GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await Citizen.GetAsync("/api/reportes/inspecciones")).StatusCode);
    }

    [IntegrationFact]
    public async Task PA08LateCommitsRefreshAndInvalidatePreviouslyConsolidatedWindows()
    {
        var firstClose = App.Clock.Now.AddHours(-8);
        for (var n = 0; n < 21; n++)
        {
            await AddReportInspection(n, n < 20, firstClose.AddSeconds(n));
        }
        await AssertReportReconciliation(21);
        var alertId = await WithDb(db => db.Alerts.Select(x => x.Id).SingleAsync());
        var originalXmin = await ReadAlertXmin(alertId);
        await AssertReportReconciliation(21);
        Assert.Equal(originalXmin, await ReadAlertXmin(alertId));
        var lateId = await AddReportInspection(21, true, firstClose.AddMilliseconds(500));
        await AssertReportReconciliation(22);
        Assert.NotEqual(originalXmin, await ReadAlertXmin(alertId));
        Assert.Contains(lateId, await WithDb(db => db.Alerts.Where(x => x.Id == alertId).Select(x => x.InspectionIds).SingleAsync()));
        await AddReportInspection(22, false, firstClose.AddMilliseconds(750));
        await AssertReportReconciliation(23);
    }

    private Task<string> ReadAlertXmin(Guid id) => WithDb(db => db.Database.SqlQuery<string>(
        $"SELECT xmin::text AS \"Value\" FROM autocheck.\"AnomalyAlert\" WHERE \"Id\" = {id}").SingleAsync());

    private Task<Guid> AddReportInspection(int slot, bool approved, DateTimeOffset closed) => WithDb(async db =>
    {
        var payment = new PaymentAttempt { UserId = CitizenId, VehicleId = VehicleId, CenterId = CenterId, RampId = RampId, Starts = Starts.AddMinutes(slot * 30), Expires = App.Clock.Now, State = "APROBADO" };
        var appointment = new Appointment { AttemptId = payment.Id, UserId = CitizenId, VehicleId = VehicleId, CenterId = CenterId, RampId = RampId, Starts = payment.Starts, State = "COMPLETADA" };
        var inspection = new Inspection { AppointmentId = appointment.Id, OwnerId = CitizenId, VehicleId = VehicleId, CenterId = CenterId, RampId = RampId, InspectorId = InspectorId, Started = closed.AddMinutes(-10), Closed = closed, State = "CERRADA", Result = approved ? "Aprobado" : "Rechazado", Defects = approved ? "[]" : "[{\"descripcion\":\"Prueba\",\"severidad\":\"Grave\",\"cantidad\":1}]", Serious = approved ? 0 : 1, MaxMinor = 3, RuleVersion = "V1", MongoId = MongoDB.Bson.ObjectId.GenerateNewId().ToString() };
        db.Payments.Add(payment);
        db.Appointments.Add(appointment);
        db.Inspections.Add(inspection);
        await db.SaveChangesAsync();
        return inspection.Id;
    });

    private async Task AssertReportReconciliation(int count)
    {
        using var scope = App.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AutoCheck.Api.Features.Reportes.Common.ReportConsolidator>().Run(default);
        var expected = await WithDb(async db => AutoCheck.Api.Features.Reportes.Common.AnomalyWindows.Build(await db.Inspections.ToListAsync()).ToArray());
        var actual = await WithDb(db => db.Alerts.AsNoTracking().ToListAsync());
        Assert.Equal(expected.Length, actual.Count);
        foreach (var window in expected)
        {
            var alert = Assert.Single(actual, x => x.FinalInspectionId == window.FinalInspectionId);
            Assert.Equal(window.InspectionIds, alert.InspectionIds);
            Assert.Equal(window.Approved, alert.Approved);
            Assert.Equal(window.From, alert.From);
        }
        Assert.Equal(count, await WithDb(db => db.Metrics.SumAsync(x => x.Approved + x.Rejected)));
    }

    [IntegrationFact]
    public async Task PA10RestAssuredChecksTheRealHTTPContract()
    {
        RestAssured.Dsl.Given().Header("Authorization", Citizen.DefaultRequestHeaders.Authorization!.ToString()).When().Get(new Uri(Citizen.BaseAddress!, "/api/usuarios/me").ToString()).Then().StatusCode(200);
        RestAssured.Dsl.Given().When().Get(new Uri(Citizen.BaseAddress!, "/api/usuarios/me").ToString()).Then().StatusCode(401);
        var profile = await Json(await Citizen.GetAsync("/api/usuarios/me"));
        Assert.Equal(CitizenId, profile.GetProperty("id").GetGuid());
    }

    private static async Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, object? body = null, string? key = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return await client.SendAsync(request);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private Task<HttpResponseMessage> Start(string? key = null) => Send(Citizen, HttpMethod.Post, "/api/pagos/intentos", new StartPaymentRequest(VehicleId, CenterId, RampId, Starts, DemoraSegundos: 600), key ?? Guid.NewGuid().ToString());
    private async Task<JsonElement> Webhook(Guid attempt, string outcome = "APROBADO", string? eventId = null) =>
        await Json(await SendWebhook(attempt, outcome, eventId));

    private async Task<HttpResponseMessage> SendWebhook(Guid attempt, string outcome, string? eventId)
    {
        var body = JsonSerializer.Serialize(new SandboxEvent(eventId ?? Guid.NewGuid().ToString(), attempt, outcome), ApiReply.JsonOptions);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/pagos/webhook")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        request.Headers.Add("X-Sandbox-Signature", Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes("sandbox-for-isolated-tests-only-0123456789"), Encoding.UTF8.GetBytes(body))));
        return await Citizen.SendAsync(request);
    }

    [IntegrationFact]
    public async Task PA03aConcurrentRequestsYieldOneHoldAndOneConflict()
    {
        var responses = await Task.WhenAll(Start(), Start());
        Assert.Single(responses, x => x.StatusCode == HttpStatusCode.Created);
        var conflict = Assert.Single(responses, x => x.StatusCode == HttpStatusCode.Conflict);
        Assert.Contains("BLOQUE_NO_DISPONIBLE", await conflict.Content.ReadAsStringAsync());
        Assert.Equal(1, await WithDb(db => db.Payments.CountAsync()));
    }

    [IntegrationFact]
    public async Task PA03dIdempotencyReusesExpirationAndRejectsChangedPayload()
    {
        var first = await Json(await Start("same-request"), HttpStatusCode.Created);
        App.Clock.Advance(TimeSpan.FromSeconds(50));
        var again = await Json(await Start("same-request"), HttpStatusCode.Created);
        Assert.Equal(first.GetRawText(), again.GetRawText());
        var changed = await Send(Citizen, HttpMethod.Post, "/api/pagos/intentos", new StartPaymentRequest(VehicleId, CenterId, RampId, Starts.AddMinutes(30)), "same-request");
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
    }

    [IntegrationFact]
    public async Task PA03bPaymentAt299SecondsConfirmsOnce()
    {
        var hold = await Json(await Start(), HttpStatusCode.Created);
        var id = hold.GetProperty("intentoId").GetGuid();
        App.Clock.Advance(TimeSpan.FromSeconds(299));
        var result = await Webhook(id, eventId: "same-event");
        var replay = await Webhook(id, eventId: "same-event");
        Assert.Equal(result.GetRawText(), replay.GetRawText());
        Assert.Equal(1, await WithDb(db => db.Appointments.CountAsync()));
    }

    [IntegrationFact]
    public async Task PA03cPA04cExpiredHoldCanBeReacquiredAndLatePaymentNeverStealsIt()
    {
        var old = await Json(await Start(), HttpStatusCode.Created);
        App.Clock.Advance(TimeSpan.FromSeconds(300));
        var current = await Json(await Start(), HttpStatusCode.Created);
        var late = await Webhook(old.GetProperty("intentoId").GetGuid(), eventId: "late");
        Assert.Equal("REVERTIDO", late.GetProperty("estado").GetString());
        var repeat = await Webhook(old.GetProperty("intentoId").GetGuid(), eventId: "late");
        Assert.Equal(late.GetRawText(), repeat.GetRawText());
        Assert.Equal(current.GetProperty("intentoId").GetGuid(), await WithDb(db => db.Blocks.Select(x => x.AttemptId).SingleAsync()));
        Assert.Equal(0, await WithDb(db => db.Appointments.CountAsync()));
    }

    [IntegrationFact]
    public async Task PA03cPA04cDirectExpiryAt300And301SecondsReversesWithoutAppointment()
    {
        foreach (var seconds in new[]
        {
            300,
            301
        }

        )
        {
            var hold = await Json(await Start(), HttpStatusCode.Created);
            var attempt = hold.GetProperty("intentoId").GetGuid();
            App.Clock.Advance(TimeSpan.FromSeconds(seconds));
            var eventId = "direct-expiry-" + seconds;
            var result = await Webhook(attempt, eventId: eventId);
            Assert.Equal("REVERTIDO", result.GetProperty("estado").GetString());
            Assert.Equal(result.GetRawText(), (await Webhook(attempt, eventId: eventId)).GetRawText());
            Assert.Equal(0, await WithDb(db => db.Appointments.CountAsync()));
            Assert.Equal(0, await WithDb(db => db.Blocks.CountAsync()));
            Assert.Equal("REVERTIDO", await WithDb(db => db.Payments.Where(payment => payment.Id == attempt).Select(payment => payment.State).SingleAsync()));
        }
    }

    [IntegrationFact]
    public async Task PA04bRejectedPaymentReleasesCapacity()
    {
        var hold = await Json(await Start(), HttpStatusCode.Created);
        await Webhook(hold.GetProperty("intentoId").GetGuid(), "RECHAZADO");
        Assert.Equal(0, await WithDb(db => db.Blocks.CountAsync()));
        await Json(await Start(), HttpStatusCode.Created);
    }

    [IntegrationFact]
    public async Task PA04dCancellationReversesOnce()
    {
        var hold = await Json(await Start(), HttpStatusCode.Created);
        var paid = await Webhook(hold.GetProperty("intentoId").GetGuid());
        var id = paid.GetProperty("citaId").GetGuid();
        var first = await Json(await Send(Citizen, HttpMethod.Post, $"/api/citas/{id}/cancelacion", new { motivo = "Prueba" }, "cancel"));
        var second = await Json(await Send(Citizen, HttpMethod.Post, $"/api/citas/{id}/cancelacion", new { motivo = "Prueba" }, "cancel2"));
        Assert.Equal(first.GetProperty("reversionId").GetGuid(), second.GetProperty("reversionId").GetGuid());
        Assert.Equal(0, await WithDb(db => db.Blocks.CountAsync()));
        var filtered = await Json(await Citizen.GetAsync("/api/citas?estado=CANCELADA&desde=2026-11-12&hasta=2026-11-12"));
        Assert.Single(filtered.GetProperty("items").EnumerateArray());
        var otherDay = await Json(await Citizen.GetAsync("/api/citas?desde=2026-11-13&hasta=2026-11-13"));
        Assert.Empty(otherDay.GetProperty("items").EnumerateArray());
    }

    [IntegrationFact]
    public async Task PA12bActiveHoldPreventsRampDeactivation()
    {
        await Json(await Start(), HttpStatusCode.Created);
        var response = await Send(Administrator, HttpMethod.Patch, $"/api/centros/{CenterId}/rampas/{RampId}", new { nombre = "R1", activa = false });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [IntegrationFact]
    public async Task PA05PA06PA07FullFlowClosesImmutablyAndDownloadsIdenticalSignedBytes()
    {
        var hold = await Json(await Start(), HttpStatusCode.Created);
        var payment = await Webhook(hold.GetProperty("intentoId").GetGuid());
        var appointment = payment.GetProperty("citaId").GetGuid();
        await Json(await Send(Administrator, HttpMethod.Put, $"/api/citas/{appointment}/inspector", new { inspectorId = InspectorId }));
        var started = await Json(await Send(Inspector, HttpMethod.Post, "/api/inspecciones", new { citaId = appointment }, "start"), HttpStatusCode.Created);
        var inspection = started.GetProperty("id").GetGuid();
        var incomplete = await Send(Inspector, HttpMethod.Post, $"/api/inspecciones/{inspection}/cierre", new { versionEsperada = 0 }, "incomplete");
        Assert.Equal(HttpStatusCode.BadRequest, incomplete.StatusCode);
        await Json(await Send(Inspector, HttpMethod.Put, $"/api/inspecciones/{inspection}/registro", new { versionEsperada = 0, defectos = Array.Empty<object>() }));
        var closed = await Json(await Send(Inspector, HttpMethod.Post, $"/api/inspecciones/{inspection}/cierre", new { versionEsperada = 1 }, "close"));
        Assert.Equal("Aprobado", closed.GetProperty("resultado").GetString());
        var replay = await Json(await Send(Inspector, HttpMethod.Post, $"/api/inspecciones/{inspection}/cierre", new { versionEsperada = 1 }, "close"));
        Assert.Equal(closed.GetRawText(), replay.GetRawText());
        var edit = await Send(Inspector, HttpMethod.Put, $"/api/inspecciones/{inspection}/registro", new { versionEsperada = 2, defectos = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.Conflict, edit.StatusCode);
        using (var scope = App.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AutoCheckDb>();
            await using var tx = await db.Database.BeginTransactionAsync();
            await scope.ServiceProvider.GetRequiredService<CertificateIssuer>().Complete(inspection, default);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }

        var certificate = await WithDb(db => db.Certificates.AsNoTracking().SingleAsync());
        var bytes1 = await Citizen.GetByteArrayAsync($"/api/certificados/{certificate.Id}/pdf");
        App.Services.GetRequiredService<IConfiguration>()["Certificates:FrontendBaseUrl"] = "https://updated-web.example.test";
        var bytes2 = await Citizen.GetByteArrayAsync($"/api/certificados/{certificate.Id}/pdf");
        Assert.Equal(bytes1, bytes2);
        Assert.Equal(certificate.PdfHash, Convert.ToHexStringLower(SHA256.HashData(bytes1)));
        Assert.Contains("/ByteRange", Encoding.Latin1.GetString(bytes1));
        using var trust = X509CertificateLoader.LoadPkcs12FromFile(App.PfxPath, null);
        Assert.True(OfflinePdfVerifier.Verify(bytes1, trust));
        var tampered = bytes1.ToArray();
        tampered[20] ^= 1;
        Assert.False(OfflinePdfVerifier.Verify(tampered, trust));
        if (Environment.GetEnvironmentVariable("AUTOCHECK_CAPTURE_PDF") is { Length: > 0 } capture)
        {
            Directory.CreateDirectory(capture);
            await File.WriteAllBytesAsync(Path.Combine(capture, "certificado-prueba.pdf"), bytes1);
            await File.WriteAllTextAsync(Path.Combine(capture, "emisor-publico.pem"), trust.ExportCertificatePem());
        }

        using var anonymous = App.CreateClient();
        var publicData = await Json(await anonymous.GetAsync($"/api/certificados/{certificate.Id}/verificacion?hash={certificate.ManifestHash}"));
        Assert.Equal(PublicCertificateFields,
            publicData.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal(HttpStatusCode.Conflict,
            (await anonymous.GetAsync($"/api/certificados/{certificate.Id}/verificacion?hash=malformado")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await anonymous.GetAsync($"/api/certificados/{Guid.NewGuid()}/verificacion")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await anonymous.GetAsync($"/api/certificados/{certificate.Id}/verificacion?hash={new string('0', 64)}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Inspector.GetAsync($"/api/certificados/{certificate.Id}/pdf")).StatusCode);
        var history = await Json(await Citizen.GetAsync($"/api/vehiculos/{VehicleId}/historial"));
        Assert.Single(history.GetProperty("items").EnumerateArray());
        await Assert.ThrowsAsync<PostgresException>(() => WithDb(db => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE autocheck.\"Inspection\" SET \"Result\"='Rechazado' WHERE \"Id\"={inspection}")));
    }

    [MongoIntegrationFact(requiresPostgres: true)]
    public async Task PA05HttpCloseProjectsExactlyOneDocumentThroughTheRealMongoAdapter()
    {
        var mongo = MongoTestConnection.Loopback();
        var hold = await Json(await Start(), HttpStatusCode.Created);
        var payment = await Webhook(hold.GetProperty("intentoId").GetGuid());
        var appointment = payment.GetProperty("citaId").GetGuid();
        await Json(await Send(Administrator, HttpMethod.Put, $"/api/citas/{appointment}/inspector", new { inspectorId = InspectorId }));
        var started = await Json(await Send(Inspector, HttpMethod.Post, "/api/inspecciones", new { citaId = appointment }, "mongo-start"), HttpStatusCode.Created);
        var id = started.GetProperty("id").GetGuid();
        var defects = new[] { new { descripcion = "Defecto sintético", severidad = "Leve", cantidad = 1, categoria = "ALUMBRADO", subcategoria = "FAROS" } };
        await Json(await Send(Inspector, HttpMethod.Put, $"/api/inspecciones/{id}/registro", new { versionEsperada = 0, defectos = defects }));
        await Json(await Send(Inspector, HttpMethod.Post, $"/api/inspecciones/{id}/cierre", new { versionEsperada = 1 }, "mongo-close"));

        var snapshot = await WithDb(db => db.Inspections.AsNoTracking().SingleAsync(x => x.Id == id));
        var filter = Builders<BsonDocument>.Filter.Eq("_id", ObjectId.Parse(snapshot.MongoId));
        await using var deliveryApp = App.WithWebHostBuilder(builder => builder
            .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?> { ["MongoDb:ConnectionString"] = mongo }))
            .ConfigureServices(services =>
            {
                services.RemoveAll<IInspectionArchive>();
                services.AddScoped<IInspectionArchive, MongoInspectionArchive>();
            }));
        var collection = deliveryApp.Services.GetRequiredService<MongoArchiveConnection>().Collection;
        try
        {
            Assert.Equal(0, await collection.CountDocumentsAsync(filter));
            await DeliverMongo(deliveryApp.Services, id);
            // Simulate delivery replay after a successful write whose acknowledgement was lost.
            await WithDb(db => db.Outbox.Where(x => x.AggregateId == id && x.Kind == "COPIA_MONGO")
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.Completed, (DateTimeOffset?)null)));
            await DeliverMongo(deliveryApp.Services, id);
            await VerifyMongoProjection(collection, filter, snapshot);
        }
        finally
        {
            await collection.DeleteOneAsync(filter);
        }
    }

    private static async Task DeliverMongo(IServiceProvider services, Guid id)
    {
        using var scope = services.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<OutboxDispatcher>();
        Assert.True(await dispatcher.DispatchOne(default, "COPIA_MONGO", id));
        var db = scope.ServiceProvider.GetRequiredService<AutoCheckDb>();
        Assert.True(await db.Outbox.AnyAsync(x => x.AggregateId == id && x.Kind == "COPIA_MONGO" && x.Completed != null && x.Attempts == 0));
    }

    private static async Task VerifyMongoProjection(IMongoCollection<BsonDocument> collection, FilterDefinition<BsonDocument> filter, Inspection inspection)
    {
        Assert.Equal(1, await collection.CountDocumentsAsync(filter));
        var document = await collection.Find(filter).SingleAsync();
        Assert.Equal(inspection.Id.ToString(), document["inspeccionId"].AsString);
        Assert.Equal(inspection.RuleVersion, document["versionReglas"].AsString);
        Assert.Equal(inspection.Result, document["resultado"].AsString);
        Assert.Equal(inspection.Minor, document["L"].AsInt32);
        Assert.Equal(inspection.Medium, document["Md"].AsInt32);
        Assert.Equal(inspection.Serious, document["G"].AsInt32);
        Assert.Equal(inspection.MaxMinor, document["M"].AsInt32);
        Assert.Equal("Defecto sintético", Assert.Single(document["defectos"].AsBsonArray)["descripcion"].AsString);
    }

    [IntegrationFact]
    public async Task PA02bExactInactivityBoundaryIsEnforcedOnREST()
    {
        App.Clock.Advance(TimeSpan.FromSeconds(3599));
        Assert.Equal(HttpStatusCode.OK, (await Citizen.GetAsync("/api/usuarios/me")).StatusCode);
        App.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Citizen.GetAsync("/api/usuarios/me")).StatusCode);
    }

    [IntegrationFact]
    public async Task UnverifiedLoginReturnsExplicitCodeAndPreservesFailureCounter()
    {
        using var anonymous = App.CreateClient();
        App.Identity.EmailUnverified = true;
        var blocked = await Json(await anonymous.PostAsJsonAsync("/api/auth/login", new { correo = "ciudadano@example.test", contrasena = "Abc12345!" }), HttpStatusCode.Forbidden);
        Assert.Equal("CORREO_NO_VERIFICADO", blocked.GetProperty("codigo").GetString());
        Assert.Equal(1, await WithDb(db => db.AccountLocks.Where(x => x.Email == "ciudadano@example.test").Select(x => x.Failures).SingleAsync()));
        Assert.True(await WithDb(db => db.Audit.AnyAsync(x => x.Operation == "LOGIN" && x.Outcome == "CORREO_NO_VERIFICADO")));
    }

    [IntegrationFact]
    public async Task PA02cFiveFailuresBlockWithoutExtendingAndUnlockAt15Minutes()
    {
        using var anonymous = App.CreateClient();
        for (var n = 0; n < 5; n++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/auth/login", new { correo = "ciudadano@example.test", contrasena = "incorrecta" })).StatusCode);
        }

        var until = await WithDb(db => db.AccountLocks.Select(x => x.LockedUntil).SingleAsync());
        App.Clock.Advance(TimeSpan.FromSeconds(899));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await anonymous.PostAsJsonAsync("/api/auth/login", new { correo = "ciudadano@example.test", contrasena = "Abc12345!" })).StatusCode);
        Assert.Equal(until, await WithDb(db => db.AccountLocks.Select(x => x.LockedUntil).SingleAsync()));
        App.Clock.Advance(TimeSpan.FromSeconds(1));
        await Json(await anonymous.PostAsJsonAsync("/api/auth/login", new { correo = "ciudadano@example.test", contrasena = "Abc12345!" }));
        Assert.Equal(0, await WithDb(db => db.AccountLocks.Select(x => x.Failures).SingleAsync()));
    }

    [IntegrationFact]
    public async Task PA11PA13PermissionsAreServerControlledAndAuditIsAppendOnly()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Citizen.GetAsync("/api/auditorias")).StatusCode); // JWT includes a spoofed admin role.
        await Json(await Start(), HttpStatusCode.Created);
        var events = await Json(await Administrator.GetAsync("/api/auditorias"));
        Assert.NotEmpty(events.GetProperty("items").EnumerateArray());
        await Assert.ThrowsAsync<PostgresException>(() => WithDb(db => db.Database.ExecuteSqlRawAsync("UPDATE autocheck.\"AuditEvent\" SET \"Outcome\"='CHANGED'")));
        Assert.Equal(HttpStatusCode.Forbidden, (await Citizen.PatchAsJsonAsync($"/api/usuarios/{InspectorId}/acceso", new { rol = "Administrador", permisos = new[] { Permissions.Users }, activo = true })).StatusCode);
    }

    [IntegrationFact]
    public async Task PA09InvalidAndUnavailableAssistancePreservesExactContractAndDeadline()
    {
        var invalid = await Json(await Citizen.PostAsJsonAsync("/api/asistencia", new { consulta = " " }), HttpStatusCode.BadRequest);
        Assert.Equal(3, invalid.EnumerateObject().Count());
        Assert.Equal("SOLICITUD_INVALIDA", invalid.GetProperty("codigo").GetString());
        Assert.Equal("NO_DETERMINADA", invalid.GetProperty("categoria").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await Citizen.PostAsJsonAsync("/api/asistencia", new { consulta = new string('a', 2001) })).StatusCode);
        Assert.Equal(0, App.Assistance.Calls);
        await Json(await Citizen.PostAsJsonAsync("/api/asistencia", new { consulta = " " + new string('a', 2000) + " " }));
        Assert.Equal(1, App.Assistance.Calls);
        App.Assistance.Mode = "error";
        var local = await Json(await Citizen.PostAsJsonAsync("/api/asistencia", new { consulta = " ¿CUÁNTO DURA UNA CITA? " }));
        Assert.Equal(3, local.EnumerateObject().Count());
        Assert.Equal("OK", local.GetProperty("codigo").GetString());
        Assert.Equal("USO_PLATAFORMA", local.GetProperty("categoria").GetString());
        Assert.Equal("Cada cita dura treinta minutos.", local.GetProperty("respuesta").GetString());
        Assert.Equal(1, App.Assistance.Calls);
        foreach (var mode in new[]
        {
            "invalid",
            "error",
            "timeout"
        }

        )
        {
            App.Assistance.Mode = mode;
            var watch = Stopwatch.StartNew();
            var result = await Json(await Citizen.PostAsJsonAsync("/api/asistencia", new { consulta = "¿Cómo reservo una cita? ¿Incluye el seguro?" }), HttpStatusCode.ServiceUnavailable);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3));
            Assert.Equal(3, result.EnumerateObject().Count());
            Assert.Equal("SERVICIO_NO_DISPONIBLE", result.GetProperty("codigo").GetString());
            Assert.Equal("NO_DETERMINADA", result.GetProperty("categoria").GetString());
            Assert.Equal("El servicio de asistencia no está disponible temporalmente. Intenta de nuevo.", result.GetProperty("respuesta").GetString());
        }
        Assert.Equal(4, App.Assistance.Calls);
    }

    [IntegrationFact]
    public async Task PA05eInducedCommitFailureLeavesNoPartialCloseOrCertificate()
    {
        var hold = await Json(await Start(), HttpStatusCode.Created);
        var paid = await Webhook(hold.GetProperty("intentoId").GetGuid());
        var appointment = paid.GetProperty("citaId").GetGuid();
        await Json(await Send(Administrator, HttpMethod.Put, $"/api/citas/{appointment}/inspector", new { inspectorId = InspectorId }));
        var started = await Json(await Send(Inspector, HttpMethod.Post, "/api/inspecciones", new { citaId = appointment }, "start"), HttpStatusCode.Created);
        var id = started.GetProperty("id").GetGuid();
        await Json(await Send(Inspector, HttpMethod.Put, $"/api/inspecciones/{id}/registro", new { versionEsperada = 0, defectos = Array.Empty<object>() }));
        await WithDb(db => db.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION autocheck.fail_close() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
            IF NEW."Entity" LIKE '%/cierre' THEN RAISE EXCEPTION 'induced failure'; END IF; RETURN NEW; END $$;
            CREATE TRIGGER fail_close BEFORE INSERT ON autocheck."AuditEvent" FOR EACH ROW EXECUTE FUNCTION autocheck.fail_close();
            """));
        var result = await Send(Inspector, HttpMethod.Post, $"/api/inspecciones/{id}/cierre", new { versionEsperada = 1 }, "failed-close");
        Assert.Equal(HttpStatusCode.InternalServerError, result.StatusCode);
        Assert.Equal("ABIERTA", await WithDb(db => db.Inspections.Select(x => x.State).SingleAsync()));
        Assert.Equal(0, await WithDb(db => db.Certificates.CountAsync()));
        Assert.Equal(0, await WithDb(db => db.Outbox.CountAsync(x => x.Kind == "COPIA_MONGO" || x.Kind == "CERTIFICADO")));
    }

    [IntegrationFact]
    public async Task PA06cOutboxRetriesPreserveCertificateIdentityAndDoNotDependOnMongo()
    {
        var hold = await Json(await Start(), HttpStatusCode.Created);
        var paid = await Webhook(hold.GetProperty("intentoId").GetGuid());
        var appointment = paid.GetProperty("citaId").GetGuid();
        await Json(await Send(Administrator, HttpMethod.Put, $"/api/citas/{appointment}/inspector", new { inspectorId = InspectorId }));
        var started = await Json(await Send(Inspector, HttpMethod.Post, "/api/inspecciones", new { citaId = appointment }, "start"), HttpStatusCode.Created);
        var id = started.GetProperty("id").GetGuid();
        await Json(await Send(Inspector, HttpMethod.Put, $"/api/inspecciones/{id}/registro", new { versionEsperada = 0, defectos = Array.Empty<object>() }));
        await Json(await Send(Inspector, HttpMethod.Post, $"/api/inspecciones/{id}/cierre", new { versionEsperada = 1 }, "close"));
        var certificateId = await WithDb(db => db.Certificates.Select(x => x.Id).SingleAsync());
        App.Archive.Fail = true;
        var config = App.Services.GetRequiredService<IConfiguration>();
        config["Certificates:FrontendBaseUrl"] = "http://web.example.test";
        for (var n = 0; n < 10; n++)
        {
            using var scope = App.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>().DispatchOne(default);
        }

        var pending = await WithDb(db => db.Certificates.AsNoTracking().SingleAsync());
        Assert.Equal(certificateId, pending.Id);
        Assert.Equal("PENDIENTE", pending.State);
        Assert.Null(pending.Pdf);
        Assert.Null(pending.PdfHash);
        Assert.True(await WithDb(db => db.Outbox.AnyAsync(x => x.Kind == "CERTIFICADO" && x.Attempts == 1 && x.Completed == null && x.FailedAt == null && x.Available > App.Clock.Now)));
        Assert.True(await WithDb(db => db.Inspections.AnyAsync(x => x.Id == id && x.State == "CERRADA" && x.Result == "Aprobado")));
        Assert.True(await WithDb(db => db.Outbox.AnyAsync(x => x.Kind == "COPIA_MONGO" && x.Attempts == 1 && x.Completed == null && x.FailedAt == null && x.Available > App.Clock.Now)));
        config["Certificates:FrontendBaseUrl"] = "https://web.example.test";
        App.Clock.Advance(TimeSpan.FromSeconds(5));
        using (var scope = App.Services.CreateScope())
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>().DispatchOne(default, "CERTIFICADO", id));
        }

        var emitted = await WithDb(db => db.Certificates.AsNoTracking().SingleAsync());
        Assert.Equal(certificateId, emitted.Id);
        Assert.Equal("EMITIDO", emitted.State);
        Assert.Equal(pending.ManifestHash, emitted.ManifestHash);
        using var trust = X509CertificateLoader.LoadPkcs12FromFile(App.PfxPath, null);
        Assert.True(OfflinePdfVerifier.Verify(emitted.Pdf!, trust));
        App.Archive.Fail = false;
        for (var n = 0; n < 5; n++)
        {
            using var scope = App.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>().DispatchOne(default);
        }

        Assert.Equal(certificateId, await WithDb(db => db.Certificates.Select(x => x.Id).SingleAsync()));
        Assert.Single(App.Archive.Documents);
        Assert.True(await WithDb(db => db.Outbox.AnyAsync(x => x.Kind == "COPIA_MONGO" && x.Completed != null)));
    }

    [IntegrationFact]
    public async Task PA06cExplicitRetryAndBackgroundIssuerFollowTheSameLockOrder()
    {
        var hold = await Json(await Start(), HttpStatusCode.Created);
        var paid = await Webhook(hold.GetProperty("intentoId").GetGuid());
        var appointment = paid.GetProperty("citaId").GetGuid();
        await Json(await Send(Administrator, HttpMethod.Put, $"/api/citas/{appointment}/inspector", new { inspectorId = InspectorId }));
        var started = await Json(await Send(Inspector, HttpMethod.Post, "/api/inspecciones", new { citaId = appointment }, "start"), HttpStatusCode.Created);
        var id = started.GetProperty("id").GetGuid();
        await Json(await Send(Inspector, HttpMethod.Put, $"/api/inspecciones/{id}/registro", new { versionEsperada = 0, defectos = Array.Empty<object>() }));
        await Json(await Send(Inspector, HttpMethod.Post, $"/api/inspecciones/{id}/cierre", new { versionEsperada = 1 }, "close"));
        using var scope = App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AutoCheckDb>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Outbox.FromSqlInterpolated($"SELECT * FROM autocheck.\"OutboxMessage\" WHERE \"Kind\"='CERTIFICADO' AND \"AggregateId\"={id} FOR UPDATE").SingleAsync();
        var retry = Send(Citizen, HttpMethod.Post, $"/api/inspecciones/{id}/certificado", new { }, "retry");
        var waiting = false;
        for (var n = 0; n < 50 && !waiting; n++)
        {
            waiting = await WithDb(d => d.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname=current_database() AND wait_event_type='Lock' AND query LIKE '%OutboxMessage%'").SingleAsync()) > 0;
            if (!waiting)
            {
                await Task.Delay(20);
            }
        }

        Assert.True(waiting, "The API retry should be waiting on the outbox row before taking the inspection lock.");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await db.LockAsync("inspection:" + id, deadline.Token);
        await scope.ServiceProvider.GetRequiredService<CertificateIssuer>().Complete(id, deadline.Token);
        await db.SaveChangesAsync(deadline.Token);
        await tx.CommitAsync(deadline.Token);
        await Json(await retry.WaitAsync(TimeSpan.FromSeconds(5)));
    }
}
