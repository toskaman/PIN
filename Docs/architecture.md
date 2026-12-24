# Firefall Server Technical Architecture

## 1. Overview
The Firefall server system follows a distributed model that separates the HTTP/HTTPS web API, the UDP connection handshake (MatrixServer) and the game world simulation instances (GameServer).

```
                      [ Firefall Client ]
                               |
       +-----------------------+-----------------------+
       | HTTPS (4400-4411)     | UDP (25000)           | UDP (25001)
       v                       v                       v
[ WebHostManager ]      [ MatrixServer ]        [ GameServer ]
 (ClientApi, Operator,   (Handshake POKE/HEHE,   (Shard engine,
  InGame, Chat, Store)    KISS/HUGG redirect)     entities, physics,
       |                       |                  Aptitude, combat)
       +-----------+-----------+                       |
                   |                                   |
                   v                                   v
             [ Data storage ] <-------- gRPC / internal service
             (accounts, characters,
              inventories, armies)
```

## 2. Component roles

### 2.1 WebHosts (`WebHosts/`)
Run inside one unified host (`WebHostManager`) or separately:
- **OperatorApi (4400/44300)**: client configuration entry point (`firefall.ini`). Provides environment versions, host redirections and server configuration.
- **ClientApi (4402/44302)**: main API for authentication (`/api/v2/accounts/login`), the character list (`/api/v2/characters/list`), character creation/deletion, the Oracle ticket (`/api/v1/oracle/ticket`) and army/clan metadata.
- **InGameApi (4403/44303)**: large in-game data, detailed battleframe information, crafting workbenches and profiles.
- **WebAsset (4401/44301)**: virtual textures (`.vtex`), audio asset streams and static data.
- **Chat (4407/44307)**, **Store (4406/44306)**, **Market (4410/44310)**: trading and communication services.

### 2.2 MatrixServer (`UdpHosts/MatrixServer/`)
- Listens on UDP port 25000.
- Big-endian binary protocol with 4-character packets:
  1. `POKE` (client): socket allocation request, protocol version check.
  2. `HEHE` (server): assigns a unique `SocketID`.
  3. `KISS` (client): GSS streaming version negotiation.
  4. `HUGG` (server): sends the GameServer port (25001) and the initial sequence number.
  5. `ABRT`: connection close or abort.

### 2.3 GameServer (`UdpHosts/GameServer/`)
- Core of the world simulation and real-time replication.
- Built around a `Shard` that runs one geographic zone:
  - **Network threads**: `ListenThread` (UDP receive), `ServerRunThread` (BufferBlock dequeue), `SendThread` (outgoing).
  - **Network channels**:
    - Channel 0: `Control` (acks, TimeSyncRequest/Response, CloseConnection).
    - Channel 1: `Matrix` (EnterZone, WelcomeToTheMatrix, MatrixStatus).
    - Channel 2: `Reliable GSS` (reliable messages, entity views, commands, events).
    - Channel 3: `Unreliable GSS` (movement stream, pose updates, visual effects).
  - **Entity manager (`EntityManager`)**: life cycle, spatial visibility (scoping) and view replication (`ObserverView`, `BaseController`, etc.).
  - **Physics engine (`PhysicsEngine`)**: uses `BepuPhysics2` to load static collision (`.gtzone`, terrain mesh, HKX models) and run ballistic raycasts.
  - **Aptitude engine (`Aptitude/AbilitySystem`)**: interprets the ability and status effect graphs defined in the SDB `apt::*` tables.
  - **AI engine (`AIEngine`)**: 4 Hz creature decision loop, tactical behaviour and firing trajectories.
  - **Encounter system (`EncounterManager`)**: dynamic events, LGV races, thumper extractors and assault waves.
