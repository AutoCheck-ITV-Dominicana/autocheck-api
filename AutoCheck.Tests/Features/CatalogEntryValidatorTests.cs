// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using AutoCheck.Api.Features.Vehiculos.CrearEntradaCatalogo;

namespace AutoCheck.Tests.Features;

public sealed class CatalogEntryValidatorTests
{
    [Theory]
    [InlineData(53, true)]
    [InlineData(54, false)]
    public async Task ValidatesNormalizedKeyLength(int repetitions, bool expected)
    {
        var input = new CatalogEntryInput("marcas", new string('\uAC01', repetitions), null);
        var result = await new CrearEntradaCatalogoValidator().ValidateAsync(input);
        Assert.Equal(expected, result.IsValid);
    }
}
