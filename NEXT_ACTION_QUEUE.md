# FIREFALL PROD-1962 — NEXT ACTION QUEUE

Mis à jour le 20/10/2026 (audit de cohérence : code, git et runs vérifiés). La version de septembre (ACT-001…010, toutes « CERTIFIED ») est remplacée. Source : `RELEASE_TODO.md`, section « Audit de cohérence du 20 octobre ».

| ID | Prio | Domaine | Action | Preuve / point de départ | Statut |
|---|:---:|---|---|---|:---:|
| ACT-101 | P0 | Missions | Faire passer les 278 missions `PARTIAL` en `WORKING` (journalières, campagne 161–167…) | `MISSION_COMPATIBILITY_MATRIX.md` | OPEN |
| ACT-102 | P0 | Donjons | Exécuter la matrice 2862 cas (23 mappings/188 objectifs) via `dungeon.walkthrough` | `DUNGEON_ACTION_COVERAGE_MATRIX_20261012.md` | OPEN |
| ACT-103 | P1 | Missions | Scripts/voix d'origine des 12 instances restantes — branchés (Round 25) ; reste la validation en jeu ligne par ligne de 838, 862, 863, 497, 491, 506, 502, 1010, 507, 1045 | BUG-0125 | DONE (code) / À JOUER |
| ACT-104 | P0 | Physique | Collisions serveur hors hubs (`LoadMapsCollision=false`) + 48 avertissements Havok | `GameServerSettings.cs`, `Shard.cs` | OPEN |
| ACT-105 | P1 | Items | Diagnostiquer le blocage client puis reprendre `exhaustive.all_items` à partir de l'id 100104 (21 700/60 125 faits) | `Tools/testdrive/runs/release_20261019_2240` | OPEN (reporté propriétaire) |
| ACT-106 | P1 | Monde | Spawn tables : 57 capacités restantes (20/77 reconstruites) | APPROXIMATION_REGISTER « Spawn tables » | OPEN |
| ACT-107 | P1 | Récompenses | Paquet 143125 consommé sans gain + 223 chaînes d'écran récompense | `UNRESOLVED_REWARD_CACHE_GUARD_PLAN_20261013.md` | OPEN |
| ACT-108 | P2 | Manuel | Boutique, garage (perks/réparation/augmentation), aperçu personnage/caméra | VALIDATION_REGISTRY « À FAIRE » | OPEN |
| ACT-109 | P2 | Multijoueur | Skills/tirs simultanés multi-clients (nécessite plusieurs postes) | Round 22g | BLOCKED (matériel) |
| ACT-110 | P1 | Légal | Renseigner `Firefall:OperatorContact` (e-mail RGPD) | `WebHosts/WebHostManager/config/appsettings.json` | DONE (29/10 GitHub issues contact) |
| ACT-111 | P1 | Livraison | Ajouter un upstream et pousser `release/2026-10-14` + sous-modules ; relancer la suite complète (1542) | git | PARTIEL (29/10 origin poussé, upstream à faire par propriétaire : `! git push upstream release/2026-10-14`) |
| ACT-112 | P3 | Contenu | Scripts retail M01–M22, S.O.S., ARES, formule Nian, dates d'événements | RELEASE_TODO « [B] » | BLOCKED (données externes) |
