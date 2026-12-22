// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

namespace AutoCheck.Api.Features.Vehiculos.Common;

public sealed class VehicleValidator(TimeProvider clock, IConfiguration configuration) : VehicleValidator<VehicleRequest>(clock, configuration);

public abstract class VehicleValidator<T> : AbstractValidator<T> where T : VehicleRequest
{
    protected VehicleValidator(TimeProvider clock, IConfiguration configuration)
    {
        RuleFor(x => x.Matricula).NotEmpty().MaximumLength(20).Matches("^[A-Za-z0-9-]+$");
        RuleFor(x => x.Vin).NotEmpty().Length(17).Matches("^[A-HJ-NPR-Za-hj-npr-z0-9]+$");
        var offset = configuration.GetValue("Vehicles:MaxFutureYearOffset", 1);
        RuleFor(x => x.Anio).GreaterThanOrEqualTo(1900).Must(year => year <= DominicanTime.Date(clock.GetUtcNow()).Year + (long)Math.Max(0, offset)).WithMessage("El año supera el máximo permitido.");
        RuleFor(x => x.ModeloId).NotEmpty();
        RuleFor(x => x.ColorId).NotEmpty();
    }
}
