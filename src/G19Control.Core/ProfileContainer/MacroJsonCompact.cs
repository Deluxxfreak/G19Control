using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using G19Control.Core.Macros;

namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Compact macro serialization for the profile super-JSON. A recorded macro easily contains
/// thousands of steps; writing every default field would multiply its size and can push the whole
/// container past the 64 KiB onboard limit. Only fields that differ from the model defaults are
/// written. Deserialization uses the normal model defaults, so the result is identical.
/// </summary>
internal static class MacroJsonCompact
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new MacroStepConverter() },
    };

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static JsonObject ToNode(MacroLibrary library) =>
        JsonSerializer.SerializeToNode(library, WriteOptions) as JsonObject ?? [];

    private sealed class MacroStepConverter : JsonConverter<MacroStep>
    {
        public override MacroStep Read(
            ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            return document.RootElement.Deserialize<MacroStep>(ReadOptions) ?? new MacroStep();
        }

        public override void Write(Utf8JsonWriter writer, MacroStep value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteNumber("Type", (int)value.Type);

            switch (value.Type)
            {
                case MacroStepType.Key:
                case MacroStepType.KeyDown:
                case MacroStepType.KeyUp:
                case MacroStepType.Comment:
                    WriteString(writer, "Keys", value.Keys);
                    if (value.HoldMs != 0)
                        writer.WriteNumber("HoldMs", value.HoldMs);
                    break;

                case MacroStepType.MouseMove:
                    writer.WriteNumber("X", value.X);
                    writer.WriteNumber("Y", value.Y);
                    break;

                case MacroStepType.MouseButton:
                case MacroStepType.MouseButtonDown:
                case MacroStepType.MouseButtonUp:
                    if (value.Button != MouseButtonKind.Left)
                        writer.WriteNumber("Button", (int)value.Button);
                    break;

                case MacroStepType.MouseWheel:
                    if (value.WheelDelta != 120)
                        writer.WriteNumber("WheelDelta", value.WheelDelta);
                    break;

                case MacroStepType.Delay:
                    if (value.DelayMs != 250)
                        writer.WriteNumber("DelayMs", value.DelayMs);
                    break;

                case MacroStepType.Launch:
                    WriteString(writer, "Target", value.Target);
                    WriteString(writer, "Arguments", value.Arguments);
                    break;

                case MacroStepType.WaitWindow:
                    WriteString(writer, "Match", value.Match);
                    WriteTimeout(writer, value.TimeoutMs);
                    break;

                case MacroStepType.WaitColor:
                case MacroStepType.IfColor:
                    WriteRegion(writer, value);
                    WriteString(writer, "Color", value.Color);
                    if (value.Tolerance != 10)
                        writer.WriteNumber("Tolerance", value.Tolerance);
                    WriteTimeout(writer, value.TimeoutMs);
                    if (value.Inverted)
                        writer.WriteBoolean("Inverted", true);
                    break;
            }

            WriteSteps(writer, "Then", value.Then);
            WriteSteps(writer, "Else", value.Else);

            writer.WriteEndObject();
        }

        private static void WriteRegion(Utf8JsonWriter writer, MacroStep value)
        {
            writer.WriteNumber("X", value.X);
            writer.WriteNumber("Y", value.Y);
            if (value.Width > 1)
                writer.WriteNumber("Width", value.Width);
            if (value.Height > 1)
                writer.WriteNumber("Height", value.Height);
        }

        private static void WriteTimeout(Utf8JsonWriter writer, int timeoutMs)
        {
            if (timeoutMs != 5000)
                writer.WriteNumber("TimeoutMs", timeoutMs);
        }

        private static void WriteString(Utf8JsonWriter writer, string name, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                writer.WriteString(name, value);
        }

        private void WriteSteps(Utf8JsonWriter writer, string name, List<MacroStep> steps)
        {
            if (steps.Count == 0)
                return;

            writer.WritePropertyName(name);
            writer.WriteStartArray();
            foreach (var step in steps)
                Write(writer, step, WriteOptions);
            writer.WriteEndArray();
        }
    }
}
