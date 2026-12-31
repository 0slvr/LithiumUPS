# Changelog

## [Unreleased]
- Project structure, plan and UPS prototype.
- UI-only Windows and Android apps; automatic unzip and release workflow.
- Live UPS readings on Windows, LAN viewer on Android (untested).
- Tray, autostart, alerts, chart, CSV history, beeper/test buttons (untested).
- New logo and icons, card-style UI on Windows and Android (untested).
- New logo: UPS linked to an external lithium battery.
- Phone: PC discovery, PIN-protected UPS commands, mains alerts while open (untested).
- Android background alerts (foreground service), untested.
- JK BMS (JK02_32S) read-only over BLE on the phone, forwarded to the PC; battery alerts. Untested.
- v9: new dashboards; phone shows BMS directly with connection status. Untested.
- v10: BMS frame header found anywhere in the stream; phone shows where the BMS connection stopped. Untested.
- v11: fixed broken line breaks inside strings in Android code (build failed). Not built locally.
- v12: UI fixes (Windows footer and chart, Android labels and buttons). Not built.
- v13: battery tray icon (percentage, charging bolt). Not built.
- v14: PC Bluetooth BMS reading (phone has priority). Not built or tested.
- v15: battery alerts and battery CSV history on Windows. Not built.
- v16: Windows 11 style tray battery icon, right-to-left chart title. Not built.
- v16 tested by the owner: works.
- v17: Windows "Probe" button: read-only UPS queries, copied to the clipboard. Not built.
- v18: fixed the Probe button crash (the app now starts in STA mode, needed for the clipboard). Not built.
- v19: tray icon reacts faster (0.5 s poll, charging bolt clears on UPS mains loss); richer tooltip. Not built.
- v20: tray icon shows the percentage, coloured by state (red under 20); one click opens the app. Not built.
- v21: new tray icon (large number with level bar), darker Probe button and MAC box. Not built.
- v22: Windows 11 style battery tray icon; "Show percentage" option adds a number icon. Not built.
- v23: UPS settings window (options and ECO/bypass limits). Not built or tested.
- v24: remaining UPS options, battery count, PC shutdown rules, purchase info and battery reminder. Not built or tested.
- v25: one tray icon with the percentage inside it (optional); single instance; quiet start with Windows; LAN server survives bad requests and the PIN lockout expires; phone shows and alerts on PC-read BMS; BMS fault alert on PC; monitoring resumes after phone reboot; history folder menu; date check. Not built or tested.
