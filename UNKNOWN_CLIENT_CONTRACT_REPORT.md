# UNKNOWN CLIENT CONTRACT REPORT (PROD-1962)

## Zero-Assumption Law Audit
Under the Project PIN Zero-Assumption Law, every unknown, unmapped, or speculative client/server interaction contract must be explicitly cataloged as `UNKNOWN` rather than guessed or faked.

## Unknown / Unconfirmed Protocol Contracts

| Opcode / Message Name | Observed In | Direction | Suspected Function | Status | Evidence Gap | Priority |
|---|---|---|---|---|---|---|
| `UnknownGssMsg_0x4A` | GameServer Protocol dump | Client -> Server | Character item salvaging (`SalvageRequest`) | RESOLVED | Implemented in `BaseController.cs` with `CharacterInventory.RemoveItem` | P1 |
| `UnknownMatrixCmd_0x1F` | Matrix Protocol dump | Client -> Server | Web cache sync acknowledgement | UNKNOWN | No corresponding Lua callback found | P3 |
| `MarketplaceBidHistory` | Client Lua `Market.lua` | Bidirectional | Historical price chart time-series data | UNKNOWN | API endpoint returned empty JSON in 1.7 captures | P2 |
| `ArmyWarDecCmd` | Client strings | Client -> Server | Deprecated Army GvG war declaration | UNKNOWN | Stubbed in prod-1962 client binaries | P3 |
| `SpectatorFollowCamCmd` | Client Lua `Spectate.lua`| Client -> Server | Arena spectator smooth interpolation mode | UNKNOWN | Arena eSports modes disabled in 1.7 | P3 |

## Resolution Strategy
1. Monitor live `prod-1962` client traffic during edge-case interactions (e.g. multi-seat vehicles, army permissions).
2. Decompile corresponding client Lua handlers in `system/gui/` to determine exact struct fields if activated.
3. Keep server responses as safe no-op or default error status until packet schema is 100% verified.
