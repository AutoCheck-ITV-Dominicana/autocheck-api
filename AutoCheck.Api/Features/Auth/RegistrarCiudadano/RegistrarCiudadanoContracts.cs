// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using System.Text.Json.Serialization;
using AutoCheck.Api.Features.Auth.Common;
using static AutoCheck.Api.Features.Auth.Common.AuthSupport;
namespace AutoCheck.Api.Features.Auth.RegistrarCiudadano;

[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record RegisterRequest(
    string Correo,
    string Contrasena,
    string Nombre,
    [property: System.ComponentModel.DataAnnotations.Required]
    [property: System.ComponentModel.DataAnnotations.StringLength(13, MinimumLength = 11)]
    [property: System.ComponentModel.DataAnnotations.RegularExpression("^(?:[0-9]{11}|[0-9]{3}-[0-9]{7}-[0-9])$")]
    [property: JsonConverter(typeof(CedulaInputConverter))]
    string Cedula)
{
    public override string ToString() => "RegisterRequest [REDACTADO]";
}

public sealed record RegistrationResponse(Guid UsuarioId, string Estado);

internal sealed class CedulaInputConverter : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return reader.GetString();
        }

        reader.Skip();
        return null;
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}
