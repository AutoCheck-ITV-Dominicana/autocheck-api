// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using Microsoft.AspNetCore.Http.HttpResults;
using AutoCheck.Api.Features.Auth.Common;
using static AutoCheck.Api.Features.Auth.Common.AuthSupport;
namespace AutoCheck.Api.Features.Auth.RegistrarCiudadano;

public sealed class Validator : AbstractValidator<RegisterRequest>
{
    public Validator()
    {
        RuleFor(x => x.Correo).NotEmpty().Must(EmailDeliverabilityValidator.IsValidSyntax).WithMessage("Indica un correo válido.");
        RuleFor(x => x.Nombre).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Cedula).Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Indica tu cédula.")
            .Must(DominicanCedula.IsValid).WithMessage("Indica una cédula dominicana válida de 11 dígitos.");
        Password(RuleFor(x => x.Contrasena));
    }
}
