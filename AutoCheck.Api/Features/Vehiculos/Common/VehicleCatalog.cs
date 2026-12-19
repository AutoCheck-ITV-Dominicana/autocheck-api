// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using System.Globalization;
using System.Text;

namespace AutoCheck.Api.Features.Vehiculos.Common;

internal static class VehicleCatalog
{
    internal const string LockKey = "vehicle-catalog";
    internal static bool Contains(string type) => type is "marcas" or "modelos" or "colores";

    internal static bool ValidName(string name) => name.Any(char.IsLetterOrDigit)
        && name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '.' or '/' or '+' or '(' or ')' or '&' or '\'');

    internal static string Normalize(string value)
    {
        var letters = value.Normalize(NormalizationForm.FormD)
            .Where(character => CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark);
        return string.Join(' ', new string(letters.ToArray()).ToLowerInvariant()
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    internal static Task LockForSelection(AutoCheckDb db, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock_shared(hashtextextended({LockKey}, 0))", ct);

    internal static IQueryable<VehicleDetails> WithLabels(AutoCheckDb db, IQueryable<Vehicle> vehicles) =>
        from vehicle in vehicles
        join model in db.Catalog on vehicle.ModelId equals model.Id
        join color in db.Catalog on vehicle.ColorId equals color.Id
        join parent in db.Catalog on model.ParentId equals (Guid?)parent.Id into parents
        from brand in parents.DefaultIfEmpty()
        select new VehicleDetails(vehicle, new VehicleCatalogLabels(model.ParentId, brand == null ? null : brand.Name,
            model.Name, color.Name, model.Active && brand != null && brand.Active, color.Active));

    internal sealed record VehicleDetails(Vehicle Vehicle, VehicleCatalogLabels Labels);
}
