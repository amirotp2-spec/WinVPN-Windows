# Win VPN — Windows Edition

This is a separate Windows desktop target. The Android project under `app/` is left intact; the Windows app is in `windows/WinVPN.Windows/`.

## Build

The supported reproducible build is GitHub Actions:

1. Push this repository to GitHub.
2. Open **Actions → Windows EXE build**.
3. Select **Run workflow** (or push a change under `windows/`).
4. Download the `WinVPN-Windows-x64` artifact.

The artifact is a ZIP containing the self-contained `WinVPN.exe`, `sing-box.exe`, and the official Wintun runtime DLL. Extract the complete ZIP; do not copy the EXE out by itself.

## TUN mode

The app requests Windows administrator privileges because TUN routing requires elevated permissions. It uses sing-box as the Windows TUN engine and Wintun as the virtual network adapter runtime. The app must be packaged with both runtime files.

## Windows protocol support in this initial port

- VLESS (TCP, WebSocket, gRPC; TLS and Reality)
- VMess (TCP, WebSocket, gRPC; TLS)
- Trojan (TCP, WebSocket, gRPC; TLS and Reality)
- Shadowsocks
- SOCKS5 and HTTP proxy links
- Plain-text and Base64 subscription lists

HTTP Upgrade and XHTTP transports are not enabled in this initial Windows target. Android-only features such as per-app VPN selection, Android notifications, and Android device ID are not part of Windows TUN and have not been represented as working features.

## Important

This is a first Windows port, not a claim of feature parity with Android. The Android app, its Gradle files, `VpnService`, and Android Xray AAR workflow remain separate and unchanged. The Windows workflow fetches upstream sing-box and Wintun release assets during CI; review and pin upstream versions/checksums before producing a public production release.
