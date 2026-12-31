using System.Text.Json.Serialization;

namespace XComfortDotNet;

public enum ClimateCommandKind { Mode, Temperature, Preset, Automatic }

public sealed record ClimateCommand(ClimateCommandKind Kind, string Value)
{
    public IReadOnlyList<HeatingPayload> Build(XComfortClimate room)
    {
        if (Kind == ClimateCommandKind.Mode)
        {
            return Value switch
            {
                "off" => [new(room.RoomId, 0, true)],
                "heat" => [new(room.RoomId, room.LastHeatingState, true)],
                _ => throw new ArgumentException("Only off and heat are supported.")
            };
        }
        if (room.Preset is not (1 or 2 or 3) || room.HeatingState is not (0 or 1 or 2))
            throw new InvalidOperationException("Heating preset and state must be known before changing settings.");
        if (Kind == ClimateCommandKind.Automatic)
        {
            var state = Value switch { "ON" => 1, "OFF" => 2, _ => throw new ArgumentException("Unsupported automatic mode.") };
            if (room.HeatingState == 0)
                throw new InvalidOperationException("Heating must be on before changing automatic mode.");
            return state == room.HeatingState ? [] : [new(room.RoomId, state, false, room.Preset)];
        }
        if (Kind == ClimateCommandKind.Temperature)
        {
            if (!double.TryParse(Value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var temperature) ||
                !double.IsFinite(temperature) || temperature < room.MinTemperature || temperature > room.MaxTemperature)
                throw new ArgumentOutOfRangeException(nameof(Value), "Temperature is outside the current preset's allowed range.");
            // Match the xComfort app's setpoint encoding.
            var setpoint = Math.Floor(temperature * 100 + 0.5) / 100 + 0.001;
            return [new(room.RoomId, room.HeatingState.Value, false, room.Preset, setpoint)];
        }
        if (Kind != ClimateCommandKind.Preset) throw new ArgumentException("Unsupported climate command.");
        var preset = Value switch { "Frost Protection" => 1, "eco" => 2, "comfort" => 3, _ => throw new ArgumentException("Unsupported preset.") };
        if (preset == room.Preset) return [];
        var commands = new List<HeatingPayload>();
        if (room.HeatingState == 0) commands.Add(new(room.RoomId, room.LastHeatingState, true));
        commands.Add(new(room.RoomId, 2, false, room.Preset));
        commands.Add(new(room.RoomId, 2, false, preset));
        return commands;
    }
}

// The Bridge accepts heating commands when fields follow the app's order.
public sealed record HeatingPayload(
    [property: JsonPropertyName("roomId"), JsonPropertyOrder(1)] int RoomId,
    [property: JsonPropertyName("state"), JsonPropertyOrder(3)] int State,
    [property: JsonPropertyName("confirmed"), JsonPropertyOrder(5)] bool Confirmed,
    [property: JsonPropertyName("mode"), JsonPropertyOrder(2), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Mode = null,
    [property: JsonPropertyName("setpoint"), JsonPropertyOrder(4), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Setpoint = null);
