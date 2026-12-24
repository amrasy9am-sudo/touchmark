using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Touchmark.Api.Platform;

/// <summary>Amounts travel as text, so no digit is lost in a browser.</summary>
public sealed class DecimalText : JsonConverter<decimal>
{
    public override decimal Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        if (r.TokenType == JsonTokenType.Number) return r.GetDecimal();
        return decimal.TryParse(r.GetString(), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var v) ? v : throw new JsonException("Not an amount");
    }
    public override void Write(Utf8JsonWriter w, decimal v, JsonSerializerOptions o) => w.WriteStringValue(v.ToString("0.00##", CultureInfo.InvariantCulture));
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = Make(new());
    public static JsonSerializerOptions Make(JsonSerializerOptions o)
    {
        o.PropertyNamingPolicy = JsonNamingPolicy.CamelCase; o.PropertyNameCaseInsensitive = true;
        o.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
        o.Converters.Add(new DecimalText());
        return o;
    }
}
