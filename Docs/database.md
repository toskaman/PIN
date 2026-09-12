# Spécification de la Base de Données & Persistance

## 1. Modèle de Données & Origine
La persistance officielle du projet communautaire Firefall est issue des travaux de reverse engineering formalisés dans le dépôt `themeldingwars/RIN.WebAPI` (fichier de schéma `sql/webapi_schema.sql`).

## 2. Entités Principales

### 2.1 Comptes (`Accounts`)
- `account_guid` (BIGINT, Clé primaire)
- `email` (TEXT), `password_hash` (TEXT)
- `is_dev` (BOOLEAN), `can_login` (BOOLEAN)
- `rb_balance` (INT - Monnaie RedBeans), `credit_balance` (INT)
- `created_at`, `last_login_at`

### 2.2 Personnages (`Characters`)
- `character_guid` (BIGINT, Clé primaire)
- `account_guid` (BIGINT, Clé étrangère vers `Accounts`)
- `name` (TEXT, Unique), `unique_name` (TEXT)
- `current_battleframe_sdb_id` (INT)
- `gender` (INT), `race` (TEXT, ex: "human", "chosen")
- `current_level` (INT), `max_frame_level` (INT)
- `time_played_secs` (INT)
- `current_zone_id` (INT), `current_outpost_id` (INT)
- `pos_x`, `pos_y`, `pos_z` (DOUBLE PRECISION)
- `visuals` (JSONB) : Visage, coiffure, couleurs d'yeux/peau, warpaint, accessoires.

### 2.3 Battleframes & Équipements (`Battleframes`)
- `character_guid` (BIGINT)
- `battleframe_sdb_id` (INT)
- `loadout_id` (INT)
- `gear` (JSONB) : Emplacements d'armes (principale, secondaire), modules de compétences (1, 2, 3, HKM), blindage, réacteurs et noyaux.
- `unlocked_at`, `current_xp` (BIGINT)

### 2.4 Inventaires (`InventoriesBag`)
- `item_guid` (BIGINT)
- `character_guid` (BIGINT)
- `item_sdb_id` (INT)
- `type_code` (INT), `quantity` (INT), `quality` (INT)
- `durability_current`, `durability_pool` (INT)
- `attribute_modifiers` (JSONB)
- `bound_to_owner` (BOOLEAN)

### 2.5 Armées / Guildes (`Armies`, `ArmyMembers`, `ArmyRanks`)
- Gestion des clans de joueurs, permissions de rangs, candidatures et trésorerie.

---

## 3. Stratégie d'Implémentation dans PIN
Pour rendre le serveur autonome et sans dépendance externe bloquante :
1. **Mode Autonome (SQLite / In-Memory)** : Utilisation d'un provider SQLite intégré au sein de `WebHost.ClientApi` avec création automatique des tables au démarrage pour le développement local et les tests automatisés.
2. **Mode Production (PostgreSQL / Npgsql)** : Connexion à une base PostgreSQL conforme à `webapi_schema.sql` via chaîne de connexion standard.
3. **Synchronisation GameServer <-> DB** :
   - Fin de session de jeu : enregistrement de la position, de la zone de déconnexion, du temps de jeu et de l'expérience acquise.
   - Événements de fin de course LGV : enregistrement des temps au classement (`LeaderboardEntries`).
