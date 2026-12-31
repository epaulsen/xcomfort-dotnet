using System.Text.Json;
using XComfortDotNet;
using XComfortDotNet.Model;
using XComfortNet.Web;

namespace XComfortNet.Tests;

public class ClimateMqttTests
{
    private static readonly XComfortClimate Room = new(7, "Test room", 20, 45, 21, 3, 2, 2, 0, 0);
    private readonly LightMqttProtocol _topics = new("test-xcomfort");

    [Fact]
    public void ClimateControlUsesReportedStateAndSafeHeatingTopics()
    {
        var protocol = new TelemetryMqttProtocol(_topics);
        var telemetry = new XComfortTelemetry([Room], []);
        var documents = protocol.Discoveries("bridge-1", [], telemetry);
        using var document = JsonDocument.Parse(Assert.Single(documents).Value);
        var climate = document.RootElement.GetProperty("components").GetProperty("climate");
        Assert.Equal("climate", climate.GetProperty("platform").GetString());
        Assert.False(climate.GetProperty("optimistic").GetBoolean());
        Assert.False(climate.GetProperty("retain").GetBoolean());
        Assert.Equal(_topics.ClimateCommandTopic("bridge-1", 7, "temperature"),
            climate.GetProperty("temperature_command_topic").GetString());
        Assert.Equal(_topics.ClimateStateTopic("bridge-1", 7), climate.GetProperty("mode_state_topic").GetString());
        Assert.Equal(["off", "heat"], climate.GetProperty("modes").EnumerateArray().Select(value => value.GetString()));
        var automatic = document.RootElement.GetProperty("components").GetProperty("automatic");
        Assert.Equal("switch", automatic.GetProperty("platform").GetString());
        Assert.Equal(_topics.ClimateCommandTopic("bridge-1", 7, "automatic"),
            automatic.GetProperty("command_topic").GetString());
        Assert.Equal(_topics.ClimateStateTopic("bridge-1", 7), automatic.GetProperty("state_topic").GetString());
        Assert.False(automatic.GetProperty("optimistic").GetBoolean());
        Assert.False(automatic.GetProperty("retain").GetBoolean());
        Assert.Equal("all", automatic.GetProperty("availability_mode").GetString());
        Assert.Equal(3, automatic.GetProperty("availability").GetArrayLength());
        using var state = JsonDocument.Parse(Assert.Single(protocol.States("bridge-1", telemetry)).Value);
        Assert.Equal("heat", state.RootElement.GetProperty("mode").GetString());
        Assert.Equal("comfort", state.RootElement.GetProperty("preset").GetString());
        Assert.Equal(21, state.RootElement.GetProperty("setpoint").GetDouble());
        Assert.Equal("OFF", state.RootElement.GetProperty("automatic").GetString());
        Assert.True(state.RootElement.GetProperty("automatic_available").GetBoolean());
    }

    [Theory]
    [InlineData(1, 3, "ON", true)]
    [InlineData(2, 3, "OFF", true)]
    [InlineData(0, 3, null, false)]
    [InlineData(3, 3, null, false)]
    [InlineData(1, null, "ON", false)]
    [InlineData(null, 3, null, false)]
    public void AutomaticSwitchReflectsReportedStateAndRequiresKnownHeatingMode(
        int? heatingState, int? preset, string? expected, bool available)
    {
        var protocol = new TelemetryMqttProtocol(_topics);
        var telemetry = new XComfortTelemetry([Room with { HeatingState = heatingState, Preset = preset }], []);
        using var state = JsonDocument.Parse(Assert.Single(protocol.States("bridge-1", telemetry)).Value);
        Assert.Equal(expected, state.RootElement.GetProperty("automatic").GetString());
        Assert.Equal(available, state.RootElement.GetProperty("automatic_available").GetBoolean());
    }

    [Fact]
    public void DiagnosticAndMeasurementSensorsSharePhysicalDevicesWithExistingLights()
    {
        var protocol = new TelemetryMqttProtocol(_topics);
        var light = new XComfortLight(1, 4, "Light", true, false, 0, 0);
        var sensors = new[]
        {
            new XComfortSensor("comp_4_battery", "comp_4", "Device", "xComfort", "Battery", "battery", "%", "measurement", true, 75d),
            new XComfortSensor("device_1_temperature", "comp_4", "Device", "xComfort", "Temperature", "temperature", "\u00b0C", "measurement", false, null)
        };
        var telemetry = new XComfortTelemetry([], sensors);
        var documents = protocol.Discoveries("bridge-1", [light], telemetry);
        Assert.Equal(_topics.DiscoveryTopic("bridge-1", 4), Assert.Single(documents).Key);
        using var document = JsonDocument.Parse(Assert.Single(documents).Value);
        var components = document.RootElement.GetProperty("components");
        Assert.Equal(3, components.EnumerateObject().Count());
        Assert.Equal("test-xcomfort_bridge-1_1_light", components.GetProperty("light_1").GetProperty("unique_id").GetString());
        Assert.True(components.GetProperty("light_1").GetProperty("optimistic").GetBoolean());
        Assert.Equal("diagnostic", components.GetProperty("comp_4_battery").GetProperty("entity_category").GetString());
        Assert.False(components.GetProperty("device_1_temperature").TryGetProperty("entity_category", out _));
        using var state = JsonDocument.Parse(Assert.Single(protocol.States("bridge-1", telemetry)).Value);
        Assert.Equal(JsonValueKind.Null, state.RootElement.GetProperty("device_1_temperature").ValueKind);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(101)]
    public void LightDiscoveryRemovesOldPowerAndEnergyWithoutRemovingLightsOrDiagnostics(int deviceType)
    {
        var inventory = new TelemetryInventory();
        inventory.Apply(JsonSerializer.Deserialize<XComfortMessage>($$$"""
            {"type_int":300,"payload":{"devices":[{"deviceId":1,"compId":4,"devType":{{{deviceType}}},
             "usage":0,"power":0,"info":[{"text":"1109","value":"28.5"}]}],"lastItem":true}}
            """)!);
        var tracker = new EnergyTracker(Path.Combine(AppContext.BaseDirectory, $"absent-{Guid.NewGuid():N}.json"), TimeProvider.System);
        tracker.Observe("bridge-1", inventory.Snapshot, true);
        var telemetry = tracker.AppendSensors("bridge-1", inventory.Snapshot);
        Assert.DoesNotContain(telemetry.Sensors, sensor => sensor.DeviceClass is "power" or "energy");
        var light = new XComfortLight(1, 4, "Light", deviceType == 101, false, 0, 0);
        var protocol = new TelemetryMqttProtocol(_topics);
        var discoveries = protocol.Discoveries("bridge-1", [light], telemetry);
        using var normal = JsonDocument.Parse(Assert.Single(discoveries).Value);
        var components = normal.RootElement.GetProperty("components");
        Assert.True(components.TryGetProperty("light_1", out _));
        Assert.True(components.TryGetProperty("device_1_device_temperature", out _));
        Assert.False(components.TryGetProperty("device_1_power", out _));
        Assert.False(components.TryGetProperty("device_1_power_energy", out _));
        using var removal = JsonDocument.Parse(Assert.Single(
            protocol.LightPowerRemovalDiscoveries("bridge-1", [light], discoveries)).Value);
        var removals = removal.RootElement.GetProperty("components");
        foreach (var key in new[] { "device_1_power", "device_1_power_energy" })
        {
            Assert.Equal("sensor", removals.GetProperty(key).GetProperty("platform").GetString());
            Assert.Single(removals.GetProperty(key).EnumerateObject());
        }
        Assert.True(removals.TryGetProperty("light_1", out _));
        Assert.True(removals.TryGetProperty("device_1_device_temperature", out _));
    }

    [Fact]
    public void DiscoveryReconciliationExplicitlyRemovesEntitiesMissingFromReplacementDocument()
    {
        var protocol = new TelemetryMqttProtocol(_topics);
        var light = new XComfortLight(1, 4, "Light", true, false, 0, 0);
        var oldTelemetry = new XComfortTelemetry([], [
            new XComfortSensor("comp_4_battery", "comp_4", "Actuator", "xComfort", "Battery",
                "battery", "%", "measurement", true, 75d)
        ]);
        var previous = Assert.Single(protocol.Discoveries("bridge-1", [light], oldTelemetry)).Value;
        var current = Assert.Single(protocol.Discoveries("bridge-1", [light], XComfortTelemetry.Empty)).Value;

        var removal = TelemetryMqttProtocol.RemovedComponentsUpdate(previous, current);
        Assert.NotNull(removal);
        using var document = JsonDocument.Parse(removal);
        var components = document.RootElement.GetProperty("components");
        Assert.True(components.TryGetProperty("light_1", out _));
        Assert.Equal("sensor", components.GetProperty("comp_4_battery").GetProperty("platform").GetString());
        Assert.Single(components.GetProperty("comp_4_battery").EnumerateObject());
    }

    [Fact]
    public void RoomPowerRemovalWorksWithoutManifestAndKeepsClimateAndSwitch()
    {
        var protocol = new TelemetryMqttProtocol(_topics);
        var telemetry = new XComfortTelemetry([Room], [
            new XComfortSensor("room_7_temperature", "room_7", "Test room", "xComfort Room",
                "Temperature", "temperature", "\u00b0C", "measurement", false, 20d)
        ]);
        var discoveries = protocol.Discoveries("bridge-1", [], telemetry);
        using var removal = JsonDocument.Parse(Assert.Single(
            protocol.RoomPowerRemovalDiscoveries("bridge-1", telemetry, discoveries)).Value);
        var components = removal.RootElement.GetProperty("components");
        foreach (var key in new[] { "room_7_power", "room_7_power_energy" })
        {
            Assert.Equal("sensor", components.GetProperty(key).GetProperty("platform").GetString());
            Assert.Single(components.GetProperty(key).EnumerateObject());
        }
        Assert.True(components.TryGetProperty("climate", out _));
        Assert.True(components.TryGetProperty("automatic", out _));
        Assert.True(components.TryGetProperty("room_7_temperature", out _));
    }

    [Fact]
    public void RoomPowerRemovalKeepsActuatorPowerAndEstimatedEnergy()
    {
        var inventory = new TelemetryInventory();
        inventory.Apply(JsonSerializer.Deserialize<XComfortMessage>("""
            {"type_int":300,"payload":{"devices":[{"deviceId":1,"compId":4,"devType":440,"power":250}],
             "roomHeating":[{"roomId":7,"temperatureOnly":false,"state":2,"mode":3,"power":250}],
             "lastItem":true}}
            """)!);
        var tracker = new EnergyTracker(Path.Combine(AppContext.BaseDirectory, $"absent-{Guid.NewGuid():N}.json"), TimeProvider.System);
        tracker.Observe("bridge-1", inventory.Snapshot, true);
        var telemetry = tracker.AppendSensors("bridge-1", inventory.Snapshot);
        Assert.Contains(telemetry.Sensors, sensor => sensor.Key == "device_1_power");
        Assert.Contains(telemetry.Sensors, sensor => sensor.Key == "device_1_power_energy");
        Assert.DoesNotContain(telemetry.Sensors, sensor => sensor.Key is "room_7_power" or "room_7_power_energy");
    }

    [Fact]
    public async Task PublicationManifestSurvivesRestartWithDiscoveryAndStateTopics()
    {
        var path = Path.Combine(AppContext.BaseDirectory, $"mqtt-manifest-{Guid.NewGuid():N}.json");
        try
        {
            var manifest = new MqttPublicationManifest
            {
                Discoveries = new Dictionary<string, string> { ["homeassistant/device/test/config"] = "{}" },
                States = new Dictionary<string, string> { ["xcomfort2mqtt/test/state"] = "{}" }
            };
            await manifest.SaveAsync(path);

            var restored = MqttPublicationManifest.Load(path);

            Assert.Equal(manifest.Discoveries, restored.Discoveries);
            Assert.Equal(manifest.States, restored.States);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".tmp");
        }
    }

    [Fact]
    public void InvalidPublicationManifestFailsInsteadOfSilentlyForgettingRetainedTopics()
    {
        var path = Path.Combine(AppContext.BaseDirectory, $"invalid-mqtt-manifest-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{"Discoveries":null,"States":{}}""");
            Assert.Throws<InvalidDataException>(() => MqttPublicationManifest.Load(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("mode", "off")]
    [InlineData("mode", "heat")]
    [InlineData("temperature", "22.5")]
    [InlineData("preset", "eco")]
    [InlineData("automatic", "ON")]
    public void ParsesOnlyCommandsForVerifiedRooms(string kind, string value)
    {
        var protocol = new TelemetryMqttProtocol(_topics);
        var topic = _topics.ClimateCommandTopic("bridge-1", Room.RoomId, kind);
        Assert.True(protocol.TryParseCommand(topic, "bridge-1", [Room], value, false, out var roomId, out var command));
        Assert.Equal(Room.RoomId, roomId);
        Assert.NotEmpty(command!.Build(Room));
        Assert.False(protocol.TryParseCommand(topic, "bridge-1", [Room], value, true, out _, out _));
        Assert.False(protocol.TryParseCommand(topic, "another-bridge", [Room], value, false, out _, out _));
        Assert.False(protocol.TryParseCommand(topic, "bridge-1", [], value, false, out _, out _));
    }

    [Theory]
    [InlineData("mode", "cool")]
    [InlineData("temperature", "17")]
    [InlineData("temperature", "41")]
    [InlineData("temperature", "NaN")]
    [InlineData("temperature", "Infinity")]
    [InlineData("temperature", "{\"roomId\":8,\"setpoint\":22}")]
    [InlineData("preset", "boost")]
    [InlineData("automatic", "on")]
    [InlineData("automatic", "toggle")]
    public void RejectsUnsupportedOrUnsafeCommands(string kind, string value)
    {
        var protocol = new TelemetryMqttProtocol(_topics);
        Assert.False(protocol.TryParseCommand(_topics.ClimateCommandTopic("bridge-1", 7, kind),
            "bridge-1", [Room], value, false, out _, out _));
    }

    [Fact]
    public void ModeAndSetpointPayloadsMatchPythonWithoutInventingState()
    {
        var off = Assert.Single(new ClimateCommand(ClimateCommandKind.Mode, "off").Build(Room));
        Assert.Equal(new HeatingPayload(7, 0, true), off);
        var on = Assert.Single(new ClimateCommand(ClimateCommandKind.Mode, "heat").Build(Room with { HeatingState = 0 }));
        Assert.Equal(new HeatingPayload(7, 2, true), on);
        var temperature = Assert.Single(new ClimateCommand(ClimateCommandKind.Temperature, "22.5").Build(Room));
        Assert.Equal(new HeatingPayload(7, 2, false, 3, 22.501), temperature);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(off));
        Assert.False(json.RootElement.TryGetProperty("mode", out _));
        Assert.False(json.RootElement.TryGetProperty("setpoint", out _));
        Assert.Equal(7, json.RootElement.GetProperty("roomId").GetInt32());
    }

    [Theory]
    [InlineData("18", 18.001)]
    [InlineData("22.5", 22.501)]
    [InlineData("22.256", 22.261)]
    [InlineData("40", 40.001)]
    public void TemperatureSetpointUsesAppRoundingAndFractionalOffset(string value, double expected)
    {
        var payload = Assert.Single(new ClimateCommand(ClimateCommandKind.Temperature, value).Build(Room));
        Assert.Equal(expected, payload.Setpoint!.Value, 10);
        XComfortMessage message = new XComfortMessage<HeatingPayload>(Messages.SET_HEATING_STATE, payload);
        using var json = JsonDocument.Parse(message.ToUtf8Bytes());
        Assert.Equal(expected, json.RootElement.GetProperty("payload").GetProperty("setpoint").GetDouble(), 10);
    }

    [Fact]
    public void WholeDegreeSetpointIsSentWithFractionalOffset()
    {
        var room = Room with { Preset = 1 };
        var payload = Assert.Single(new ClimateCommand(ClimateCommandKind.Temperature, "8").Build(room));
        XComfortMessage message = new XComfortMessage<HeatingPayload>(Messages.SET_HEATING_STATE, payload);
        Assert.Equal("""{"type_int":353,"mc":-1,"payload":{"roomId":7,"mode":1,"state":2,"setpoint":8.001,"confirmed":false}}""",
            System.Text.Encoding.UTF8.GetString(message.ToUtf8Bytes()));
    }

    [Fact]
    public void HeatingPayloadFieldOrderMatchesBridgeProtocol()
    {
        Assert.Equal("""{"roomId":7,"mode":2,"state":2,"confirmed":false}""",
            JsonSerializer.Serialize(new HeatingPayload(7, 2, false, 2)));
        Assert.Equal("""{"roomId":7,"mode":3,"state":2,"setpoint":22.5,"confirmed":false}""",
            JsonSerializer.Serialize(new HeatingPayload(7, 2, false, 3, 22.5)));
        Assert.Equal("""{"roomId":7,"state":0,"confirmed":true}""",
            JsonSerializer.Serialize(new HeatingPayload(7, 0, true)));
    }

    [Fact]
    public void AutomaticSwitchChangesOnlyActiveRoomsWithKnownPreset()
    {
        Assert.Equal(new HeatingPayload(7, 1, false, 3),
            Assert.Single(new ClimateCommand(ClimateCommandKind.Automatic, "ON").Build(Room)));
        Assert.Equal(new HeatingPayload(7, 2, false, 3),
            Assert.Single(new ClimateCommand(ClimateCommandKind.Automatic, "OFF").Build(Room with { HeatingState = 1 })));
        Assert.Empty(new ClimateCommand(ClimateCommandKind.Automatic, "OFF").Build(Room));
        Assert.Throws<InvalidOperationException>(() =>
            new ClimateCommand(ClimateCommandKind.Automatic, "ON").Build(Room with { HeatingState = 0 }));
        Assert.Throws<InvalidOperationException>(() =>
            new ClimateCommand(ClimateCommandKind.Automatic, "OFF").Build(Room with { Preset = null }));
        Assert.Throws<InvalidOperationException>(() =>
            new ClimateCommand(ClimateCommandKind.Automatic, "OFF").Build(Room with { HeatingState = 3 }));
    }

    [Fact]
    public void PresetChangeWakesThenSwitchesToManualAndChangesPresetWithoutDefaultSetpoints()
    {
        var commands = new ClimateCommand(ClimateCommandKind.Preset, "eco").Build(Room with { HeatingState = 0 });
        Assert.Equal(new[] { new HeatingPayload(7, 2, true), new HeatingPayload(7, 2, false, 3), new HeatingPayload(7, 2, false, 2) }, commands);
        Assert.All(commands, command => Assert.Null(command.Setpoint));
        Assert.Empty(new ClimateCommand(ClimateCommandKind.Preset, "comfort").Build(Room));
        Assert.Throws<InvalidOperationException>(() => new ClimateCommand(ClimateCommandKind.Temperature, "22").Build(Room with { Preset = null }));
        Assert.Throws<InvalidOperationException>(() => new ClimateCommand(ClimateCommandKind.Preset, "eco").Build(Room with { HeatingState = 5 }));
    }
}
