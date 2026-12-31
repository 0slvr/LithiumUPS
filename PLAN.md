# LithiumUPS: Project Plan

**ملخص:** تطبيق خفيف وسريع (ويندوز + أندرويد) على شبكة البيت فقط. يعرض معلومات الـUPS والبطارية لحظياً، ويغير إعدادات الـUPS المدعومة. البطارية قراءة فقط.

## Rules for any AI or developer
1. Read this whole file before changing anything.
2. **The BMS is read-only.** Never send a write or control command to it.
3. Never invent readings. Data older than 10 s is shown as stale, never as current.
4. Send a UPS command only if it is verified on this UPS; confirm in the UI first.
5. Home LAN only. No cloud, no port forwarding (owner uses remote desktop when away).
6. Keep it light: few dependencies, low idle CPU and RAM.
7. After each stage or work session, update **Status** and **Log** below, and `CHANGELOG.md`.
8. Mark a task done only after it is tested; say how.

## Facts
- UPS: Falcon 1kVA online, USB HID `0665:5161`, wired to the Windows PC.
- Protocol: Megatec/Q1 assumed (used by `nut_falcon.py`); verify on the device.
- `prototype/nut_falcon.py`: Python prototype, reads `Q1`, serves NUT on port 3493, read-only. Use as reference.
- Battery: LiFePO4 with JK BMS (Bluetooth). The prototype assumes 24V 15Ah (unconfirmed).
- Now the BMS connects to the Android phone; later directly to the PC by Bluetooth.

## Architecture
- **PC core** (C# / .NET 8): tray app, reads the UPS, receives battery data, serves a local API.
- **Android app** (Kotlin): shows data, sends UPS commands, temporarily reads the BMS over BLE and forwards it to the PC.
- **Battery source** is an interface with two implementations: `PhoneGateway` (now), `PcBluetooth` (later).
- **API:** WebSocket with JSON, updates every 1-2 s, pairing token required.

## Stages
### 1. Verify the UPS
- [ ] Run `nut_falcon.py`; compare readings with the UPS itself
- [ ] Save raw `Q1` replies on mains and on battery
- [ ] Check which commands work: beeper (`Q`), 10 s test (`T`), cancel test (`CT`)
- [ ] Check ratings queries (`F`, `I`)

### 2. Windows app
- [ ] UPS reader with reconnect and stale detection
- [ ] Live screen and tray icon
- [ ] Verified commands only, with confirmation
- [ ] History log, low-battery and fault alerts, start with Windows

### 3. Android app
- [ ] Pairing with the PC
- [ ] Live UPS screen and commands

### 4. Battery through the phone (read-only)
- [ ] Confirm JK model, hardware and firmware version
- [ ] Read cells, pack voltage, current, SOC, temperatures, alarms
- [ ] Forward to the PC; compare with the official JK app (not connected at the same time)

### 5. Battery direct to PC Bluetooth
- [ ] Implement `PcBluetooth`, keep the phone as fallback

### 6. Optional
- [ ] Show the battery in Windows as a laptop battery (evaluate `elupus/nut_hid`; needs the NUT interface and a driver)

## Do not do without the owner's approval
UPS shutdown commands, deep discharge test (`TL`), any charger or voltage setting.

## Status
- **Current stage:** 1 (not verified on the device yet)
- **Next step:** check the first release builds; UI skeleton (no data yet) is in `windows/` and `android/`
- **Blockers:** none known

## Log
| Date | Done | Left | Notes |
|---|---|---|---|
| 2026-12-31 | Plan written; prototype patched for stale data and fault flag (tested with simulated input only) | Stages 1-6 | |
