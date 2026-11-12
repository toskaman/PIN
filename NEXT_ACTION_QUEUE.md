# FIREFALL PROD-1962 — NEXT ACTION QUEUE

Mis à jour le 12/11/2026 (Round 34 : passe complète rejouée, voir `RELEASE_TODO.md`). La version de septembre (ACT-001…010, toutes « CERTIFIED ») est remplacée. Source : `RELEASE_TODO.md` (reprise du 29 octobre) + `VALIDATION_REGISTRY.md` + `research/testing/PACKAGE_CLAIM_PHYSICAL_RESUME_20261029.md`.

| ID | Prio | Domaine | Action | Preuve / point de départ | Statut |
|---|:---:|---|---|---|:---:|
| ACT-101 | P0 | Missions | Faire passer les 278 missions `PARTIAL` en `WORKING` (journalières, campagne 161–167…) | `MISSION_COMPATIBILITY_MATRIX.md` | OPEN |
| ACT-102 | P0 | Donjons | Exécuter la matrice 2862 cas (23 mappings/188 objectifs) via `dungeon.walkthrough` | `DUNGEON_ACTION_COVERAGE_MATRIX_20261012.md` | PARTIEL (09/11 : run live 21/21 missions, 786 cas automatisables, 638 PASS, 0 vrai échec ; familles multi-clients/lag restent → ACT-109) |
| ACT-103 | P1 | Missions | Scripts/voix d'origine des 12 instances restantes — branchés (Round 25) ; reste la validation en jeu ligne par ligne de 838, 862, 863, 497, 491, 506, 502, 1010, 507, 1045 | BUG-0125 | DONE (code) / À JOUER |
| ACT-104 | P0 | Physique | Collisions serveur hors hubs (`LoadMapsCollision=false`) + avertissements Havok (39 dégénérés → boîtes englobantes Round 26f, 48 initiaux → 0 en 864 Round 30) | `GameServerSettings.cs`, `Shard.cs` | DONE (09/11 : 281 chunks précalculés, 0 échec ; pièces plates 400→15, BUG-0147 ; streaming vérifié en jeu hors hub, sol serveur = client) |
| ACT-105 | P1 | Items | `exhaustive.all_items` — **PASS 60 125/60 125** (Round 25 : 21 700 → 60 125 avec 6 relances auto) ; `all_items_used` reste à reprendre sur autorisation | `Tools/testdrive/runs/r25_all_items_resume` | DONE / reporté propriétaire |
| ACT-106 | P1 | Monde | Spawn tables : 54 capacités restantes (23/77 reconstruites, 38 sans nom/source → no-op) | APPROXIMATION_REGISTER « Spawn tables » | BLOCKED (données externes : 54 tables sans nom/description/contenu client) |
| ACT-107 | P1 | Récompenses | Paquet 143125 : ouverture administrative vérifiée 29/10 (7 pièces 8189 + 1 arme 8190, paquet consommé) ; **Claim physique BLOCKED** (capture = logo seul, aucun bouton visible → aucun clic envoyé) | `PACKAGE_CLAIM_PHYSICAL_RESUME_20261029.md` | BLOCKED (rendu) |
| ACT-108 | P2 | Manuel | Boutique, garage (perks/réparation/augmentation), aperçu personnage/caméra (399/425/635/867/1025) | VALIDATION_REGISTRY « À FAIRE » | PARTIEL (11/11 : 635 complète en jeu, loadout/équipement + aperçu corrigés BUG-0149 ; garage par terminal + Repair Shop OK BUG-0151 ; boutique + récompenses quotidiennes OK ; aperçu 3D 1re ouverture corrigé le soir même, BUG-0156 ; 12/11 : glisser-déposer rejoué avec la liaison différée, OK) |
| ACT-109 | P2 | Multijoueur | Skills/tirs simultanés multi-clients (nécessite plusieurs postes) | Round 22g | BLOCKED (matériel) |
| ACT-110 | P1 | Légal | Renseigner `Firefall:OperatorContact` (e-mail RGPD) | `WebHosts/WebHostManager/config/appsettings.json` | DONE (29/10 GitHub issues contact) |
| ACT-111 | P1 | Livraison | Ajouter un upstream et pousser `release/2026-10-14` + sous-modules ; relancer la suite complète (1542) | git | PARTIEL (29/10 origin poussé, upstream à faire par propriétaire : `! git push upstream release/2026-10-14`) |
| ACT-112 | P3 | Contenu | Scripts retail M01–M22, S.O.S., ARES, formule Nian, dates d'événements | RELEASE_TODO « [B] » | BLOCKED (données externes) |
