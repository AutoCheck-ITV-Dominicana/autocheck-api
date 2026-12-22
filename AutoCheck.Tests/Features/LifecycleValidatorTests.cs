// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using FluentValidation;
using Microsoft.Extensions.Configuration;
using Register = AutoCheck.Api.Features.Auth.RegistrarCiudadano;
using Profile = AutoCheck.Api.Features.Usuarios.ActualizarPerfil;
using Vehicle = AutoCheck.Api.Features.Vehiculos.Common;
namespace AutoCheck.Tests.Features;

public sealed class LifecycleValidatorTests
{
    [Theory]
    [InlineData("Abc1234")]
    [InlineData("abcdefgh")]
    [InlineData("12345678")]
    [InlineData("Abc12345")]
    [InlineData("abc12345!")]
    [InlineData("ABC12345!")]
    [InlineData("Abcdefgh!")]
    public async Task RegistrationRejectsInvalidPasswords(string password)
    {
        var result = await new Register.Validator().ValidateAsync(new Register.RegisterRequest("nuevo@example.test", password, "Ana", "900-0000001-9"));
        Assert.False(result.IsValid);
    }
    [Fact]
    public async Task VehicleYearUsesDominicanDateAndConfiguredOffset()
    {
        var clock = new AutoCheck.Tests.Integration.ControlledClock { Now = new DateTimeOffset(2027, 1, 1, 2, 0, 0, TimeSpan.Zero) };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection().Build();
        var request = new Vehicle.VehicleRequest("A123", "1HGCM82633A004352", 2028, Guid.NewGuid(), Guid.NewGuid());
        Assert.Contains((await new Vehicle.VehicleValidator(clock, configuration).ValidateAsync(request)).Errors, x => x.PropertyName == "Anio");
        configuration["Vehicles:MaxFutureYearOffset"] = "2";
        Assert.True((await new Vehicle.VehicleValidator(clock, configuration).ValidateAsync(request)).IsValid);
    }

    [Theory]
    [InlineData("900-0000001-9", true)]
    [InlineData("90000000019", true)]
    [InlineData("900-0000001-0", false)]
    [InlineData(" 90000000019", false)]
    [InlineData("00000000000", false)]
    public void DominicanCedulaValidatesChecksum(string value, bool expected) =>
        Assert.Equal(expected, Register.DominicanCedula.IsValid(value));

    [Theory]
    [InlineData("user@example.test", true)]
    [InlineData("user @example.test", false)]
    [InlineData("user@example", false)]
    public void EmailSyntaxRejectsInvalidAddresses(string email, bool expected) =>
        Assert.Equal(expected, AutoCheck.Api.Features.Auth.Common.EmailDeliverabilityValidator.IsValidSyntax(email));

    [Fact]
    public async Task ProfileRejectsExplicitNonPositiveVersion()
    {
        var result = await new Profile.Validator().ValidateAsync(new Profile.ProfileRequest("Ana", "", 0));
        Assert.Contains(result.Errors, x => x.PropertyName == "Version");
    }
    [Fact]
    public async Task VehicleRejectsInvalidVin()
    {
        var result = await new Vehicle.VehicleValidator(TimeProvider.System, new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build()).ValidateAsync(new Vehicle.VehicleRequest("A123", "INVALID", 2020, Guid.NewGuid(), Guid.NewGuid()));
        Assert.Contains(result.Errors, x => x.PropertyName == "Vin");
    }
}
