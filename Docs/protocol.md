# Spécification Technique du Protocole Réseau Firefall

## 1. Négociation Matrix (Port UDP 25000)
Toutes les trames Matrix utilisent l'ordre des octets **Big Endian**.

### En-tête Matrix
```
[uint32: SocketID (0x00000000)] [char[4]: Type de commande]
```

### Commandes Matrix
1. **POKE** (Client -> Serveur) :
   - Format : `[uint32: 0x00000000] [char[4]: "POKE"] [uint16: Flags/Padding] [uint16: ProtocolVersion (ex: 0xB968 / 47464)]`
2. **HEHE** (Serveur -> Client) :
   - Format : `[uint32: 0x00000000] [char[4]: "HEHE"] [uint32: AssignedSocketID]`
3. **KISS** (Client -> Serveur) :
   - Format : `[uint32: 0x00000000] [char[4]: "KISS"] [uint32: AssignedSocketID] [uint16: StreamingProtocolVersion (ex: 0x4C5F / 19551)]`
4. **HUGG** (Serveur -> Client) :
   - Format : `[uint32: 0x00000000] [char[4]: "HUGG"] [uint16: InitialSequenceStart] [uint16: GameServerPort (25001)]`
5. **ABRT** (Bidirectionnel) :
   - Format : `[uint32: 0x00000000] [char[4]: "ABRT"] [int32: AbortReasonCode]`

---

## 2. Protocole Game Server Socket (Port UDP 25001)

### 2.1 En-tête de Paquet UDP (Big Endian)
Chaque paquet commence par l'identifiant de socket attribué :
```
[uint32: SocketID]
```
Suivi de 1 ou plusieurs messages consécutifs.

### 2.2 En-tête de Message (2 octets, Big Endian)
```
Bits [15..14] : Canal (0=Control, 1=Matrix, 2=Reliable GSS, 3=Unreliable GSS)
Bits [13..12] : Resend Count (0 à 3)
Bit  [11]     : Is Splitted (1 si fragmenté, 0 si complet)
Bits [10..0]  : Message Length (Taille en octets du payload suivant)
```

### 2.3 Gestion des Réémissions et Chiffrement XOR
Sur les canaux fiables (Canal 1 et 2), si le paquet est réémis (`Resend Count > 0`), le payload suivant le numéro de séquence est masqué avec un XOR dépendant du compteur :
```csharp
byte[] xors = new byte[] { 0x00, 0xFF, 0xCC, 0xAA };
byte mask = xors[resendCount];
```

### 2.4 En-tête GSS (Canal 2 et 3, Little Endian)
```
[uint8: ControllerID] [uint8[7]: EntityID (7 octets de GUID)] [uint8: MessageID]
```
L'EntityId complet est reconstitué sur 8 octets en replaçant le ControllerId dans le premier octet.

---

## 3. Canaux de Communication

| Canal | Type | Séquencement | Rôle |
|---|---|---|---|
| **0 - Control** | Non-fiable | Aucun | Acquittements GSS/Matrix (Acks), TimeSyncRequest/Response, MTUProbe, CloseConnection. |
| **1 - Matrix** | Fiable | uint16 Big Endian | Initialisation de session, EnterZone, WelcomeToTheMatrix, synchronisation d'état global du shard. |
| **2 - Reliable GSS** | Fiable | uint16 Big Endian | Réplication d'entités, vues d'objets, modifications d'inventaire, activation de compétences, tirs d'armes confirmés. |
| **3 - Unreliable GSS** | Non-fiable | uint16 Big Endian | Positions et orientations continues du joueur (`PosRotState`), trajectoires des projectiles, effets audio/visuels. |

---

## 4. Cycle d'Entrée en Jeu (Login Flow)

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
    Note over C: Joueur sélectionne un personnage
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
    Note over C,G: Simulation active (Mouvement, Combat, Aptitudes)
```
