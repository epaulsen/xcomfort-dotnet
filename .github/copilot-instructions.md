# Repository testing instructions

- The local Compose lab can connect to real xComfort equipment. Treat it as
  live even when Home Assistant and MQTT run locally.
- Before each heating action, including presets, automatic mode, temperature,
  room commands, or scenes, obtain explicit user approval for the target and
  action. Start with read-only checks; treat unknown devices as read-only.
- Never store or print Bridge credentials, MQTT credentials, Home Assistant
  tokens, or unredacted logs in tracked files. Local settings and Home
  Assistant state are ignored and may contain private data.
- Use an isolated local broker for experiments; do not send test commands to
  production MQTT topics. Verify the running image matches the code under test.
- Preserve existing Compose volumes and Home Assistant configuration. Do not
  remove volumes or reset the lab as routine cleanup.
- For lab setup use `.github/skills/xcomfort-local-lab/SKILL.md`; for climate
  troubleshooting use `.github/skills/xcomfort-climate-debug/SKILL.md`.
