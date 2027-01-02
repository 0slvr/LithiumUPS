# LithiumUPS: Project Plan and Handoff

Lightweight Windows + Android app for people who add external lithium batteries to a UPS. Home LAN, plus read-only cloud viewing away from home.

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
- LiFePO4 + JK BMS (Bluetooth), on the phone for now, PC Bluetooth later. 24 V bank (confirmed by UPS probe).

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
- v104 (not built or tested; not compiled, no .NET or Android SDK): Settings in sections with autosave, PC and phone. Test: build both; every section in both languages; shutdown switches grey out dependents and stay saved after restart; no sideways scroll; one UPS setting; battery status with Bluetooth off. Also check the new app icon and the notification icon.
- v103 (not built or tested): phone and PC Home changes. Test: build; mains off and on; time left; tap every part of the drawing; both languages.
- v102 (not built or tested; not compiled, no .NET): PC Home responsive, Details and Settings like the phone. Test: build; Home narrow and maximized; each Details tab, Ignore; every Settings section, one UPS setting, limit dialog; both languages.
- v101 (not built or tested): PC Home drawn like the phone, with the isometric drawing. Not compiled in this session (no .NET). Test: build, both languages, resize, every tap area, Bluetooth chip, Needs review, tabs. Next: Details and Settings pages.
- v100 (not built or tested): PC Home and tabs in the phone order. Test: both languages, resize, every card and tab. Next: one Settings page.
- v99 (not built or tested): PC clipping fixes, compact Details, raw data removed. Test: menu, General, Details tabs in both languages.
- 2027-01-02: owner tested v98, all working (JBD and NUT have no hardware to test).
- 2027-01-02: v98 PC code type-checks against the real WinForms libraries (HidSharp, SerialPort and WinRT Bluetooth stubbed). Android Kotlin compiled up to v97 (not changed in v98). Neither is a release build.
- v98 (not built or tested): flat PC Home. Test: both languages, narrow window, card clicks, ECO, no UPS, no BMS.
- v97 (not built or tested): JBD on the phone, NUT client on PC. Test: JK still connects; a real JBD; a real NUT server; PC still reads the Falcon. JBD is on PC Bluetooth too. Next: UI-PLAN.md.
- 2027-01-02: owner tried v96.
- 2027-01-02: v96 checked, no code change. Android Kotlin compiles (unofficial android-35 jar, stubbed Google libraries; not a Gradle build). Windows not compiled. Next: owner builds and tests v96.
- v96 (not built or tested): phase 0 of DEVICES-PLAN.md, partly. Test: Details looks as before, Raw data on phone, Export readings on PC.
- v95 (not built or tested): fuller data path. Test: phone Bluetooth on and PC Bluetooth off, then check PC Details cells and settings; on mobile data check cells and UPS warnings.
- Interface work is postponed: see UI-PLAN.md.
- v94 (not built or tested): fixes checked against the NUT Voltronic protocol and ups-scan.txt. Test: load in ECO against the UPS screen, buzzer setting, 10 s test and cancel from the phone, UPS tab, both sliders.
- v92 (not built or tested): fuller Home details. Test: every part and card, live update, both languages.
- v91 (not built or tested): purple Bypass on Home. Test: ECO on and off, time estimate while charging.
- v90 (not built or tested): temperature colours on Home and Details (phone only; PC not changed).
- v89 (not built or tested): one cell difference limit for colours and alerts. Test: move the slider, check Home and Details.
- v88 (not built or tested): Restore defaults removed. Test: Settings ends at Battery setup on both apps.
- v87 (not built or tested): phone UI fixes from owner screenshots. Test: Home zoom, Details tabs, Settings, Arabic.
- v86 (not built or tested): Home drawing taken from owner design v5. Settings partly matched (UPS tiles open directly; check they load and that there is no flicker). Details unchanged. Test: both sliders change the alerts, stop-animation switch, cell rows on Details. Test: readings on parts, taps, more than 8 cells, no BMS, no UPS.
- v85 (not built or tested): Details and Settings restyled too (check both). Home redrawn as assets/home.html in a WebView, darker colours. Test: every tap, BT pill, no BMS, no UPS, both languages, mains cut.
- v81 (not built or tested): new phone Details (includes v80). Test: each tab, warnings, ignore, no-BMS case, Arabic.
- v80 (not built or tested): owner feedback on v79. Test: logo, Bluetooth dialog, phone Home without scrolling, PC pop-ups, wheel and finger scroll.
- v79 (not built or tested): new phone Home design. Test: taps, Bluetooth dialog, Change device, both languages. PC: wide Home, card clicks, Bluetooth chip, narrow window.
- v77 (not built or tested): charging speed on Home. Test while charging, idle and on battery.
- v76 (not built or tested): PC matches the phone layout. Test: each section and chip, both languages, narrow window.
- v75 (not built or tested): account merged into Settings. Test: sign out, sign in, UPS settings button.
- v74 (not built or tested): ignore BMS setting warnings. Test: ignore, restart the app, restore.
- v73 (not built or tested): tab order Home, Details, Account, Settings. Test each tab and "Needs review".
- v72 (not built or tested): animated card details. Test: open and close several cards, back button, long Cells list.
- v71 (not built or tested): PC Home cards open details. Test: click each card in both languages, after scrolling too.
- v70 (not built or tested): Home cards open details. Test: tap each card, both languages, and scroll over them.
- v69 (not built or tested): UPS settings update in place. Test: change one setting.
- v68 (not built or tested): false "Unnamed BMS error bit 0x00080000" warning removed. Test: All details with the BMS connected.
- v62 (not built or tested): new All details view. Test both languages, tap problems, cells and groups.
- v60 (not built or tested): PIN replaced by account sync. Test: sign in on both, open the phone at home, open UPS options and All details.
- v56 (not built or tested): native Google sign-in. release.yml needs the keystore step (added by the owner by hand). Test on both devices.
- v55 (not built or tested): Google sign-in. Owner sets the OAuth client ID and secret. Test on PC and phone with the same Google account.
- v54 (not built or tested): Firebase accounts. Owner must set the Web API key in CloudSync.cs and Cloud.kt, enable Email/Password and publish the new rules. Test: create account on PC, sign in on phone, mobile data.
- v53 (not built or tested): phone re-copies cloud settings and shows cloud problems. Test: enable remote access on PC (Save), open phone on home Wi-Fi with PIN for a few seconds, then use mobile data.
- v52 (not built or tested): cloud access (CloudSync.cs, Cloud.kt, CLOUD.md). Test: save URLs on PC, open phone at home with PIN, then on mobile data; cut mains; block Firebase to check Supabase.
- v46 (not built or tested): language choice on Windows and Android. Test switching both ways.
- v45 (not built or tested): UI fixes from a code review. Test every page in both languages.
- v44 (not built or tested): live charts on the Advanced page (Chart.cs), limit rows split. Test: both pages in Arabic and English, narrow window.
- v43 (not built or tested): in-place Arabic/English switch, RTL fixes, decoded UPS readings on the Advanced page (PC only). Test: switch language twice, check every page, send Probe output to verify the decoding.
- v42 (not built or tested): BMS info/settings frames, UPS limits/firmware, estimates, phone "All details". Verify BMS offsets against the JK app.
- v41 (not built or tested): Advanced page (AdvancedForm.cs), PC only; extra JK02_32S fields. Compare every value with the JK app and ViewPower.
- v40 (not built or tested): owner photos of an older build: white boxes, no hints, bottom cut off, uneven bar. Added Fields.cs, hints, window fits the screen. Bar: confirm which one.
- v39 (not built or tested): Arabic on Windows (Loc.cs) and Android (Tr.kt), switchable. Check every page in both languages.
- v38 (not built or tested): phone can change UPS alarm/start options (/opt, /set, PIN). Test one at a time and check in ViewPower.
- v37 (not built or tested): command allowlist, control only for PI00/PI01, 10 s test refused on battery/low, damaged replies dropped, events.csv. Test beeper, 10 s test, a power cut.
- v36 (not built or tested): control locked unless QPI replies (PI..; QS fallback for status. Test: beeper and 10 s test still work on the owner unit.
- v35 (not built or tested): Ups.cs supports Megatec/Q1 over USB HID and COM ports, any battery bank (F command). Test the USB unit first, then a serial UPS.
- v34 (not built or tested): the estimate follows the BMS when connected and learns capacity and charger power. Test: a 10+ % discharge and a charge with Bluetooth, then turn it off and compare.
- v33 (not built or tested): SocEstimator.cs estimates percentage without Bluetooth (load counting + voltage, learns capacity). Test: stay on mains until 100%, then a cut; compare with JK app.
- v32 (not built or tested): new Windows UI and Normal/ECO/Converter buttons. Test each page; mode commands not verified on the device.
- v31 (not built or tested): SourceDetector.cs estimates grid/generator. Owner: teach both sources, then check across real changeovers. Never used for shutdown or commands.
- v30 (not built or tested): owner ran v29 on the PC; it showed Bypass in amber on mains. Now shows charging. PC Bluetooth showed no data in that photo (cause unknown).
- v29 (not built or tested): auto Bluetooth discovery, charging = mains present (owner request), unified battery states, touch (PC) and mouse/keyboard (Android). Test: empty MAC with JK app closed on both devices; mains on/off at 100%.
- v26 (not built or tested): new Windows 11 style tray battery. Test: light/dark taskbar, percentage on/off; with and without BMS: mains, charging, on battery, low, fault, bypass, UPS unplugged. Bypass flag bit not verified on the device.
- v25 (not built or tested): tray merged into one icon, plus the fixes listed in CHANGELOG. Test: icon in light/dark taskbar, start with Windows after reboot, opening a second copy, phone after reboot, PC-read BMS shown on phone.
- 2026-12-31: owner tested v16 and reports it works. Older "untested" notes below are history.
- Added, **not yet built or tested**: tray, start with Windows, alerts, 1 h chart, CSV history (Documents\\LithiumUPS), beeper and 10 s test buttons (Windows only, confirmed by user), red status on phone.
- Next: test those; then pairing token, phone commands and notifications, PC discovery, JK BMS (needs model and firmware).

- v4: logo, app icons, card UI, fixed clipped buttons (untested).

- v6: PIN pairing, phone commands, UDP discovery (8766), untested. Missing: background phone notifications, JK BMS (needs model and firmware).

- v7: background phone alerts, untested. Only JK BMS (stages 4-5) and history of the optional items remain.

- v8: BMS reading (BmsReader.kt). Tested BMS: JK-BD4A24S4P hw V19H sw V19.31, 8S LFP 15Ah. Frame offsets from syssi/esphome-jk-bms docs/protocol-design-ble.md. Next: compare with JK app; then PC Bluetooth (stage 5).

- v9: v8 showed no BMS data (cause unknown); added status line on phone, new UI.

- v27 (not built or tested): English only, Windows 11 style UI (Home and Settings pages, light/dark), cell difference alert only above 0.10 V for 2 minutes.
- v28 (not built or tested): PC Bluetooth is primary; phone BLE is opt-in backup; UPS estimate (usoc, never used for alerts or shutdown); source cards on Home.

## Log
- 2027-01-01: v79 phone Home redesign.
| Date | Done | Left |
|---|---|---|
| 2026-12-31 | Plan, repo structure, release workflow, UI | build and test |
| 2026-12-31 | UPS reader, LAN server, Android viewer | build, test, rest of list |
| 2026-12-31 | v10: BMS frame assembly fix, stage-by-step status on phone (not built or tested) | user reports the status text |
| 2026-12-31 | v11: fixed Android compile error | build, report BMS status text |
| 2026-12-31 | v11 tested by owner: PC and phone show BMS data. v12: UI fixes (not built) | owner to list remaining UI issues |
| 2026-12-31 | v13: tray battery icon (not built) | build and test |
| 2026-12-31 | v14: JK BMS over PC Bluetooth (not built) | build, test with phone monitoring OFF |
| 2026-12-31 | v15: Windows battery alerts and history (not built) | build and test v12-v15 |
| 2026-12-31 | owner: tray icon works; v16 restyled it (not built) | build and test |
| 2026-12-31 | owner built and tested v16: all OK | optional items: other UPS/BMS models, laptop battery |
| 2026-12-31 | v17: read-only probe button (not built). ViewPower shows many settings; ECO mode on, capacity reads 0% | owner sends probe output, then map setting commands |
| 2026-12-31 | owner: v17 Probe crashed (STA); v18 fixes it (not built) | owner sends probe output |
| 2026-12-31 | v19: faster tray and richer tooltip (not built). Owner wants the native Windows battery (battery saver): needs nut_hid or similar driver | test v19; probe output |
| 2026-12-31 | v20: numbered, coloured tray icon (not built) | build and test v18-v20 |
| 2026-12-31 | owner sent probe: PI01, WPHVT1K0, 1000 VA, 24 V bank confirmed; QFLAG (ErsehczDpboavgfm. v21: new tray icon, darker Probe button and MAC box (not built) | build and test; owner picks which UPS settings to control |
| 2026-12-31 | v22: Windows 11 style battery tray icon, optional second icon with the number (not built) | build and test in light and dark taskbar |
| 2026-12-31 | owner asked for ViewPower settings. v23: SettingsForm.cs (QFLAG options, ECO/bypass limits), from the NUT Voltronic protocol; not built, no command verified on the device | build; test buzzer first; shutdown, deep test and battery settings need owner approval |
| 2026-12-31 | owner sent ViewPower screens and asked for all of it. v24: more options, battery count, defaults, PC shutdown rules, purchase info (not built) | build; test shutdown with 'sleep' first and UPS-off last |
| 2026-12-31 | v25: merged tray icon and fixes (not built) | build and test; verify UPS setting commands |
| 2026-12-31 | v26: Windows 11 style tray battery (not built) | build and test |
| 2026-12-31 | v27: English UI, Windows 11 layout, calmer cell alert (not built) | build and test |
| 2026-12-31 | v28: battery source priority and comparison (not built) | build, test each source |
| 2026-12-31 | v29: auto discovery, charging state, UI (not built) | build and test |
| 2026-12-31 | v31: grid/generator detection (not built) | build, teach and test |
| 2026-12-31 | v43: live language switch, RTL fixes, more UPS readings (not built) | build, test, send Probe output |
- UI refresh and smoothness changes made; not built yet (no .NET SDK here).
| 2026-12-31 | v52: Firebase + Supabase remote viewing (not built) | build and test |
| 2026-12-31 | v53: cloud pairing retry and status line (not built) | build and test |
| 2026-12-31 | v54: account sign-in for remote viewing (not built) | set API key, build and test |
| 2026-12-31 | v55: Google sign-in (not built) | set OAuth client, build and test |
| 2026-12-31 | v56: native Google sign-in (not built) | edit workflow, build and test |
| 2026-12-31 | v57: Google client values moved to secrets | edit release.yml, add secrets, build |
| 2026-12-31 | v58: Account page and sync status (not built) | build; check the status line |
| 2026-12-31 | v59: phone tabs (not built) | build and test each tab |
| 2026-12-31 | v60: account replaces typed PIN, phone UI trimmed (not built) | build and test |
| 2027-01-01 | v60: owner asked for all UPS settings on the phone (not built) | verify one setting at a time on the device |
| 2027-01-01 | v61: more BMS readings and settings, read only (not built) | compare with the JK app |
| 2027-01-01 | v62: interactive All details view (not built or tested) | build and test |
| 2027-01-01 | v68: All details ignores BMS bits 4 and 19 (not built or tested) | build, check the warning is gone |
| 2027-01-01 | v69: UPS settings update in place (not built or tested) | build and change one setting |
| 2027-01-01 | v70: tappable Home cards (not built or tested) | build, tap each card |
| 2027-01-01 | v71: clickable PC Home cards (not built or tested) | build, click each card |
| 2027-01-01 | v72: animated card details (not built or tested) | build and test |
| 2027-01-01 | v73: Account tab next to Settings (not built or tested) | build and test |
| 2027-01-01 | v74: ignore setting warnings (not built or tested) | build and test |
| 2027-01-01 | v75: account merged into Settings (not built or tested) | build and test |
| 2027-01-01 | v76: PC arranged like the phone (not built or tested) | build and test |
| 2027-01-01 | v77: charging speed on Home (not built or tested) | build and test |
| 2027-01-01 | v78: fixed Android compile error in DetailsView.kt from v74 (not built) | build |
- v86: Home drawing and banner tag from design v5.
- v87: phone UI consistency fixes.
- v88: removed Restore defaults (owner request).
- v89: cell colours follow the difference slider.
- v90: temperature colours by reading (phone).
- v91: Bypass colour, Remaining label.
- v92: more readings on tap.
- v93: larger Home drawing on the phone (not built or tested).
| 2027-01-02 | v94: load from QGS, UPS readings and battery test on phone | build and test |
