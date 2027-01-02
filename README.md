<div align="center">

<img src="android/app/src/main/res/drawable/logo_ups.png" width="96" alt="LithiumUPS Logo" />

# LithiumUPS

**One dashboard for your UPS and external LiFePO4 battery — on Windows & Android.**

Stop guessing battery status or juggling two separate apps. See real cell data, power source status, and instant alerts in one lightweight hub.

<br />

<a href="https://github.com/0slvr/LithiumUPS/releases/latest">
  <img src="https://img.shields.io/github/v/release/0slvr/LithiumUPS?label=Latest&color=10b981&style=for-the-badge" alt="Latest Release" />
</a>
<a href="https://github.com/0slvr/LithiumUPS/releases/latest/download/LithiumUPS.exe">
  <img src="https://img.shields.io/badge/Windows-25_MB-0078D4?style=for-the-badge&logo=windows&logoColor=white" alt="Download Windows" />
</a>
<a href="https://github.com/0slvr/LithiumUPS/releases/latest/download/LithiumUPS.apk">
  <img src="https://img.shields.io/badge/Android-482_KB-3DDC84?style=for-the-badge&logo=android&logoColor=white" alt="Download Android" />
</a>

<br />

![C#](https://img.shields.io/badge/Windows-C%23-239120?style=flat-square)
![Kotlin](https://img.shields.io/badge/Android-Kotlin-7F52FF?style=flat-square)
![BMS](https://img.shields.io/badge/Smart_BMS-JK_%7C_JBD_BLE-0ea5e9?style=flat-square)
![NUT](https://img.shields.io/badge/UPS-NUT_Protocol-f59e0b?style=flat-square)

</div>

---

### The Problem It Solves

Swap a UPS's lead-acid batteries for an external **LiFePO4** pack and your setup becomes blind:

* **Standard UPS monitors** only guess from voltage — they can't see your BMS, cell balance, or protection faults.
* **Standard BMS apps** only show the battery — they don't know about your UPS, power source changes, or live PC status.

**LithiumUPS bridges both.** It reads your **UPS** (via NUT) and your **Smart BMS** (via Bluetooth LE) directly, giving you the full picture on your desktop and in your pocket — with zero bloat.

---

### How It Works

| Step | What Happens |
| :--- | :--- |
| **1. Connect** | Pair your **JK / JBD Smart BMS** over Bluetooth (BLE) and connect your **UPS** via **NUT**. |
| **2. Monitor** | Track live pack stats, individual cells, estimated SOC, power source detection, and charts. |
| **3. Stay Alert** | Get background alerts on Android (with boot auto-start), event logs, and optional cloud sync across devices. |

---

### Built for Daily Use

| | Windows (`LithiumUPS.exe`) | Android (`LithiumUPS.apk`) |
| :--- | :--- | :--- |
| **Stack** | Native C# desktop client | Native Kotlin companion app |
| **Size** | ~25 MB | **~482 KB** (ultra-light) |
| **Core** | BLE BMS, NUT client, live charts & PC settings | BLE BMS, bento/detail views & event history |
| **Extras** | SOC estimator, source detector & cloud sync | Background alert service, boot start & cloud sync |

> Need a quick local UPS bridge? Check out `prototype/nut_falcon.py` included in the repo.

---

### Quick Start

1. Grab **`LithiumUPS.exe`** (Windows) or **`LithiumUPS.apk`** (Android) from the **[Latest Release](https://github.com/0slvr/LithiumUPS/releases/latest)**.
2. On **Android**, allow **Bluetooth (BLE)** and keep background execution enabled so alerts keep firing.
3. Connect your BMS and/or NUT host — optionally sync both devices using **[CLOUD.md](CLOUD.md)**.

<details>
<summary><b>Build from source & documentation</b></summary>

<br />

- **Windows (`windows/`):** Open `windows/LithiumUPS.csproj` in Visual Studio or build via `dotnet build`.
- **Android (`android/`):** Open `android/` in Android Studio or build with Gradle.
- **Python prototype (`prototype/`):** Run `prototype/nut_falcon.py`.

**Project docs:** [CHANGELOG.md](CHANGELOG.md) · [CLOUD.md](CLOUD.md) · [PLAN.md](PLAN.md) · [DEVICES-PLAN.md](DEVICES-PLAN.md) · [UI-PLAN.md](UI-PLAN.md)

</details>
