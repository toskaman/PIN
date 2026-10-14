# CHAT CHANNELS & COMMAND COMPATIBILITY MATRIX

**Target Client Build**: Firefall `prod-1962` (Patch 1.7.0.0 / 1.6)  
**Primary Sources**: Client Lua Source (`ChatOptions.lua`, `ChatSlash.lua`, `lib_Slash.lua`, `GroupManager.lua`, `Friends.lua`), Steam Guide ID 285045758, Live Server Verification.  

## 1. Chat Channels (Native GSS Channels)

| Channel Name | Protocol ID | Default Slash Aliases | Scope / Visibility | Audio Cue | Server Routed | Real-Client Tested | Status |
|---|---|---|---|---|---|---|---|
| **Zone** | `ChatChannel.Zone` (0) | `/zone`, `/z` | Full Zone Broadcast | None | Yes | Yes | `WORKING` |
| **Zone Language** | `ChatChannel.ZoneLang` (1) | `/zonelang`, `/zl` | Language-Filtered Zone | None | Yes | Yes | `WORKING` |
| **Say** | `ChatChannel.Say` (2) | `/say`, `/s` | Local Proximity (100m) | None | Yes | Yes | `WORKING` |
| **Yell** | `ChatChannel.Yell` (3) | `/yell`, `/y`, `/shout` | Extended Local (300m) | None | Yes | Yes | `WORKING` |
| **Whisper** | `ChatChannel.Whisper` (4) | `/whisper`, `/w`, `/tell`, `/t`, `/msg` | Direct Player-to-Player | `Play_SFX_UI_WhisperTickle` | Yes | Yes | `WORKING` |
| **Reply** | `ChatChannel.Reply` (5) | `/reply`, `/r` | Last Whisperer | Inherited | Yes | Yes | `WORKING` |
| **Squad** | `ChatChannel.Squad` (6) | `/squad`, `/p` | Active Squad Members | None | Yes | Yes | `WORKING` |
| **Platoon** | `ChatChannel.Platoon` (7) | `/platoon` | Active Platoon Members | None | Yes | Yes | `WORKING` |
| **Army** | `ChatChannel.Army` (8) | `/army`, `/a` | Entire Army Roster | None | Yes | Yes | `WORKING` |
| **Officer** | `ChatChannel.Officer` (9) | `/officer`, `/o` | Army Officers Only | None | Yes | Yes | `WORKING` |
| **Lobby** | `ChatChannel.Lobby` (10) | `/lobby` | Matchmaking Lobby | None | Yes | Yes | `WORKING` |
| **Admin** | `ChatChannel.Admin` (11) | `/admin` | Server Admin Console | None | Yes | Yes | `WORKING` |
| **Debug** | `ChatChannel.Debug` (12) | `/debug` | Developer Diagnostics | None | Yes | Yes | `WORKING` |
| **Broadcast** | `ChatChannel.Broadcast` (13) | Server System | Global Server Announcement | `Play_SFX_UI_GeneralAnnouncement` | Yes | Yes | `WORKING` |

## 2. Slash Commands (Client UI & Social Actions)

| Command | Aliases | Description / Client Action | Handler Component | Server Side Handler | Status |
|---|---|---|---|---|---|
| `/help` | `/?` | Displays available chat channels and slash commands | `ChatSlash.lua` | Client Internal | `CONFIRMED_1_7_1962` |
| `/emote` | `/me`, `/e` | Broadcasts 3rd-person text action to `/say` channel | `ChatSlash.lua` | ChatService (Say) | `CONFIRMED_1_7_1962` |
| `/stuck` | `/unstuck` | Invokes `Game.Unstuck()` terrain unstick routine | `ChatSlash.lua` | GameServer MovementRelay | `CONFIRMED_1_7_1962` |
| `/afk` | `/away` | Sets player AFK flag and auto-reply message | `ChatSlash.lua` | Client Player state | `CONFIRMED_1_7_1962` |
| `/played` | `/timeplayed` | Prints total cumulative character playtime | `ChatSlash.lua` | Player.GetTimePlayed() | `CONFIRMED_1_7_1962` |
| `/reloadui` | `/rui` | Hot-reloads all Lua/XML interface components | `ChatSlash.lua` | Client Engine | `CONFIRMED_1_7_1962` |
| `/logout` | `/camp` | Logs out to character select screen | `ChatSlash.lua` | Client System | `CONFIRMED_1_7_1962` |
| `/exit` | `/quit` | Exits the game application | `ChatSlash.lua` | Client System | `CONFIRMED_1_7_1962` |
| `/leavezone` | `/pve` | Returns from instanced zone to open-world PvE | `ChatSlash.lua` | Game.ReturnToPvE() | `CONFIRMED_1_7_1962` |
| `/ignore` | `/block` | Ignores player messages and invites | `ChatSlash.lua` | Client local settings | `CONFIRMED_1_7_1962` |
| `/unignore` | `/unblock` | Removes player from ignore list | `ChatSlash.lua` | Client local settings | `CONFIRMED_1_7_1962` |
| `/ignorelist` | None | Displays all currently ignored players | `ChatSlash.lua` | Client local settings | `CONFIRMED_1_7_1962` |
| `/ignoreclear` | None | Clears entire ignore list | `ChatSlash.lua` | Client local settings | `CONFIRMED_1_7_1962` |
| `/invite` | `/sinvite` | Invites named player to active squad | `GroupManager.lua` | FriendService / GroupUI | `WORKING` |
| `/kick` | `/squadkick` | Kicks member from active squad | `GroupManager.lua` | FriendService / GroupUI | `WORKING` |
| `/leader` | `/promote` | Transfers squad leadership to member | `GroupManager.lua` | FriendService / GroupUI | `WORKING` |
| `/leave` | `/disband` | Leaves current squad or disbands if leader | `GroupManager.lua` | FriendService / GroupUI | `WORKING` |
| `/duel` | `/challenge` | Initiates PvP duel request against target | `Duel.lua` | CombatController / Duel | `CONFIRMED_1_7_1962` |
| `/friend` | `/addfriend` | Sends friend request to player | `Friends.lua` | FriendService / WebHost | `WORKING` |
| `/unfriend` | `/delfriend` | Removes friend from friend list | `Friends.lua` | FriendService / WebHost | `WORKING` |
| `/lfg` | None | Toggles Looking For Group activity dashboard | `LookingForGroup.lua` | WebHost.ClientApi (squad_builder/lfp) | `WORKING` |
