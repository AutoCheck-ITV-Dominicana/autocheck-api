// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

namespace AutoCheck.Api.Features.Auth.RegistrarCiudadano;

public static class DominicanCedula
{
    public static bool IsValid(string? value)
    {
        if (value is null || !System.Text.RegularExpressions.Regex.IsMatch(value, @"\A(?:[0-9]{11}|[0-9]{3}-[0-9]{7}-[0-9])\z", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(100)))
        {
            return false;
        }

        var digits = value.Replace("-", "");
        var sum = 0;
        for (var i = 0; i < 10; i++)
        {
            var product = (digits[i] - '0') * (i % 2 + 1);
            sum += product / 10 + product % 10;
        }

        return digits != "00000000000" && (10 - sum % 10) % 10 == digits[10] - '0';
    }

    public static string Normalize(string value)
    {
        var digits = value.Replace("-", "");
        return $"{digits[..3]}-{digits[3..10]}-{digits[10]}";
    }
}
