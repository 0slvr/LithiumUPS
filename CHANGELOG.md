# Changelog

## v104 (not built or tested; not compiled)
- Fix: one missed UPS read no longer restarts input source checking; PC "Full in" no longer overlaps the open panel.
- Fix: "If power cuts now" uses only a draw that lasted 30 s; earlier saved values are dropped.
- PC Bluetooth: turning it on opens the device list, and the list fills while searching.
- Fix: a failed UPS-off command no longer cancels the PC shutdown.
- Fix: phone monitoring starts again when the app opens, if it is switched on.
- Fix: a short UPS read failure keeps the outage start; a network error no longer stops PC discovery.
- Fix: outage duration is timed by the background monitoring, not when Home is next drawn.
- Fix: the draw used by "If power cuts now" is saved by the background monitoring, not only while Home is drawn.
- Settings in sections, one at a time: General, PC shutdown (PC only), UPS, Battery, Advanced.
- PC shutdown settings save by themselves (no Save button); dependent options are disabled; a line says whether automatic shutdown is on.
- Advanced: run files, purchase info, battery setup, UPS scan, NUT server, input source teaching; phone: battery setup and animation switch.
- Battery Bluetooth shows its state instead of staying on "Searching".
- Phone Home: the zoomed battery view also shows total cycled capacity.
- Home, phone and PC: four tiles always; with mains on, the fourth shows backup time from the last outage draw (mains voltage until there was one).
- PC Home: parts, numbers and cards zoom the drawing and list the readings inside, as on the phone (no popup windows).
- PC Bluetooth like the phone: on/off switch, state, and a device list to change the battery (no MAC box).
- UI check: Arabic hours/minutes and temperature order on phone Home; PC controls no longer have dark boxes on cards; gap between PC settings cards.
- New app icon: isometric UPS tower in the Home drawing style; separate white notification icon on the phone.
- PC: no sideways scroll bar, wider column, card borders. "Phone connection" status removed.

## v103 (not built or tested)
- Home: the fourth tile shows mains voltage while mains is on, so the grid stays full.
- Home: time left and banner also work from the BMS while the UPS reading is missing.
- Home, phone and PC: device names from the readings, bars follow the cell count, 50/60 Hz, empty cards hidden, UPS runtime estimate without a BMS.
- PC Home: the same changes as the phone Home; the duplicate mode badge on the battery card is removed.
- Phone Home: outage banner and duration, time left from the BMS, two larger battery readings, clearer cell and temperature tiles, outage and capacity tiles, gap badge only from 0.5 V.

## v102 (not built or tested; not compiled)
- PC Home: fits the window (two columns when wide), smooth wheel scrolling, cleaner text.
- PC Details redrawn like the phone: problems card with Ignore, UPS / Battery / BMS tabs, battery pack, cell bars, UPS and BMS drawings. Two columns when wide.
- PC Settings is one centred page like the phone: Remote access, General, Log, UPS control tiles, battery test, then the PC-only parts.
- Removed on PC: the two-minute graphs on Details (the phone has none). Windows/Chart.cs is no longer used.
- PC Details UPS tab: the phone's readings and device list in the same order (battery test, scheduled shutdown, buzzer, fault code were missing); PC-only readings follow without repeats.
- PC Details BMS tab: limits in the phone's order, model and versions under Battery as on the phone, and the "unnamed BMS error bit" warning.
- PC Settings looks like the phone: full-width sign-in fields and buttons, two language buttons, Alerts switch, low battery and cell difference sliders (used by alerts, Home and Details). "Stop animation" is not needed on PC.
- "Needs review" on PC Home now counts the same list as Details.

## v101 (not built or tested)
- PC Home redrawn to match the phone: header chips, status banner, the isometric drawing (GDI+, still dashes), charge row, battery card, four tiles, "Needs review", pill tabs.
- PC Home no longer has mode buttons (ECO / Converter stay in Settings, UPS), battery source cards, reading tabs or the hour chart. Details and Settings pages are unchanged.

## v100 (not built or tested)
- PC arranged like the phone: tabs at the bottom, Home in one column (banner, drawing, battery card, tiles: frequency, cell balance, BMS/UPS gap, temperature). PC-only parts stay below. Settings pages are not merged yet.

## v99 (not built or tested)
- Removed Raw data (phone) and Export readings, raw replies, status and error bits (PC).
- PC: "Settings" and button texts no longer cut; the General heading is no longer under the chips.
- PC Details: live readings are one compact row each (name, line, value).

## v98 (not built or tested)
- PC Home: flat mains / UPS / load / battery cards instead of the drawn cubes, phone colours, purple bypass, temperature colours. The phone is unchanged.

## v97 (not built or tested)
- Phone Bluetooth: JBD / Xiaoxiang BMS, experimental, read only (pack, cells, protections). Settings and model info are not read. PC Bluetooth too.
- PC: reads a UPS from a NUT server when none is connected (PC settings, "name@host"). Experimental, readings only.

## v96 (not built or tested)
- A reading with no listed name now still shows on phone Details and PC details (DEVICES-PLAN phase 0).
- Phone Settings: Raw data, with share. PC: Export readings to the desktop. The control key and PC address are left out.

## v95 (not built or tested; update PC and phone together)
- Phone to PC: the phone now sends cells, BMS protection settings and BMS information, not just 7 values.
- Away from home: UPS warnings, fault and mode, and BMS alarms, switches, health and cell voltages, as far as the 1000-character database limit allows.
- Phone UPS tab: input source, its last-minute figures, and the charge estimated from UPS voltage.
- UI-PLAN.md added (interface work postponed).

## v94 (not built or tested; needs the new PC program and phone app)
- Load now comes from QGS: on the owner's UPS in ECO, Q1 said 0 % while QGS said 16 %.
- Rated watts come from QMD (800 W), not volts x amps (704 W); affects estimates.
- Buzzer shows the setting (On/Off) instead of "Buzzer sounding".
- UPS warnings show names instead of codes, and appear under "Needs attention".
- Last fault is read only when the UPS reports a fault (PC and phone).
- Phone: 10-second battery test and cancel, with confirmation; a refused test says why.
- Phone: rated output and serial number on the UPS tab; new mode names in Arabic.
- Phone: the low battery and cell difference sliders now also drive the Home "low" state and the Details warning.

## v93 (not built or tested)
- UPS tab: mode, warnings, output current and frequency, DC voltage, UPS estimates, flags, model, rating and firmware (needs the new PC program).
- Phone Settings: new Log section (events recorded by monitoring) with search, filters, share and clear.
- PC UPS settings: "Scan UPS" saves the replies to read-only queries to ups-scan.txt on the desktop.
- Android: release build with R8 and resource shrinking (needs the new release.yml).
- Phone Home: larger, taller drawing.
- Phone Home: removed the "Tap any part" and "UPS • Out" line above the drawing.
- Phone: Back closes a zoomed part, then goes to the previous tab, instead of leaving the app.
- Phone Home: parts and cards work with a keyboard (Tab, Enter, Esc).
- Phone: all pages keep their width limit after rotating or resizing.

## v92 (not built or tested)
- Phone Home: tapping a part or card lists all its readings; Temperature has its own list; Back no longer covers the top line.

## v91 (not built or tested)
- Phone Home: Bypass/ECO is purple instead of the warning amber; no extra "Battery" line under Remaining.

## v90 (not built or tested)
- Phone: temperature colours follow the reading. Battery: blue below 5, green, amber from 40, red from 45 °C. MOSFET: amber 60, red 70. UPS: amber 40, red 50.

## v89 (not built or tested)
- Phone: cell colours on Home and Details follow the "Cell difference limit" slider (default 100 mV).

## v88 (not built or tested)
- Removed "Restore defaults" (phone and PC): the UPS refuses it outside Standby.
- Phone: a refused UPS change shows a clear message.

## v87 (not built or tested)
- Phone UI fixes: readings fit the drawing, "Remaining" label, softer zoom edges, no repeated status or connected message, equal cells shown green, matching headings and tabs, full-width Sign out.

## v86 (not built or tested)
- Phone Home: the 3D drawing now matches owner design v5 (readings on the parts), and the banner has a status tag.
- Phone Settings: UPS options show directly (no button), no large page title, mint General heading.
- Phone Settings: low battery and cell difference alert limits (defaults 20% and 100 mV, as before), and a switch to stop Home animation.
- Phone Details: cells are listed one per row with a voltage bar.

## v85 (not built or tested)
- New isometric Home design with real readings; darker colours on other pages.
- Details and Settings: bordered cards and pill tabs to match Home. Cells, UPS and BMS drawings redrawn in the Home style. Tapping a part on Home zooms in, as in the owner design.

## v84 (not built or tested)
- Phone: UPS options as grouped tiles; status banner and BMS title match the other cards.
- PC: cards behind every section.

## v83 (not built or tested)
- PC Details: UPS, Battery and BMS tabs; teal section headings.
- Phone: one mint for primary buttons.

## v82 (not built or tested)
- Phone Details: 3 tabs (UPS, Battery, BMS), titled cards and one row style everywhere; UPS hero card.

## v81 (not built or tested)
- Phone Details: tabs on top, 3D battery pack, cell voltages and grouped cards.

## v80 (not built or tested)
- 3D logo. Tidier Bluetooth dialog. Shorter phone Home. PC: app-styled pop-ups, own scrollbar, Home fits the window.

## v79 (built; Home seen on phone and PC)
- PC Home: wide layout with the 3D scene, charging card and four tiles.
- Press feedback on the Bluetooth chip and Home cards; dialogs match the app.
- Phone Home: 3D energy flow, new charging card and four tiles; Bluetooth chip opens its settings.
- Same colours and card corners on Details, Settings, pop-ups and the PC app (dark theme).

## v77 (not built or tested)
- Home (phone and PC) shows charging speed: W, %/h and a rough time to full.

## v76 (not built or tested)
- PC: arranged like the phone: Home, Details, Settings (Account, General, UPS, PC); Home cards, cell bars and review banner.

## v75 (not built or tested)
- Phone: account is at the top of Settings; the Account tab is gone.

## v74 (not built or tested)
- Phone: BMS setting warnings can be ignored and restored (All details).

## v73 (not built or tested)
- Phone: Account tab moved next to Settings.

## v72 (not built or tested)
- Phone: card details grow smoothly from the tapped spot; tap anywhere to close.

## v71 (not built or tested)
- PC: click a Home card to see its readings, like the phone.

## v70 (not built or tested)
- Phone: tap a Home card (gauge, mains, UPS, load, cells, temperature, remaining, tiles) to see its readings.

## v69 (not built or tested)
- Phone: UPS settings update in place after a change (no flicker or jump).

## v68 (not built or tested)
- Phone: All details no longer reports BMS bits 4 (full) and 19 (password reminder) as unnamed errors.

## v62 (not built or tested)
- Phone: turning Bluetooth on lists nearby devices, likely BMS highlighted; "Change device" picks another.
- Phone: Bluetooth switch on Home is a small chip; battery search moved to Settings.
- Phone: Bluetooth switch is a card at the top of Home; Settings has only language, alerts switch and UPS settings.
- Phone: bottom tabs are one rounded bar with a highlighted pill.
- Phone: UPS options moved to Settings behind a button; Control tab renamed Details.
- Phone and PC home: segmented gauge, energy flow and cards.
- PC: same dark/teal colours as the phone; Home has section chips and one list.
- Phone: dark/teal theme on all pages; All details uses section chips; values keep direction in Arabic.
- Phone: "All details" redesigned (DetailsView.kt): problems summary, key tiles, cell grid, folding groups.

## v61 (not built or tested)
- PC Advanced page and phone show the same BMS data: alarms, charge stage, device information and all settings. Offsets checked against syssi/esphome-jk-bms protocol-design-ble.md.
- Phone and PC read many more BMS values and settings (read only), grouped on the Control page: cells, wire resistance, temperatures, cycles, protection limits. Compare every value with the JK app.

## v60 (not built or tested)
- No PIN to type: the PC sends its control key to the signed-in account and the phone reads it. Control needs the same account on both, and still works on home Wi-Fi only.
- Phone: removed the PIN box, the "PC connection" section (IP and Find PC; the address comes from the account) and the three-source line on Home.
- PC: the PIN is no longer shown.
- Fix: the phone no longer keeps sending a refused key, which locked PC control.
- Phone: all UPS settings from the PC (16 options, ECO and bypass limits, battery count, restore defaults), each confirmed. New PC build needed.
- Phone: the Control page shows the UPS options and all details directly, without buttons.
- Phone: removed the "10-second test" and "Cancel test" buttons.

## v59 (not built or tested)
- Phone: tabs (Home, Account, Control, Settings); the account tab shows only what fits the sign-in state.

## v58 (not built or tested)
- PC: new Account page with sign-in and sync status (last sent, or why it failed).
- Phone: the account box is on the main screen and shows whether you are signed in.

## v57 (not built or tested)
- The PC Google client ID and secret come from GitHub secrets at build time.

## v56 (not built or tested)
- Google sign-in is now the normal button: browser on PC, account picker on Android (replaces the typed code). The APK is signed with a fixed key from GitHub secrets; uninstall the old app once.

## v55 (not built or tested)
- Sign in with Google on PC and phone (code typed at google.com/device).

## v54 (not built or tested)
- Remote viewing now needs an account (Firebase email and password); each user reads and writes only their own record. Supabase backup, custom cloud URLs and the /cloud pairing by PIN are removed. Setup in CLOUD.md.

## v53 (not built or tested)
- Phone: cloud settings are copied from the PC every minute while at home (before: once per app run, so enabling remote access later was missed).
- Phone: away from home, shows why there is no cloud reading.

## v52 (not built or tested)
- Away from home the phone reads a small read-only summary from Firebase (main) or Supabase (backup). Setup in CLOUD.md. Opt-in switch; optional shared project for all users (Default constants in CloudSync.cs, set).

## v46 (not built or tested)
- Language is chosen from a list (Windows) or two options (Android), instead of a switch or button.

## v45 (not built or tested)
- UI review: dark boxes in limit rows, UI stalls from IP lookup, switches for unreported options, loading text on the UPS page, wider minimum window, "Saved" resets.

## v44 (not built or tested)
- Advanced page: changing readings are drawn as 2-minute line charts.
- UPS page: each limit has its own named row (names were hidden).

## [Unreleased]
- v43 (PC): language switches without restart; right-to-left layout fixed; more UPS readings (QGS, QMD, QBV, QWS, QFS, QID). Not built or tested.
- v42: more Advanced readings, also on the phone. Not built or tested.
- v41: Advanced page with all UPS and battery readings. Not built or tested.
- v40: rounded text and number boxes, hints, window fits the screen. Not built or tested.
- v39: Arabic interface on PC and phone. Not built or tested.
- v38: UPS options on the phone. Not built or tested.
- v37: stricter safety and an event log. Not built or tested.
- v36: UPS control locked for unidentified models; QS status fallback. Not built or tested.
- v35: serial (COM) Megatec UPSes and other battery voltages. Not built or tested.
- v34: the no-Bluetooth estimate learns from the BMS. Not built or tested.
- v33: smarter battery percentage without Bluetooth. Not built or tested.
- v32: redesigned Windows UI (same rows and switches everywhere, dark scroll bar, settings inside the window), mode buttons on Home. Not built or tested.
- v31: input source estimate (grid or generator) from voltage and frequency, teachable. Not built or tested.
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
- v26: tray battery redrawn in the current Windows 11 style (solid pill, coloured level) with all states, with and without an external battery (BMS). Not built or tested.
- v27: English only; Windows 11 style window (Home and Settings, follows light/dark); cell difference alert waits for above 0.10 V for 2 minutes. Not built or tested.
- v30: ECO/bypass with mains on now shows as charging (green bolt), not amber "!" (seen on the owner's PC). Not built or tested.
- v29: battery found automatically over Bluetooth (PC and phone); charging shown whenever mains is on; same battery shapes and states on tray, PC and phone; bigger touch targets and scrolling Home page on PC; mouse and keyboard support on phone. Not built or tested.
- v28: battery source order PC Bluetooth, phone (off by default), UPS voltage estimate; sources compared on the Home page. Not built or tested.

## UI refresh (not built or tested yet)
- Smoother home page (cached fonts, repaint on scroll), no blank flash between pages, less relayout in UPS settings.
- New palette, rounded cards, navigation icons.
