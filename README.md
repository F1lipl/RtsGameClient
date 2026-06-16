# RTS Game — Unity Client Scripts

Client-side scripts for an online multiplayer RTS. These C# scripts turn a
single-player RTS into a **server-authoritative** online game that talks to a
custom C++ backend.

## Layout
- **`Assets/Scripts/Network/`** — the online layer (the focus of this work):
  - `RtsNetworkClient` — TCP client, 10-byte framed binary protocol + Protobuf.
  - `NetworkBattleSync` — applies server state (full snapshots + deltas).
  - `NetworkBattleRenderer` — instantiates/interpolates server entities, drives animation.
  - `NetworkInputController` — turns player input into server commands.
  - `OnlineRoomMenuController` / `RoomLobbyPanel` — lobby, create/join room, ready-up.
  - `Generated/Rts.cs` — generated Protobuf messages (shared schema with the backend).
- `Managers/ Units/ Buildings/ UI/ Resources/ Scriptable/` — base single-player RTS gameplay.

## Networking design
- **Server-authoritative state sync** (not lockstep): the C++ server simulates at
  20 Hz and broadcasts a full snapshot every 20 ticks plus per-tick deltas; the
  client renders and interpolates between updates.
- Client computes NavMesh paths and sends waypoints; the server walks them.
- Online vs. single-player is switched centrally (`BattleNetMode.IsOnline`).

## Backend
Authoritative C++ game server (gateway + sharded game server, Boost.Asio
coroutines, Protobuf): https://github.com/F1lipl/Game

## Credit
The single-player RTS base (art and core gameplay) is a separate open-source
project by [FloaterTS](https://github.com/FloaterTS/RTSUnityGameLicenta). The
networking layer here and the C++ backend are my own work.
