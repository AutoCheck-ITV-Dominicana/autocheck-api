// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using AutoCheck.Api.Features.Vehiculos.Common;

namespace AutoCheck.Api.Features.Vehiculos.CrearEntradaCatalogo;

public sealed class CrearEntradaCatalogoValidator : AbstractValidator<CatalogEntryInput>
{
    public CrearEntradaCatalogoValidator()
    {
        RuleFor(x => x.Tipo).Must(VehicleCatalog.Contains).WithMessage("Tipo de catálogo inválido.");
        RuleFor(x => x.Nombre).Must(ValidName).WithMessage("Indica un nombre válido para el catálogo.");
        RuleFor(x => x.MarcaId).Must((input, brand) =>
            (input.Tipo == "modelos") == brand.HasValue && brand != Guid.Empty)
            .WithMessage("Selecciona la marca si estás registrando un modelo.");
    }

    private static bool ValidName(string? value)
    {
        var name = value?.Trim() ?? "";
        if (name.Length == 0 || name.Any(char.IsSurrogate))
        {
            return false;
        }

        name = name.Normalize();
        return name.Length is >= 1 and <= 80 && VehicleCatalog.ValidName(name) && VehicleCatalog.Normalize(name).Length <= 160;
    }
}
