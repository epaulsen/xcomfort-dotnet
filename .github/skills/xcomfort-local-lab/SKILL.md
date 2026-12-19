---
name: xcomfort-local-lab
description: Set up or troubleshoot the local xComfort Docker Compose lab with Home Assistant, Mosquitto, and a real Bridge. Use for local integration testing, MQTT discovery, or connectivity.
---

# Local integration lab

Follow `.github/copilot-instructions.md` and the live-testing rules in
`docs/xcomfort2mqtt-plan.md`. Local MQTT and Home Assistant are isolated, but
the configured Bridge can control physical equipment. Obtain explicit approval
before each heating action; do not assume permissions from a previous session.

## Setup and safety

1. Inspect `compose.yaml` and `docker compose ps` before changing anything.
   Do not stop or recreate an existing service without considering other users.
2. The web service reads `src/XComfortNet.Web/appsettings.Development.json`
   through a read-only mount. It is Git-ignored and can contain credentials.
   If missing or incomplete, ask the user to configure it; never print its
   contents or put credentials in commands, logs, commits, or chat.
3. Use the existing isolated Compose broker. Its default configuration allows
   anonymous, unencrypted access and is for localhost testing only. Do not
   expose it to untrusted networks or connect experiments to production MQTT.
4. Start the existing images with `docker compose up -d --no-build`. If images
   are missing, build or obtain them as needed. Verify that the web image
   actually contains the code being tested; an existing image may be stale.
   Avoid restoring dependencies unless manifests changed or a required
   dependency is missing.
5. Check readiness with `docker compose ps`, the web health endpoint at
   `http://127.0.0.1:8080/health`, and Home Assistant at
   `http://127.0.0.1:8123/`. Home Assistant may need time to start.
   `docker compose port mqtt 1883` shows the dynamically mapped broker port.

The read-only `GET http://127.0.0.1:8080/api/devices` endpoint reports
`mqttConnected`, `bridgeConnected`, `inventoryReady`, and device/room state.
The response contains installation identifiers and names: filter and
anonymize it rather than sharing or committing the full payload.

## Testing current source

The Compose web container can be older than the checkout. To run current source
without rebuilding the image, first ensure it is safe to stop the local web
container, then run `docker compose stop xcomfort2mqtt`. Keep MQTT and Home
Assistant running. Find the broker's host port with `docker compose port mqtt
1883`, then start the app from the repository root, substituting that port:

```sh
ASPNETCORE_ENVIRONMENT=Development Mqtt__Host=127.0.0.1 Mqtt__Port='<host-port>' \
  dotnet run --no-restore --no-launch-profile --project src/XComfortNet.Web \
  --urls http://127.0.0.1:8080
```

Verify the process is responsive and connected before using it. Avoid running
two web instances against the same broker with the same MQTT client ID.
After testing, stop the temporary process and restore the previous service
state. If restoring an older image, clearly state that it does not contain the
unreleased changes.

For temporary protocol logging in that host process, prepend `env
'Logging__LogLevel__XComfortNet.Web.Mqtt=Debug'
'Logging__LogLevel__XComfortNet.Bridge=Debug'` to the launch command. Use
`env` because the category names contain dots. These logs can include private
device state; do not share or commit them without reviewing and redacting.

For MQTT diagnosis, inspect local subscriptions or use a read-only subscriber
in the broker container. Publishing to a real device or room topic is a control
action, not a read-only check. Never automate such publication without the
required target-specific approval. Logs, Home Assistant storage, and its
database may contain private state and tokens; inspect only what is needed.
Never delete volumes, reset Home Assistant, or edit its storage as cleanup.
