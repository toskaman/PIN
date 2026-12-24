# Database and Persistence Specification

## 1. Data model and origin
The reference persistence model of the Firefall community project comes from the reverse-engineering work formalised in the `themeldingwars/RIN.WebAPI` repository (schema file `sql/webapi_schema.sql`).

## 2. Main entities

### 2.1 Accounts (`Accounts`)
- `account_guid` (BIGINT, primary key)
- `email` (TEXT), `password_hash` (TEXT)
- `is_dev` (BOOLEAN), `can_login` (BOOLEAN)
- `rb_balance` (INT, Red Beans currency), `credit_balance` (INT)
- `created_at`, `last_login_at`

### 2.2 Characters (`Characters`)
- `character_guid` (BIGINT, primary key)
- `account_guid` (BIGINT, foreign key to `Accounts`)
- `name` (TEXT, unique), `unique_name` (TEXT)
- `current_battleframe_sdb_id` (INT)
- `gender` (INT), `race` (TEXT, e.g. "human", "chosen")
- `current_level` (INT), `max_frame_level` (INT)
- `time_played_secs` (INT)
- `current_zone_id` (INT), `current_outpost_id` (INT)
- `pos_x`, `pos_y`, `pos_z` (DOUBLE PRECISION)
- `visuals` (JSONB): face, hair, eye/skin colours, warpaint, accessories.

### 2.3 Battleframes and equipment (`Battleframes`)
- `character_guid` (BIGINT)
- `battleframe_sdb_id` (INT)
- `loadout_id` (INT)
- `gear` (JSONB): weapon slots (primary, secondary), ability modules (1, 2, 3, HKM), armour, servos and cores.
- `unlocked_at`, `current_xp` (BIGINT)

### 2.4 Inventories (`InventoriesBag`)
- `item_guid` (BIGINT)
- `character_guid` (BIGINT)
- `item_sdb_id` (INT)
- `type_code` (INT), `quantity` (INT), `quality` (INT)
- `durability_current`, `durability_pool` (INT)
- `attribute_modifiers` (JSONB)
- `bound_to_owner` (BOOLEAN)

### 2.5 Armies / guilds (`Armies`, `ArmyMembers`, `ArmyRanks`)
- Player clans, rank permissions, applications and treasury.

---

## 3. Implementation strategy in PIN
To keep the server self-contained, with no blocking external dependency:
1. **Standalone mode (SQLite / in-memory)**: a SQLite provider built into `WebHost.ClientApi` creates the tables at start-up, for local development and automated tests.
2. **Production mode (PostgreSQL / Npgsql)**: connection to a PostgreSQL database matching `webapi_schema.sql` through a standard connection string.
3. **GameServer <-> database sync**:
   - End of a game session: position, disconnect zone, play time and earned experience are saved.
   - End of an LGV race: times are saved to the leaderboard (`LeaderboardEntries`).

> Current release builds store accounts and characters in JSON files under `ServerData/` (see `Tools/release/RELEASE.md`).
