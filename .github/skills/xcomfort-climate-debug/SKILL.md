---
name: xcomfort-climate-debug
description: Diagnose xComfort climate preset, automatic/manual, MQTT discovery, or duplicate sensor issues using the local lab. Use for heating protocol troubleshooting.
---

# Climate and MQTT troubleshooting

Read `.github/skills/xcomfort-local-lab/SKILL.md` first. The Bridge may control
real heating even when the broker is local. Obtain explicit approval before
each heating action, including changing mode, preset, setpoint, or a scene.
Identify the exact approved room and action first; never assume a previous
session's authorization. Save the original state and restore it only with
approval for that restoration.

## Diagnose without controlling heating

1. Check the web service's connection and room inventory via `/api/devices`.
   Check Home Assistant's entity state and attributes, and compare its MQTT
   discovery and room state topics with
   `src/XComfortNet.Web/TelemetryMqttProtocol.cs`.
2. The default command topic is
   `xcomfort2mqtt/<bridge>/room/<room>/<command>/set`; the state topic ends in
   `/room/<room>/state`. The prefix is configurable. Subscribe read-only to
   the isolated broker; do not publish commands during observation. A missing
   log does not prove a command was not sent: check the running image,
   subscriptions, broker, and log level.
3. If necessary, enable `XComfortNet.Web.Mqtt` and `XComfortNet.Bridge` debug
   categories temporarily. Configure only the local test service, avoid
   exposing sensitive payloads, and restore the prior logging configuration.
   See the README's debug logging section. A protocol ACK confirms receipt,
   not that the room changed.
4. Compare the sent command with Bridge-reported updates, `/api/devices`, and
   Home Assistant state. Climate and automatic switch states are
   non-optimistic; they do not change until the Bridge reports new state.
   Room state `1` means automatic, `2` manual, and `0` off. Automatic mode may
   immediately apply the configured heating program's preset and setpoint.

## Protocol and regression checks

- The Bridge has been observed to require the app's heating payload field
  order: `roomId`, `mode`, `state`, `setpoint`, `confirmed`; omit absent
  optional fields. Preserve `HeatingPayload` serialization order and its
  regression test when changing commands.
- `automatic` switch `ON` selects automatic and `OFF` selects manual. It is
  unavailable when heating is off or its current mode/preset is unknown; it
  must not turn heating on implicitly.
- Room power remains available for climate action calculation but is not
  published as a duplicate room power or estimated-energy sensor. Preserve
  actuator power and estimated energy. Obsolete room components need explicit
  MQTT discovery removal, including when a publication manifest is missing.
- Use focused tests in `ClimateMqttTests`, `TelemetryInventoryTests`, and
  `EnergyTrackerTests`. For a live test, send only the approved action to the
  approved room, then verify Bridge and Home Assistant state independently.
  Inform the user of the final physical state and any remaining uncertainty.

Run the focused automated tests from the repository root:

```sh
dotnet test test/XComfortNet.Tests/XComfortNet.Tests.csproj --no-restore \
  --filter 'FullyQualifiedName~ClimateMqttTests|FullyQualifiedName~TelemetryInventoryTests|FullyQualifiedName~EnergyTrackerTests' \
  --verbosity quiet
```
