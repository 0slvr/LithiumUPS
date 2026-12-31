# LithiumUPS: Project Plan and Handoff

Lightweight Windows + Android app for people who add external lithium batteries to a UPS. Home LAN only.

## Resume here (any AI or new session)
1. Read this file, then `CHANGELOG.md`, then the code.
2. Owner (Slvr) writes Iraqi Arabic; reply in it, briefly.
3. Owner uploads a zip to the repo root; `.github/workflows/release.yml` unpacks, builds and releases. The zip cannot change workflows.
4. Hand back a zip (files at its root), and update Status, Log and CHANGELOG every time.

## Rules
- BMS is read-only. Never write to it.
- Never show invented or stale readings; show `—`.
- UPS commands only after verification on the real device, with confirmation and a pairing token.
- No shutdown, deep discharge test or voltage/charger setting without owner approval.
- Few dependencies, low CPU and RAM. Mark tasks done only after testing.

## Hardware
- Falcon 1kVA online UPS, USB HID `0665:5161`, on the Windows PC. Megatec/Q1 assumed.
- LiFePO4 + JK BMS (Bluetooth), on the phone for now, PC Bluetooth later. 24 V bank assumed, unconfirmed.

## Code
- `windows/Program.cs`: .NET 8 WinForms, HidSharp; polls `Q1` every 2 s; serves JSON on port 8765.
- JSON keys: `in out load freq temp batt status` (strings with units); `{}` means no data.
- `android/`: Kotlin, no libraries; user types the PC IP; polls every 2 s.
- `prototype/nut_falcon.py`: reference reader.

## Full feature list
- [x] Live UPS readings on Windows and Android (tested by owner, 2026-12-31)
- [ ] Tray icon, start with Windows, auto-discovery of the PC
- [ ] Alerts: mains lost, low battery, fault, high temperature
- [ ] History and charts
- [ ] Verified UPS settings: beeper, 10 s battery test, cancel test
- [ ] Pairing token
- [ ] JK BMS over phone BLE: cells, voltage, current, SOC, temperatures, alarms
- [ ] JK BMS over PC Bluetooth, phone as fallback
- [ ] Support other UPS and BMS models
- [ ] Optional: Windows laptop-battery integration (`elupus/nut_hid`)

## Status
- Added, **not yet built or tested**: tray, start with Windows, alerts, 1 h chart, CSV history (Documents\\LithiumUPS), beeper and 10 s test buttons (Windows only, confirmed by user), red status on phone.
- Next: test those; then pairing token, phone commands and notifications, PC discovery, JK BMS (needs model and firmware).

## Log
| Date | Done | Left |
|---|---|---|
| 2026-12-31 | Plan, repo structure, release workflow, UI | build and test |
| 2026-12-31 | UPS reader, LAN server, Android viewer | build, test, rest of list |
