using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PitWall.Server.Realtime;

/// <summary>
/// Writes a double that holds a 32-bit float (most telemetry: the game sends floats)
/// with a float's shortest digits, "3059.3206" rather than "3059.320556640625". Both
/// read back as the same float, so nothing is lost; ticks get about a third smaller,
/// which the dashboard has to parse thirty times a second. Other doubles are written
/// as usual, and NaN and infinities as the named literals.
/// </summary>
internal sealed class FloatPrecisionDoubleConverter : JsonConverter<double>
{
    public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String
            ? double.Parse(reader.GetString()!, NumberStyles.Float, CultureInfo.InvariantCulture)
            : reader.GetDouble();

    public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options)
    {
        if (!double.IsFinite(value))
        {
            writer.WriteStringValue(double.IsNaN(value) ? "NaN" : value > 0 ? "Infinity" : "-Infinity");
            return;
        }
        var single = (float)value;
        if (single == value) writer.WriteNumberValue(single);
        else writer.WriteNumberValue(value);
    }
}
