"""Optional read-only MultiQuest LAN sampler. Python 3.9+, standard library only."""
import argparse
from concurrent.futures import ThreadPoolExecutor
from http.client import HTTPConnection, HTTPException
from ipaddress import IPv4Address, IPv4Network
import json
from pathlib import Path
import re
import secrets
import time

ALLOWED = tuple(map(IPv4Network, ("10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "127.0.0.0/8")))
INTERVAL = 10
MAX_BODY = 256 * 1024
MANUAL = ("MANUAL_STOP", "APP_STOP", "STOP_ALL", "UI_DISABLED")


def read_targets(raw):
    if not isinstance(raw, list) or not 1 <= len(raw) <= 16:
        raise ValueError("Expected a JSON list of 1 to 16 approved targets")
    targets, ids, addresses = [], set(), set()
    for row in raw:
        if not isinstance(row, dict) or set(row) - {"ip", "port", "deviceId"}:
            raise ValueError("Invalid target fields")
        host, port, key = row.get("ip"), row.get("port", 18080), row.get("deviceId")
        if not isinstance(host, str) or not re.fullmatch(r"[0-9.]{7,15}", host):
            raise ValueError("Use a private IPv4 literal")
        ip = IPv4Address(host)
        if str(ip) != host or not any(ip in net for net in ALLOWED):
            raise ValueError("Only private LAN and loopback IPv4 addresses are allowed")
        if type(port) is not int or not 1 <= port <= 65535:
            raise ValueError("Invalid port")
        if not isinstance(key, str) or not re.fullmatch("[0-9A-Fa-f]{16}", key):
            raise ValueError("Each target needs its own 16-digit hexadecimal deviceId")
        key = key.upper()
        if key in {"0" * 16, "B2097CDCF576C50C"} or key in ids or (host, port) in addresses:
            raise ValueError("Reserved or repeated identity or endpoint")
        ids.add(key)
        addresses.add((host, port))
        targets.append((host, port, key))
    return targets


def integer(value, upper=2**53 - 1):
    if type(value) is int and 0 <= value <= upper:
        return value
    return None


def project(raw, expected, identified=False):
    """Project only approved fields from an identity-matched status."""
    if not isinstance(raw, dict) or raw.get("ok") is not True:
        return {"error": "invalid"}
    actual = raw.get("deviceId")
    if not isinstance(actual, str) or actual.upper() != expected or raw.get("deviceIdAvailable") is not True:
        return {"error": "identity"}
    status = raw.get("chargingStatus")
    power = raw.get("powerSampleValid") is True and integer(raw.get("powerSampleAgeMs"), 30000) is not None
    battery = raw.get("batterySampleValid") is True and integer(raw.get("batterySampleAgeMs"), 30000) is not None
    pause = raw.get("autoCapturePause")
    stopped = None
    if isinstance(pause, dict):
        reason = pause.get("reason")
        if pause.get("paused") is False:
            stopped = False
        elif (pause.get("paused") is True and pause.get("indefinite") is True
              and isinstance(reason, str) and any(code in reason.upper() for code in MANUAL)):
            stopped = True
    state = raw.get("streamState")
    data = {
        "battery": integer(raw.get("battery"), 100) if battery else None,
        "batteryTick": integer(raw.get("batterySampleAtElapsedMs")) if battery else None,
        "supply": ("drain" if raw.get("isCharging") is False and status == "Discharging"
                   else "charge" if raw.get("isCharging") is True or status in ("Charging", "Full")
                   else "unknown"),
        "uptime": integer(raw.get("deviceUptimeMs")),
        "interactive": raw.get("interactive") if power and type(raw.get("interactive")) is bool else None,
        "idle": raw.get("deviceIdle") if power and type(raw.get("deviceIdle")) is bool else None,
        "stopped": stopped,
        "state": state if state in ("RUNNING", "IDLE", "STOPPED", "STARTING", "STOPPING", "ERROR") else None,
        "gen": integer(raw.get("streamGeneration")),
        "frames": integer(raw.get("encodedFrameCount")),
        "age": integer(raw.get("frameAgeMs")),
        "clients": integer(raw.get("rtspClientCount")),
        "manager": raw.get("managerConnected") if type(raw.get("managerConnected")) is bool else None
    }


    lesson = raw.get("lastApp")
    since = integer(raw.get("lessonActiveSinceMs"))
    if (isinstance(lesson, dict) and lesson.get("appOpen") is True
            and since is not None and data["uptime"] is not None and since <= data["uptime"]):
        package = lesson.get("packageName")
        if isinstance(package, str) and re.fullmatch(r"com\.StoryWing\.[A-Za-z0-9_.]{1,90}", package):
            data.update(lesson=package, lessonSince=since)

    if identified:
        sn = raw.get("serial")
        sn = sn.strip().upper() if isinstance(sn, str) else ""
        if (not re.fullmatch(r"[A-Z0-9][A-Z0-9_-]{3,63}", sn) or sn==expected
                or re.fullmatch(r"UNKNOWN.*|TEMP|TEMPORARY|NONE|NULL|MQSIM.*|EMULATOR-.*|0+", sn)):
            sn = None
        cleared = raw.get("deviceNameExplicitlyCleared") is True
        name = raw.get("deviceName")
        name = name.strip() if isinstance(name, str) else ""
        if (cleared or raw.get("deviceNameSource") != "custom" or not name or len(name)>64
                or not name.isprintable() or name.upper()==expected or name.upper().startswith("QUEST3_")
                or re.fullmatch(r"(?:[0-9]+\.){3}[0-9]+", name)):
            name = None
        data.update(deviceId=expected, serial=sn, agentId=name, agentIdCleared=cleared)
    return data


def sample(target, identified=False):
    host, port, expected = target
    conn = HTTPConnection(host, port, timeout=1.5)
    try:
        # No redirects, proxy, cookies, manager heartbeat header or device command.
        conn.request("GET", "/status", headers={"Connection": "close", "Accept": "application/json"})
        with conn.getresponse() as response:
            if response.status != 200:
                return {"error": "http"}
            data = response.read(MAX_BODY + 1)
            if len(data) > MAX_BODY:
                return {"error": "size"}
            return project(json.loads(data.decode("utf-8")), expected, identified)
    except (OSError, HTTPException):
        return {"error": "unreachable"}
    except (ValueError, RecursionError):
        return {"error": "invalid"}
    finally:
        conn.close()


def record(targets, out, minutes, clock=time.monotonic, wait=time.sleep, poll=sample):
    run = secrets.token_hex(8)
    duration = minutes * 60
    start = clock()
    due = 0
    quarantined = set()
    with ThreadPoolExecutor(max_workers=min(4, len(targets))) as pool:
        while due <= duration:
            wait(max(0, start + due - clock()))
            t = round(clock() - start, 3)
            pending = {i: pool.submit(poll, target) for i, target in enumerate(targets) if i not in quarantined}
            samples = []
            for i in range(len(targets)):
                data = pending[i].result() if i in pending else {"error": "identity"}
                if data.get("error") == "identity":
                    quarantined.add(i)
                samples.append(dict(slot=i + 1, **data))
            row = {"Format": "MQ-Field-1", "Run": run, "Seconds": t,
                   "Interval": INTERVAL, "Devices": samples}
            out.write(json.dumps(row, separators=(",", ":")) + "\n")
            out.flush()
            errors = sum("error" in d for d in samples)
            print(f"{t:7.1f}s   status {len(samples)-errors}/{len(samples)}   identity hold {len(quarantined)}",
                  flush=True)
            if t >= duration:
                break
            due = min(duration, max(due + INTERVAL, int((clock() - start) // INTERVAL + 1) * INTERVAL))


def main():
    parser = argparse.ArgumentParser(description="Query approved MultiQuest targets with GET /status only.")
    parser.add_argument("targets", type=Path)
    parser.add_argument("output", nargs="?", type=Path)
    parser.add_argument("--validate-only", action="store_true", help="Check local input, no network or output")
    parser.add_argument("--minutes", type=int, default=100)
    parser.add_argument("--approved", action="store_true", help="I have approval to sample these devices.")
    parser.add_argument("--anonymous", action="store_true", help="Exclude stable, management and serial IDs")
    args = parser.parse_args()
    if args.validate_only and (args.output or args.approved):
        parser.error("--validate-only cannot be combined with a recording")
    if not args.validate_only and (not args.approved or not 1 <= args.minutes <= 240
                                   or not args.output or args.output.suffix.lower() != ".jsonl"):
        parser.error("Check --approved, duration (1..240) and a new .jsonl output path")
    try:
        targets = read_targets(json.loads(args.targets.read_text(encoding="utf-8-sig")))
        if args.validate_only:
            print(f"Checked {len(targets)} target(s) locally. No device request sent.")
            return 0
        with args.output.open("x", encoding="utf-8") as out:
            print("Identifiers excluded" if args.anonymous else "Internal log includes device IDs, serials and Agent IDs")
            record(targets, out, args.minutes, poll=lambda target: sample(target, not args.anonymous))
    except KeyboardInterrupt:
        print("Stopped. Completed rows were preserved.")
        return 130
    except (OSError, ValueError, RecursionError) as error:
        parser.error(f"{type(error).__name__}: check target JSON, permissions and unused output filename")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
