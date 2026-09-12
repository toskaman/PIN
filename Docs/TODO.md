# Registre Technique des TODO & Dette Technique

Ce registre recense les manques identifiés lors de l'audit exhaustif du serveur Firefall (PIN/RIN).

## 1. Priorité P0 (Bloquants & Fondations)
- [x] **Tests automatisés** : Projet de test `PIN.Tests` créé avec couverture unitaire, protocolaire, persistance et Aptitude (45 tests, 100% succès).
- [x] **Persistance Unifiée** :
  - [x] Remplacer la liste figée en dur par une persistance dynamique et thread-safe (`CharactersRepository.cs`).
  - [x] Implémenter la création et suppression réelle de personnage dans `CharactersController.CreateCharacter`.
  - [x] Inventaire et devises persistants (`GetBag`, `GetGearItems`, `UpdateCurrencies`, `AddBagItem`, `UpdateGear`).
  - [x] Fournir un provider SQL (SQLite / PostgreSQL) avec schéma complet (`Database/schema/webapi_schema.sql`, seed data & scripts).
  - [x] Sauvegarder la position réelle, l'expérience, la vie et le temps de jeu lors de la déconnexion (`SaveCharacterSession`, gRPC `SaveGameSessionData`, API REST).

## 2. Priorité P1 (Core Gameplay & Parité)
- [x] **Moteur d'IA (`AIEngine.cs`)** :
  - [x] Intégrer le moteur d'IA à 4 Hz avec gestion des ordres, visée balistique et séparation de meutes.
  - [x] Intégrer les comportements spécifiques aux arachnides (`AIEngine.Aranha.cs`).
  - [x] Commandes admin PNJ (`pacify`, `npcfx`, `hive`).
  - [x] Graphe de waypoints NavMesh et recherche de chemin A* (`NavNode`, `NavMeshService`, `PatrolPathOrder`, `FollowPathOrder`).
  - [x] Tactiques de combat par archétype Chosen (`AIEngine.Chosen.cs` : repli tactique sniper, suppression et choc juggernaut).
- [x] **Aptitude & Compétences** :
  - [x] Implémenter les commandes vitales (`InflictDamageCommand`, `InflictCooldownCommand`, `BombardmentCommand`, `DeployableUpgradeCommand`, `ApplyClientStatusEffectCommand`, `RemoveClientStatusEffectCommand`).
  - [x] Implémenter le ciblage par hostilité de faction (`TargetHostilesCommand`, `TargetFriendliesCommand`, `TargetByHostilityCommand` avec résolveur d'hostilité, modes d'exclusion et CompareFromInitiator).
  - [x] Implémenter le cycle de vie des TinyObjects et les commandes de ciblage (`TinyObjectCreateCommand`, `TinyObjectDestroyCommand`, `TinyObjectUpdateCommand`, `TargetTinyObjectCommand`, `TargetMyTinyObjectsCommand`, support dans `TargetByObjectTypeCommand`, suivi dans `CharacterEntity.OwnedTinyObjects` et nettoyage dans `EntityManager.Remove`).
  - [x] Implémenter les commandes de gestion des temps de recharge (`InflictCooldownCommand`, `ResetCooldownsCommand`, `ReduceCooldownsCommand` avec manipulation des propriétés de cooldown d'aptitudes dans `Character_CombatView`).
  - [x] Implémenter les commandes d'amélioration de déployables, de passagers de véhicules et de ciblage d'escouade (`DeployableUpgradeCommand`, `TargetOwnedDeployablesCommand`, `TargetPassengersCommand`, `TargetSquadmatesCommand`, `RequireSquadLeaderCommand`).
  - [x] Implémenter les commandes d'activation et de durée d'aptitudes (`ActivationDurationCommand`, `TimedActivationCommand`, `BattleFrameDurationCommand`, `ShootingDurationCommand`, `ForcedMovementDurationCommand`).
  - [x] Nettoyer les avertissements d'obsolescence CS0618 sur `ICommand.OnApply` et `ICommand.OnRemove` (0 avertissement sur l'ensemble des 25 projets).
- [x] **Inventaire & Équipement** :
  - [x] Remplacer la chaîne JSON figée de `BagInventorySettings` par la sérialisation dynamique des objets réels.
  - [x] Gestion des modifications de loadouts et de l'équipement d'armes/modules.
- [x] **Simulation de Combat & Dégâts** :
  - [x] Traitement du cycle de mort et respawn complet du joueur avec retour au poste avancé.
  - [x] Compléter les TODOs dans `CombatSim.cs` (validation de la vulnérabilité de la cible, vérification d'hostilité de faction, calculs d'atténuation d'armure SDB).
- [x] **Transition et Streaming de Zones Dynamiques** : Détection des triggers de bordure (`ZoneBorderTransition`), routage automatique dans `MovementRelay`, anti-pingpong (cooldown debounce 5s), et commande GM `zone` (`ZoneServerCommand`).
- [x] **Véhicules & Synchronisation Multi-Passagers** : Synchronisation des passagers dans `MovementRelay.VehicleMovementInput`, gestion des dégâts de collision `ReceiveCollisionDamage`, absorption de boucliers/santé dans `DamageSystem.cs`, et éjection d'urgence des occupants (`EjectAllOccupants`).
- [x] **Calldowns & Déployables** : Déduction de l'inventaire des consommables, héritage de faction du propriétaire, enregistrement bidirectionnel de propriété (`OwnedDeployables`), nettoyage en cascade lors de la déconnexion, destruction et règles de dégâts des déployables, et consommation automatique des déployables à usage unique (Glider Pads, balises, boucliers dans `DeployableCalldownCommand`, `EntityManager`, `EndInteractionCommand`, `CombatSim`).

## 3. Priorité P2 (Gameplay Avancé)
- [x] **Rencontres & Thumpers** :
  - [x] Intégrer les vagues d'assaut progressives autour des Thumpers et les sites d'éruption de ruches (`HiveIndex.cs`).
  - [x] Récompenses d'extraction de minerai à l'achèvement du forage et affichage `DisplayRewards`.
- [x] **Missions & Quêtes** :
  - [x] Implémenter `MissionAndMarkerController.cs` (`RequestAllAchievements` avec chunking 250, `RequestAchievementStatus`, `TryResumeTutorialChain`).
  - [x] Chargement des tables SDB `clientmissions` (`Mission`, `MissionChain`, `MissionChains`, `GoldenPath`, `MissionObjective`) dans `StaticDBLoader` et `SDBInterface`.
  - [x] Synchronisation des marqueurs personnels/rencontres (`CharacterEntity`) avec recyclage propre des slots et notification des vues.
  - [x] Progression dynamique des objectifs de quête en jeu (`SendMissionObjectiveUpdated`, `SendMissionStatusChanged`, `SendMissionsAvailable`).
- [x] **Loot & Butin** :
  - [x] Génération d'objets `LootObjectView` lors de la mort des monstres.
  - [x] Traitement de la commande `CollectLoot` et transfert dans le sac du joueur.
  - [x] Recursive sub-table rolling, Crystite fallback, aptitude `SpawnLootCommand`/`AddLootTableCommand`.

## 4. Priorité P3 (Social & Économie)
- [x] **Marché, Boutique & Ateliers** :
  - [x] Implémenter les points d'entrée de `WebHost.Market` (recherche SDB, carnets d'ordres par token, annonces de vente, ordres d'achat, annulation) et de fabrication dans `WebHost.InGameApi` / `WebHost.ClientApi` (établis, certificats, aperçu de recette, lancement d'artisanat, réclamation).
  - [x] Implémenter le catalogue de la boutique Red Beans dans `WebHost.Store` (`StoreController`, `StoreProduct`, `GET /products.json` avec au moins 5 articles en vedette pour prévenir les crashs d'interface client).
- [x] **Armées & Social** :
  - [x] Persistance complète des membres, candidatures et invitations d'armées (`IArmyRepository`, `ArmyRepository`, `WebHost.ClientApi.ArmiesController`).
  - [x] Gestion des listes d'amis et de la présence en ligne (`FriendService`, `FriendsListRequest`, `UpdateFriendStatus`, `FriendsListChanged`).
  - [x] Routage ciblé des canaux de chat (/whisper, /army, /officer, /squad) et relais HTTP (`ChatRelayService` dans `WebHost.Chat`).

## 5. Priorité P4 (Résilience & Optimisation)
- [x] **Fuzzing réseau & Résilience Protocolaire** : Vérifier que les paquets tronqués, resends corrompus, ou paquets fractionnés avec clés dupliquées sur les 4 canaux ne causent ni exception non gérée ni crash (`PacketFuzzingAndRobustnessTests`, `Channel.cs`, `NetworkClient.cs`, `MatrixServer.cs`).
- [x] **Nettoyage & Élagage des Connexions Inactives** : Détection des timeouts réseau (60s) et libération automatique des entités et des entrées de `_clientMap` via `PlayerDisconnected`.
- [x] **Benchmarks de Charge Concurrente & Concurrence EventBus** : Thread-safety du bus d'événements (`EventBus.cs`) avec vidange sans blocage (lock-free draining), simulation parallèle de 50 joueurs et transition concurrente de 30 joueurs (`ConcurrentLoadAndStressTests.cs`).
- [x] **Profiling & Réduction des Contentions** : Suppression des blocages de file d'attente d'événements et sécurisation null-safe du moteur physique dans le relais de mouvement.
