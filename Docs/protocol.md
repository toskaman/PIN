# Firefall Network Protocol Specification

## 1. Matrix handshake (UDP port 25000)
All Matrix frames use **big-endian** byte order.

### Matrix header
```
[uint32: SocketID (0x00000000)] [char[4]: command type]
```

### Matrix commands
1. **POKE** (client -> server):
   - Format: `[uint32: 0x00000000] [char[4]: "POKE"] [uint16: Flags/Padding] [uint16: ProtocolVersion (e.g. 0xB968 / 47464)]`
2. **HEHE** (server -> client):
   - Format: `[uint32: 0x00000000] [char[4]: "HEHE"] [uint32: AssignedSocketID]`
3. **KISS** (client -> server):
   - Format: `[uint32: 0x00000000] [char[4]: "KISS"] [uint32: AssignedSocketID] [uint16: StreamingProtocolVersion (e.g. 0x4C5F / 19551)]`
4. **HUGG** (server -> client):
   - Format: `[uint32: 0x00000000] [char[4]: "HUGG"] [uint16: InitialSequenceStart] [uint16: GameServerPort (25001)]`
5. **ABRT** (both directions):
   - Format: `[uint32: 0x00000000] [char[4]: "ABRT"] [int32: AbortReasonCode]`

---

## 2. Game Server Socket protocol (UDP port 25001)

### 2.1 UDP packet header (big-endian)
Every packet starts with the assigned socket id:
```
[uint32: SocketID]
```
followed by one or more consecutive messages.

### 2.2 Message header (2 bytes, big-endian)
```
Bits [15..14]: channel (0=Control, 1=Matrix, 2=Reliable GSS, 3=Unreliable GSS)
Bits [13..12]: resend count (0 to 3)
Bit  [11]    : is split (1 if fragmented, 0 if complete)
Bits [10..0] : message length (size in bytes of the payload that follows)
```

### 2.3 Resends and XOR masking
On the reliable channels (1 and 2), when a packet is resent (`Resend Count > 0`), the payload after the sequence number is masked with a XOR that depends on the counter:
```csharp
byte[] xors = new byte[] { 0x00, 0xFF, 0xCC, 0xAA };
byte mask = xors[resendCount];
```

### 2.4 GSS header (channels 2 and 3, little-endian)
```
[uint8: ControllerID] [uint8[7]: EntityID (7 bytes of the GUID)] [uint8: MessageID]
```
The full 8-byte EntityId is rebuilt by putting the ControllerId back into the first byte.

---

## 3. Communication channels

| Channel | Type | Sequencing | Role |
|---|---|---|---|
| **0 - Control** | Unreliable | None | GSS/Matrix acknowledgements (acks), TimeSyncRequest/Response, MTUProbe, CloseConnection. |
| **1 - Matrix** | Reliable | uint16 big-endian | Session start, EnterZone, WelcomeToTheMatrix, shard-wide state sync. |
| **2 - Reliable GSS** | Reliable | uint16 big-endian | Entity replication, object views, inventory changes, ability activation, confirmed weapon fire. |
| **3 - Unreliable GSS** | Unreliable | uint16 big-endian | Continuous player position and orientation (`PosRotState`), projectile trajectories, audio/visual effects. |

---

## 4. Login flow

```mermaid
sequenceDiagram
    participant C as Client
    participant W as WebHost (ClientApi)
    participant M as MatrixServer (25000)
    participant G as GameServer (25001)

    C->>W: POST /api/v2/accounts/login
    W-->>C: SessionToken & AccountStatus
    C->>W: GET /api/v2/characters/list
    W-->>C: CharactersList
    Note over C: Player picks a character
    C->>W: POST /api/v1/oracle/ticket
    W-->>C: OracleTicket (MatrixUrl: "localhost:25000")

    C->>M: UDP POKE
    M-->>C: UDP HEHE (SocketID)
    C->>M: UDP KISS
    M-->>C: UDP HUGG (Port: 25001)

    C->>G: UDP Ch0 TimeSyncRequest
    G-->>C: UDP Ch0 TimeSyncResponse
    C->>G: UDP Ch1 Matrix_Login (CharacterGuid)
    G-->>C: UDP Ch1 Matrix_WelcomeToTheMatrix
    G-->>C: UDP Ch1 Matrix_EnterZone (ZoneId, Spawns)
    G-->>C: UDP Ch2 Scoped Entities & Player Character Views
    C->>G: UDP Ch2 PlayerReady
    Note over C,G: Simulation running (movement, combat, abilities)
```
