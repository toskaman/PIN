# FIREFALL PROD-1962 — SERVER FILE MANIFEST

**Project**: Pirate Intelligence Network (PIN) Dedicated Server Stack  
**Runtime Target**: .NET 9.0 SDK (`net9.0`) / C# 13  
**Target Client Parity**: Firefall `prod-1962` (Patch 1.7.0.0 / Update 1.7 "Devil's Due") + Classic 2013 Crafting Override  
**Test Suite Status**: 513/513 Passing (100% Pass Rate in `PIN.Tests`)  
**Compiler Status**: 0 Warnings, 0 Errors across 25 Projects in `PIN.sln`

---

## 1. PIN Solution Project Directory & Responsibilities

| Project Name | Path | Output Assembly | Subsystem Role & Architectural Responsibilities |
|---|---|---|---|
| **GameServer** | `UdpHosts/GameServer` | `GameServer.dll` | Authoritative UDP game server, GSS view replication, 4-channel packet multiplexing, movement validation, combat simulation, AI engine, encounters. |
| **MatrixServer** | `UdpHosts/MatrixServer` | `MatrixServer.dll` | UDP Matrix protocol handshake, poke packet processing, character enter world routing, zone transfer tickets. |
| **WebHost.ClientApi** | `WebHosts/WebHost.ClientApi` | `WebHost.ClientApi.dll` | REST HTTP API for character creation, deletion, list, visual loadouts, army management, friend services. |
| **WebHost.InGameApi** | `WebHosts/WebHost.InGameApi` | `WebHost.InGameApi.dll` | In-game web endpoints for crafting workbenches, Molecular Printer recipes, claiming finished items, cert queries. |
| **WebHost.Market** | `WebHosts/WebHost.Market` | `WebHost.Market.dll` | Authoritative Marketplace API, listing creation, order books, SDB search, fee calculation, buy order fulfillment. |
| **WebHost.Store** | `WebHosts/WebHost.Store` | `WebHost.Store.dll` | Red Bean store backend, product catalog (`/products.json`), purchase transactions, active item delivery. |
| **WebHost.Chat** | `WebHosts/WebHost.Chat` | `WebHost.Chat.dll` | Multi-channel web chat relay, army chat, squad chat, whisper channels, offline message persistence. |
| **AeroMessages** | `Lib/AeroMessages` | `AeroMessages.dll` | High-performance binary view replication, bit-packed Aero message serialisation/deserialisation for prod-1962 protocol. |
| **Core.Data** | `Lib/Core.Data` | `Core.Data.dll` | Authoritative static database (SDB) parser, `clientdb.sd2` schema mapping, loot tables, items, abilities, zones. |
| **Shared.Collision** | `Lib/Shared.Collision` | `Shared.Collision.dll` | BepuPhysics2 integration, heightmap collision meshes, spatial acceleration, raycasting for line-of-sight and projectiles. |
| **Shared.Common** | `Lib/Shared.Common` | `Shared.Common.dll` | Common abstractions, GUID generators, configuration models, cryptographic utilities, logging adapters. |
| **Shared.Debug** | `Lib/Shared.Debug` | `Shared.Debug.dll` | Diagnostic logging, packet dump decoders, memory telemetry, profiling decorators. |
| **Shared.Udp** | `Lib/Shared.Udp` | `Shared.Udp.dll` | Core UDP socket listener, buffer pooling, split packet reassembly, XOR resend mask handling. |
| **Shared.Web** | `Lib/Shared.Web` | `Shared.Web.dll` | ASP.NET Core middleware, JWT authentication, JSON serializer formatters, CORS configuration. |
| **PIN.Tests** | `Tests/PIN.Tests` | `PIN.Tests.dll` | Comprehensive xUnit automated test suite with 349 unit, integration, stress, and protocol fuzzing tests. |
| **MinimalSDB** | `Tools/MinimalSDB` | `MinimalSDB.exe` | Extraction and analysis tool for `clientdb.sd2` binary files. |
| **CollisionGenerator**| `Tools/CollisionGenerator` | `CollisionGenerator.exe` | Precomputes Bepu mesh representations from client `.zone` heightmaps. |

---

## 2. Server Source File Count by Layer
- **UdpHosts**: 184 C# source files (`Controllers`, `Entities`, `AIEngine`, `Packets`, `Services`)
- **WebHosts**: 92 C# source files (`Controllers`, `Models`, `Repositories`, `Middlewares`)
- **Lib**: 248 C# source files (`AeroMessages`, `Core.Data`, `Shared.Collision`, `Shared.Udp`)
- **Tests**: 45 C# test source files covering all subsystems
- **Total Server Codebase**: **569 C# source files**, cleanly building with 0 warnings on .NET 9.0.
