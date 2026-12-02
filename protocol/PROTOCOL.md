# BrokenMic Binary Protocol Specification (`BMIC` v1)

Shared framing used identically over **UDP** (LAN Wi-Fi, Tailscale) and **Stream Sockets** (USB ADB TCP, Bluetooth Classic RFCOMM).

## 1. Frame Header (16 bytes, Little-Endian)

| Offset | Size | Field | Description |
| :---: | :---: | :--- | :--- |
| 0 | 2 | `magic` | ASCII `"BM"` (`0x42`, `0x4D`) |
| 2 | 1 | `version` | Protocol version (`1`) |
| 3 | 1 | `type` | Message type enum (see below) |
| 4 | 2 | `flags` | Bitmask (`uint16`) |
| 6 | 2 | `seq` | Wrapping sequence number (`uint16`) |
| 8 | 4 | `timestampMs` | Sender monotonic millisecond clock (`uint32`) |
| 12 | 4 | `payloadLen` | Payload length in bytes (`uint32`, max `65536`) |

### Message Types (`type`)
| Value | Name | Direction | Payload |
| :---: | :--- | :--- | :--- |
| `1` | `HELLO` | Phone → PC | UTF-8 JSON: `{"deviceId":"...","deviceName":"...","transport":"LAN|USB|TAILSCALE|BT","codec":"OPUS|PCM16","sampleRate":48000,"channels":1,"frameMs":20,"appVersion":"1.0"}` |
| `2` | `HELLO_ACK` | PC → Phone | UTF-8 JSON: `{"accepted":true,"role":"ACTIVE|STANDBY","captureActive":false,"pcName":"...","pcId":"...","lanIp":"...","tailscaleIp":"...","udpPort":48720,"tcpPort":48721,"btMac":"..."}` |
| `3` | `AUDIO_OPUS` | Phone → PC | Raw Opus packet bytes (48 kHz mono, 20 ms frame) |
| `4` | `AUDIO_PCM` | Phone → PC | Raw PCM 16-bit signed little-endian mono samples |
| `5` | `CMD_CAPTURE` | PC → Phone | UTF-8 JSON: `{"capture":true,"role":"ACTIVE|STANDBY","reason":"Discord"}` |
| `6` | `STATUS` | Phone → PC | UTF-8 JSON: `{"state":"IDLE|STREAMING|YIELDED|MUTED|ERROR","yieldedBy":"com.facebook.orca","batteryPct":85,"encodeUs":1200,"detail":"..."}` |
| `7` | `PING` | Either | 8 bytes: sender `int64` high-res ticks/microseconds |
| `8` | `PONG` | Either | Echoes exact 8-byte payload from `PING` for true measured RTT |
| `9` | `GOODBYE` | Either | UTF-8 JSON: `{"reason":"USER_OFF|PC_SLEEP|SWITCH_TRANSPORT|OUT_OF_RANGE"}` |

### Flags (`flags`)
- `0x0001`: `FLAG_FEC` — Opus packet carries in-band FEC
- `0x0002`: `FLAG_MUTED` — Sender is muted (comfort silence)
- `0x0004`: `FLAG_YIELDED` — Phone yielded mic to another Android app
- `0x0008`: `FLAG_REMOTE` — Connected in Remote Tailscale Mode
- `0x0010`: `FLAG_PC_WANT_CAPTURE` — Set on PC→Phone 1 s `PING` whenever PC actively wants audio (self-healing Standby recovery)
- `0x0020`: `FLAG_ROLE_ACTIVE` — Set on PC→Phone 1 s `PING` when this phone is the currently active primary phone

## 2. Default Ports & UUIDs
- **LAN / Tailscale Audio & Control UDP Port:** `48720`
- **LAN Discovery UDP Broadcast Port:** `48719`
  - Phone broadcasts `"BMIC_DISCOVER_V1"` → PC replies with UTF-8 JSON containing `pcId`, `pcName`, `lanIp`, `tailscaleIp`, `udpPort`, `tcpPort`, `btMac`, `micNeeded`.
- **USB ADB Reverse TCP Port:** `48721`
- **Bluetooth Classic RFCOMM Service UUID:** `7b424d49-4300-4e45-5400-42524f4b454e`
- **Android Pre-Emptive Yield Loopback Port (LSPosed `system_server` → App):** `127.0.0.1:48799` (TCP, 15 ms connect / 35 ms read timeout)

## 3. BLE Proximity Beacon Payload (WinRT Manufacturer Data)
- **Company ID:** `0xFFFF` (Bluetooth SIG test / custom local beacon)
- **Payload (15 bytes):**
  - `[0..3]`: ASCII `"BMIC"`
  - `[4]`: Version (`1`)
  - `[5]`: Flags (`bit0 = PC_ENABLED`, `bit1 = MIC_NEEDED`, `bit2 = HAS_TAILSCALE`)
  - `[6..9]`: PC LAN IPv4 (4 raw octets)
  - `[10..11]`: PC UDP port (`uint16` little-endian)
  - `[12..14]`: 3-byte PC ID fingerprint
