import socket
import threading
import time
import hid

VID, PID = 0x0665, 0x5161
UPS_NAME = "falcon"
HOST, PORT = "0.0.0.0", 3493

# Approximate values for 24V 15Ah LiFePO4 battery
MIN_V, MAX_V = 22.0, 27.2
BATTERY_WH = 320.0
MAX_WATTS = 800.0

lock = threading.Lock()
latest = {}
latest_at = 0.0
STALE_AFTER = 10  # seconds

def snapshot():
    with lock:
        if time.monotonic() - latest_at > STALE_AFTER:
            return {}
        return dict(latest)

def read_q1(dev):
    while dev.read(64, 20):
        pass
    res = dev.write(bytes([0x00, ord("Q"), ord("1"), 0x0D, 0, 0, 0, 0, 0]))
    if res < 0:
        raise RuntimeError(f"Write failed: {dev.error()}")
    buf = bytearray()
    deadline = time.time() + 1.5
    while time.time() < deadline:
        chunk = dev.read(64, 250)
        if not chunk:
            if buf and ord("(") in buf:
                break
            continue
        for b in chunk:
            if b == 0:
                continue
            if b == 0x0D:
                return buf.decode("ascii", errors="ignore").strip()
            if 32 <= b <= 126:
                buf.append(b)
    return buf.decode("ascii", errors="ignore").strip()

def parse_q1(raw):
    idx = raw.find("(")
    if idx == -1:
        return None
    p = raw[idx + 1:].split()
    if len(p) < 8 or len(p[7]) < 8:
        return None

    in_v = float(p[0])
    fault_v = float(p[1])
    out_v = float(p[2])
    load = int(float(p[3]))
    freq = float(p[4])
    bv = float(p[5])
    batt_v = round(bv * 12, 2) if bv < 5.0 else round(bv, 2)
    temp = float(p[6])
    bits = p[7]

    status = ["OB", "DISCHRG"] if bits[0] == "1" else ["OL"]
    if bits[1] == "1":
        status.append("LB")
    if bits[2] == "1" and bits[0] == "0":
        status.append("BYPASS")
    if bits[3] == "1":
        status.append("ALARM")
    if bits[5] == "1":
        status.append("CAL")
    if bits[6] == "1":
        status.append("FSD")

    pct = max(0, min(100, round((batt_v - MIN_V) / (MAX_V - MIN_V) * 100)))
    watts = max(50.0, (load / 100.0) * MAX_WATTS)
    runtime = int((BATTERY_WH * (pct / 100.0) / watts) * 3600)

    return {
        "device.mfr": "Power Falcon",
        "device.model": "Power Falcon 1kVA",
        "device.type": "ups",
        "driver.name": "falcon_hid",
        "input.voltage": f"{in_v:.1f}",
        "input.voltage.fault": f"{fault_v:.1f}",
        "input.frequency": f"{freq:.1f}",
        "output.voltage": f"{out_v:.1f}",
        "output.frequency": f"{freq:.1f}",
        "ups.load": f"{load}",
        "ups.realpower": f"{round((load / 100.0) * MAX_WATTS)}",
        "ups.power.nominal": "1000",
        "ups.realpower.nominal": "800",
        "ups.temperature": f"{temp:.1f}",
        "ups.status": " ".join(status),
        "ups.type": "online",
        "ups.beeper.status": "enabled" if bits[7] == "1" else "disabled",
        "battery.voltage": f"{batt_v:.2f}",
        "battery.voltage.nominal": "24.0",
        "battery.charge": f"{pct}",
        "battery.charge.low": "20",
        "battery.runtime": f"{runtime}",
        "battery.type": "LiFePO4",
    }

def poll_loop():
    global latest, latest_at
    first_ok = False
    while True:
        dev = None
        try:
            dev = hid.device()
            dev.open(VID, PID)
            print("[OK] Connected to Power Falcon USB (0665:5161)")
            while True:
                raw = read_q1(dev)
                data = parse_q1(raw)
                if data:
                    with lock:
                        latest = data
                        latest_at = time.monotonic()
                    if not first_ok:
                        first_ok = True
                        print(
                            f"[LIVE] In:{data['input.voltage']}V "
                            f"Out:{data['output.voltage']}V "
                            f"Load:{data['ups.load']}% "
                            f"Batt:{data['battery.voltage']}V (~{data['battery.charge']}%) "
                            f"Status:{data['ups.status']}"
                        )
                else:
                    print(f"[WARN] Short/bad reply: {raw!r}")
                time.sleep(2)
        except Exception as e:
            print(f"[ERR] {e} -- retrying in 3s...")
            time.sleep(3)
        finally:
            if dev:
                try:
                    dev.close()
                except Exception:
                    pass

def handle_cmd(cmd):
    parts = cmd.split()
    op = parts[0].upper()

    if op == "VER":
        return "Network UPS Tools upsd 2.8.5\n", False
    if op in ("NETVER", "PROTVER"):
        return "1.3\n", False
    if op in ("USERNAME", "PASSWORD", "LOGIN"):
        return "OK\n", False
    if op == "LOGOUT":
        return "OK Goodbye\n", True
    if op == "STARTTLS":
        return "ERR FEATURE-NOT-SUPPORTED\n", False
    if op == "HELP":
        return "Commands: HELP VER NETVER GET LIST USERNAME PASSWORD LOGIN LOGOUT\n", False

    if op == "LIST" and len(parts) >= 2:
        sub = parts[1].upper()
        if sub == "UPS":
            return f'BEGIN LIST UPS\nUPS {UPS_NAME} "Power Falcon 1kVA"\nEND LIST UPS\n', False
        if len(parts) >= 3 and parts[2] != UPS_NAME:
            return "ERR UNKNOWN-UPS\n", False
        if sub == "VAR" and len(parts) >= 3:
            snap = snapshot()
            if not snap:
                return "ERR DATA-STALE\n", False
            lines = [f"BEGIN LIST VAR {UPS_NAME}"]
            for k, v in snap.items():
                lines.append(f'VAR {UPS_NAME} {k} "{v}"')
            lines.append(f"END LIST VAR {UPS_NAME}")
            return "\n".join(lines) + "\n", False
        if sub in ("CMD", "RW", "CLIENT") and len(parts) >= 3:
            return f"BEGIN LIST {sub} {UPS_NAME}\nEND LIST {sub} {UPS_NAME}\n", False
        if sub in ("ENUM", "RANGE") and len(parts) >= 4:
            return f"BEGIN LIST {sub} {UPS_NAME} {parts[3]}\nEND LIST {sub} {UPS_NAME} {parts[3]}\n", False

    if op == "GET" and len(parts) >= 3:
        sub = parts[1].upper()
        if parts[2] != UPS_NAME:
            return "ERR UNKNOWN-UPS\n", False
        if sub == "UPSDESC":
            return f'UPSDESC {UPS_NAME} "Power Falcon 1kVA"\n', False
        if sub == "NUM-LOGINS":
            return f"NUM-LOGINS {UPS_NAME} 1\n", False
        if sub == "VAR" and len(parts) >= 4:
            snap = snapshot()
            if not snap:
                return "ERR DATA-STALE\n", False
            val = snap.get(parts[3])
            if val is None:
                return "ERR VAR-NOT-SUPPORTED\n", False
            return f'VAR {UPS_NAME} {parts[3]} "{val}"\n', False
        return "ERR VAR-NOT-SUPPORTED\n", False

    return "ERR UNKNOWN-COMMAND\n", False

def handle_client(conn):
    buf = b""
    try:
        while True:
            chunk = conn.recv(1024)
            if not chunk:
                break
            buf += chunk
            while b"\n" in buf:
                line, buf = buf.split(b"\n", 1)
                cmd = line.decode("utf-8", errors="ignore").strip()
                if not cmd:
                    continue
                resp, close = handle_cmd(cmd)
                conn.sendall(resp.encode("utf-8"))
                if close:
                    return
    except Exception:
        pass
    finally:
        conn.close()

def get_ip():
    try:
        s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        s.connect(("8.8.8.8", 80))
        ip = s.getsockname()[0]
        s.close()
        return ip
    except Exception:
        return "YOUR_PC_IP"

if __name__ == "__main__":
    threading.Thread(target=poll_loop, daemon=True).start()
    srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind((HOST, PORT))
    srv.listen(16)
    print(f"[READY] NUT Server running on {get_ip()}:{PORT} (UPS: {UPS_NAME})")
    while True:
        conn, _ = srv.accept()
        threading.Thread(target=handle_client, args=(conn,), daemon=True).start()
