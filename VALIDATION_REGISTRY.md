# Registre de validation — ce qui est déjà testé (ne pas retester sans modification du code concerné)

## Launcher client PIN — 16 novembre 2026

- `Tools/PinLauncher/Test-Launcher.ps1` : **21/21** (installation, idempotence, changement de serveur, restauration identique octet pour octet ×2, réparation après vérification Steam, mise à jour détectée, exe hérité dé-patché, exe inconnu refusé sans modification).
- Essai réel (E:\, client prod-1962) : JOUER → écran de connexion, TCP 4400/4401/4402 établis ; restauration → 30 898 fichiers identiques (SHA-256). Ne pas retester sans modification de `Tools/PinLauncher` ou de `client_patch`.

## Mission 635 — tutoriel NPE_LOADOUT_TUTORIAL branché, 9 novembre 2026

Cause trouvée : le serveur n'envoyait jamais le message d'encounter `TUTORIAL_EVENT` / `NPE_LOADOUT_TUTORIAL` qui arme le tutoriel côté client (TutorialEventManager.lua → `ON_NPE_LOADOUT_TUTORIAL_START` → Loadout.lua/PaperdollSlotting.lua `OnTutorialStart`). Sans lui, ouvrir le loadout n'envoie rien. Correctif `MissionService.LoadoutTutorial.cs` : envoi tant que 635 attend ses lignes 0/1 (réessai 60 s après le timeout client de 30 s), `OpenedLoadout` reçu via `UIToEncounterMessage` → ligne 0 ; ligne 1 fermée par l'équipement réel côté serveur (SlotGear accepté et sauvegardé dans le loadout actif, arme de même famille de niveau supérieur), jamais par le message UI `ItemEquipped` seul. Tests `LoadoutTutorialTests` 4/4, `NativeMissionUiRouteTests` 22/22.

**En jeu (client réel, 09/11 17:01)** : `mission 635` → s2c `EncounterToUIMessage` `TUTORIAL_EVENT` `{"Event":"NPE_LOADOUT_TUTORIAL","ItemSDBID":131708,"Slot":1}` → client `ON_UI_ENCOUNTER_MESSAGE` puis **`ON_NPE_LOADOUT_TUTORIAL_START` (ItemSDBID 131708, Slot 1)**. Le lien manquant est prouvé. L'ouverture du loadout elle-même demande une action joueur (l'événement UI injecté par l'agent n'ouvre pas le panneau ; pas d'entrée physique) → reste ACT-108 manuel : ouvrir le loadout (ligne 0), poser l'arme surlignée en slot principal (ligne 1), récompense, persistance. Statut 635 : **PARTIAL (lien serveur→client validé)**. Captures `Tools/testdrive/runs/captures/20261109T170150_*_r31_m635_tutorial_start.png`.

## Round 31 — 9 novembre 2026 (sans client)

- Collisions : précalcul des 281 chunks de toutes les zones, 0 échec, 3 118 171 statiques ; pièces plates → dalles 5 cm, 400 → 15 approximations (BUG-0147). Preuves `research/testing/COLLISION_CACHE_PREBUILD_20261109*.txt`. Tests `FlatConvexPieceTests` 3/3.
- Audit naturel des missions : **210/278** (plancher relevé de 208). PNJ d'avant-postes présents dans le harnais.
- **Matrice donjons live (ACT-102)** : run complet `Tools/testdrive/runs/mcp_20261109T154050`, client réel, **21/21 missions terminées**, 786 cas : 638 PASS, 96 N/A (lignes minutées/scriptées), 51 ASSISTED (35 lignes pré-instance forcées par le runner, désormais prouvées naturelles par l'audit ; 16 trajets téléportés), 1 FAIL faux positif du harnais (743 ligne 5 : la réplique de clôture d'une séquence scriptée se termine pendant la mort ; harnais corrigé).
- **Streaming collisions en jeu** : vérifié hors hub (zone 448, 1,8 km) — 5 chunks streamés, sol serveur = position client.
- Timeline MCP : déversement des gros payloads sur disque, `TimelineSpillTests` 2/2.
- **Streaming en jeu hors hub VALIDÉ** (client réel, zone 448, téléport à (1300,-1300) à ~1,8 km du hub) : 5 chunks streamés en <20 s, sol serveur 686,93 vs position client 686,96. Capture `Tools/testdrive/runs/captures/20261109T154014_472971400_r31_stream_outside_hub.png`.

## Mission 635 — liaison statique client/serveur, 4 novembre 2026

Suite focalisée `NativeMissionUiRouteTests` : **22/22 PASS**. Les tests confirment que le serveur décode un `ClientUIEvent("loadout")`, avance seulement l'étape d'ouverture et refuse qu'un receipt d'ouverture ou d'amélioration arme complète l'étape suivante. Ils ne prouvent pas que le client réel émet ce paquet ni que le parcours normal démarre le contexte `NPE_LOADOUT_TUTORIAL`. Le composant prod-1962 envoie `OpenedLoadout` à l'encounter uniquement si `OnTutorialStart` a été reçu. Activation administrative directe et ouverture visuelle isolée ne suffisent donc pas à certifier ce lien. Mission 635 reste **PARTIAL**; pas de receipt synthétique ni d'avancement injecté. Les marqueurs `PIN635_MCP2` ont été retirés du client source et du nouveau patch candidat après sauvegarde ciblée; le parcours naturel reste non testé. Les réglages réseau du candidat et du client E: sont bien sur l'adresse externe; l'accès Internet lui-même attend toujours les redirections du routeur. Détail, empreintes, journal de test et condition du prochain PASS : [diagnostic statique Mission 635](research/testing/MISSION635_STATIC_ROUTE_DIAGNOSIS_20261104.md). Le nouveau paquet a passé l'installation sans lancement du jeu : [audit du patch client propre](research/testing/runs/client-patch-clean-20261104/AUDIT.md).

## Mission635 — diagnostic du composant chargé, 30 octobre 2026

**Nouvelle preuve : la copie installée de PaperdollSlotting.lua est réellement chargée.** Dans `live-20261030T132325`, un marqueur constant via la fonction native log dans OnComponentLoad apparaît dans le journal client. Debug.Log ne convenait pas : le composant appelle Debug.EnableLogging(false). Ce diagnostic exclut l'hypothèse du fichier totalement ignoré au démarrage ; il ne prouve pas encore le chemin panel_open lors d'une ouverture physique.

Monde/HUD réellement inspectés. L'autorisation P est arrivée à45,82s pour une limite45s : refus correct du harnais, **aucun P envoyé**, pas de validation d'objectif. Un nouvel essai identique a été interrompu : le contrôle Windows a de nouveau signalé l'arrêt par Échap. Aucune autre entrée UI après ce signal. Marqueurs natifs temporaires retirés des copies dépôt/installée, restaurées octet pour octet au gel pré-instrumentation ; sauvegarde de retrait `D:/DevBackups/PIN/PIN_2026-10-30_13-30-28.zip`, ces deux fichiers uniquement. Contrôle global parent final :0 processus jeu/serveur.

Mission635 demeure PARTIAL au rang0 ; panel_open après ouverture physique, rang1, complétion, récompenses, acquisition naturelle et persistance restent non validés. Aucun relais de progression expérimental conservé. Prochaine reprise : vérifier le gestionnaire réellement exécuté lors de P avec une nouvelle autorisation fraîche, après réactivation du contrôle Windows. Rapport : `research/testing/MISSION635_LOADED_COMPONENT_20261030.md`. Les validations Claim, donjons et export paginé restent distinctes.


## Mission635 — suite du 30 octobre : trace réparée, relais retiré, arrêt demandé

**Mission toujours PARTIAL, aucun nouveau PASS de progression.** Extraction MCP corrigée : export local paginé au lieu du gros agrégat ; preuve native complète 30 pages/1911 événements/566230 octets, puis 29 pages/1845 événements/548801 octets, sans trou de ring signalé (filtres configurés toujours applicables). Les tests ciblés Python/Lua ont passé16 cas avant rollback ; C#16/16PASS dont répétition loadout incapable de terminer l'amélioration d'arme. Les deux cas C# restent présents.

Tentative de relais fixe Game.SendMissionUiMessage('loadout') dans PaperdollSlotting : revue ciblée sans défaut bloquant et tests de composant verts, mais **pas validée en jeu**. Run123449 après P : pas de panneau visible ; run124351 avec activation Windows Raise sur la fenêtre propre : panneau réellement visible après P0,3s, fonction native présente dans la liste API, mission toujours rang0 et aucun ClientUIEvent observé dans la trace configurée complète. Cela ne prouve pas quel fichier/composant était effectivement exécuté ; cause ouverte, aucune correction de mission déclarée.

Plusieurs essais de diagnostic ont été refusés avant activation/entrée par les contrôles de premier plan ou la sandbox. Sonde client_eval non supportée remplacée par client_op.api en lecture seule. Dernier essai124742 fermé avant activation. Le contrôle Windows a ensuite signalé un arrêt utilisateur par Échap : essais interrompus, aucune nouvelle entrée UI. Marqueurs temporaires retirés puis relais non validé retiré des copies dépôt/installée, restauration octet pour octet des originaux pré-relais. Régression Lua prévue conservée hors découverte normale en attente d'implémentation ; pas de faux test vert après rollback. Extraction paginée et tests C# conservés. Client et trois serveurs propres fermés, flush final réussi ; contrôle global parent : zéro processus jeu/serveur.

Rapport : `research/testing/MISSION635_RECEIPT_REMEDIATION_20261030.md` ; retrait : `research/testing/runs/mission635-client-20261030/live-20261030T124742/stop-and-rollback.json`. Prochain point : prouver quel fichier/composant Lua est chargé et son chemin réel d'ouverture avant nouveau relais ; puis tester rang1, complétion, récompenses et persistance. Aperçu coloré et erreurs client restent non résolus. Claim143125 conserve son PASS distinct. Aucun processus n'est laissé actif.


## Mission 635 — essai client du 30 octobre 2026 : PARTIAL

`live-20261030T122209` : monde/HUD et captures fraîches inspectés ; activation administrative de 635, étape 0 inchangée pendant une attente négative. Appui physique P (binding runtime CharacterSheet, keycode80) : écran Character Overview/équipement réellement ouvert, mais mission toujours au rang0 « Open Loadout Menu ». Les fichiers client relient cet écran à loadout ; `OpenedLoadout` dépend du contexte tutoriel. **Crédit non obtenu dans cette fixture, cause non établie ; acquisition naturelle et contexte tutoriel non testés.** Ne pas déclarer la mission fonctionnelle ni conclure à un bug du parcours naturel. Étape1 « Slot Weapon Upgrade / Upgrade Primary Weapon », complétion, récompenses et reconnexion restent NOT_RUN.

23 contrôles préalables PASS, mais essai global en erreur : extraction timeline MCP >200000 caractères, donc trace complète indisponible, aucune conclusion d'absence/présence de receipt réseau. Aperçu personnage en texture colorée visible, cause inconnue. Journal client : 17 lignes ERROR ; journaux des trois serveurs : 0 ERR/FTL. Six empreintes source/client/SDB/binaire inchangées ; métadonnées chargées/disque concordantes. Flush final true ; client et trois serveurs propres fermés, inventaire global final 0. Corrections limitées au nouveau harnais (capture pleine taille et recherche exacte du joueur), aucun gameplay changé. Essais antérieurs refusés par les garde-fous conservés dans le rapport.

Rapport : `research/testing/MISSION635_CLIENT_VALIDATION_20261030.md`. Capture réelle : `Tools/testdrive/runs/captures/20261030T122347_430061700_mission635-after-menu.png`.

**Prochain point unique : liaison de l'activation naturelle/tutoriel635 avec le signal OpenedLoadout ; paginer la trace avant tout nouveau test.** Le visuel de l'aperçu et les erreurs client demandent un diagnostic séparé. Les cinq missions d'interactions manuelles restent ouvertes, dont635 partiellement testée. Claim143125 conserve son PASS ciblé ; pas de certification globale de release.


## Test réel du 30 octobre 2026 — Claim 143125 fonctionnel sur cet essai

**PASS fonctionnel ciblé** — `live-claim-20261030T003359`, personnage dédié ClaimQA3dfe : monde/HUD inspectés, titre Arsenal Compensation Package et bouton Claim inspectés sur capture fraîche, puis un seul clic physique MCP au centre observé (798,666). Capture après clic inspectée : panneau fermé, monde/HUD visibles. Entrée physique W pendant 0,25 s : déplacement de 1,7677 m, positions client/serveur concordantes ; retour du déplacement validé.

39 contrôles du harnais PASS, aucun échec. Ouverture administrative préalable : paquet consommé, 7 pièces et 1 arme auxiliaire attribuées (322 → 329 entrées). Après Claim : 329 entrées, empreintes objets/ressources, XP, élite et version inchangés ; schéma nommé durable identique avant/après et concordant avec le runtime. Aucun second gain dans la fenêtre testée. Trace configurée complète sans trou de ring : un `AcceptRewards` traité pour le bon personnage, séquence 5263, message 225, longueur 4. **Payload/valeur Index non décodés dans cette preuve**, et filtres wiretap toujours applicables ; ne pas revendiquer capture de tous les paquets. Aucun ACK artificiel ni appel Lua direct de Claim.

Binaire chargé/disque concordants (MVID `eaa48f54-5ace-4796-aa36-ebb77eb4cf73`, .NET 10.0.9) ; empreintes source/runtime avant/après inchangées. Client : une fin de chargement et 0 ligne ERROR ; plage GameServer conservée : 0 ERR/FTL. Flush final réussi, zéro arrêt forcé du client, client et trois serveurs propres fermés ; inventaire global final : zéro processus jeu/serveur. Aucun code modifié. Revue des preuves par le parent, sans revue indépendante supplémentaire.

Preuves : `research/testing/runs/package-claim-physical-20261025/live-claim-20261030T003359/root-evidence-review-20261030.json`, `claims.json`, captures avant/après et timeline associées. **L'ouverture naturelle depuis l'inventaire reste NOT_RUN**. Le blocage du clic décrit dans les entrées historiques est désormais levé pour ce scénario uniquement, sans certification globale de release.

Prochain point unique : interaction client de mission 635 (Open Loadout Menu), puis 399/425/867/1025 ; ensuite tirs/skills physiques simultanés et charge réelle multi-zones. Les neuf missions sans contenu, autres paquets non couverts et balayage all_items_used en pause restent distincts.


## Vérification du 30 octobre 2026 — rendu Claim visible ; clic restant

Relecture des preuves de `live-claim-20261029T131117` (essai du 29/10). Le harnais attend désormais une inspection du monde/HUD avant ouverture : première capture encore au logo, seconde réellement en jeu. La capture `Tools/testdrive/runs/captures/20261029T131252_758608600_claim-button-before-click.png`, inspectée visuellement le 30/10, montre **Arsenal Compensation Package** et le bouton **Claim**. Le blocage « logo seul » des essais précédents ne décrit donc plus ce dernier résultat. Aucun changement du gameplay ou du moteur de rendu.

**Claim physique toujours NOT_RUN** : aucune coordonnée autorisée avant expiration (`No inspected Claim click coordinates`), aucun clic envoyé. L'image historique ne peut pas autoriser un clic maintenant. Restent fermeture du panneau, retour des contrôles et absence de seconde attribution après Claim. L'ouverture administrative a consommé le paquet (322 entrées → 329, paquet 1 → 0), état nommé sauvegardé/runtime concordant avant Claim ; ouverture naturelle via inventaire non testée. Client : une fin de chargement, zéro ligne ERROR. Flush réussi, zéro arrêt forcé du client, superviseur fermé sans erreur et zéro serveur propre restant ; contrôle des processus le 30/10 : aucun processus du jeu/serveur actif.

Ordre de reprise : **1. nouvel essai borné Claim physique avec capture fraîche et contrôle après clic ; 2. interactions client 399/425/635/867/1025 ; 3. tirs/skills physiques simultanés ; 4. charge réelle multi-zones.** Autres lacunes : neuf missions sans contenu distribué, systèmes retirés/non distribués, autres paquets de récompenses non couverts. `exhaustive.all_items_used` reste en pause : ne pas confondre avec un test achevé. Préserver les validations Round 27–30 sans les rejouer inutilement. Release complète non certifiée.

Rapport : `research/testing/RENDER_READINESS_REMEDIATION_20261029.md`. Aucun nouveau test en jeu lancé le 30/10 pour cette clôture documentaire.


## Reprise du 29 octobre 2026 — Claim 143125 : harnais corrigé, validation visuelle bloquée

Les validations plus récentes Round 27–30 priment sur les anciennes listes : 21 donjons terminés, courses entre deux joueurs, mauvaise instance, lag partagé, redémarrage, sessions fantômes et collision 864 ont leurs preuves séparées. Aucun de ces scénarios n’a été rejoué ici ; aucune certification complète de release.

Deux corrections limitées au contrôleur de test : script de métadonnées compilable avec conservation du contrôle MVID ; comparaison exacte des GUID canoniques selon le masque protocolaire `0xffffffffffffff00`, avec nom QA et identité du processus. Aucun changement du gameplay. Le premier essai du 29/10 avait chargé le monde mais attendait à tort l’égalité de GUID typés ; ce n’est pas une panne de chargement du jeu.

Nouvel essai `live-claim-20261029T125740` : vrai client et serveurs Release .NET10, MVID chargé égal au disque, fixture dédiée ; ouverture administrative réelle de 143125, exactement 7 pièces + 1 arme auxiliaire et paquet consommé (322 entrées dont le paquet → 329, paquet absent). État nommé runtime/sauvegarde concordant avant Claim. **L’ouverture naturelle par l’inventaire n’est pas testée.**

**Claim physique BLOCKED / NOT_RUN** : capture desktop plein format soumise à deux inspections indépendantes, logo Firefall seul, aucun titre ni bouton visible. Le recentrage MCP avec attente avait été exécuté avant cette capture. Aucun clic Claim autorisé/envoyé ; fermeture du panneau, retour des contrôles et absence de double gain après Claim restent non vérifiés. Le timeout est conservé comme échec de la validation visuelle, sans faux PASS. Un ACK historique ne remplace pas cette preuve.

Journaux du dernier essai : client une fin de chargement, 0 ligne ERROR ; plage serveur conservée, 0 ligne ERR/FTL. Cela ne certifie pas tous les messages réseau : la capture wiretap exclut notamment Movement/TimeSync/Ack/Pose. Flush final réussi, aucun arrêt forcé de client ; client et trois serveurs appartenant à l’essai arrêtés, inventaire final 0 processus du jeu/serveur. Le champ « external_servers_preserved » du contrôleur désigne les serveurs du superviseur, ensuite fermés par ce dernier ; pas les anciennes identités du 25/10.

Rapport : `research/testing/PACKAGE_CLAIM_PHYSICAL_RESUME_20261029.md` ; preuves : `research/testing/runs/package-claim-physical-20261025/`. Prochaine priorité : obtenir le rendu réel pour finir Claim, puis interactions client 399/425/635/867/1025 (garage/boutique/carte/équipement), tirs/skills physiques simultanés, reprise autorisée de `exhaustive.all_items_used`. Restent aussi contenus absents/non distribués, autres paquets non couverts et charge réelle multi-zones ; les succès à deux clients ne certifient pas toute cette charge. `Firefall:OperatorContact` renseigné 29/10 (`MSDOS10 via https://github.com/toskaman/PIN/issues`) ; publication upstream reste à effectuer par le propriétaire (`! git push upstream release/2026-10-14`).


## Preuve visuelle historique complétée25/10 — refus143125 du23/10

31tests ciblés/9contrôles natifs PASS sur le gel23/10 ; message privé visible dans `Tools/testdrive/runs/captures/20261023T162536_758922400_after-package-refusal-chat.png`, flux réseau complet et données conservées. Ancien essai fermé normalement,0identité propre restante. Cette preuve est antérieure au versement implémenté Round26b ; elle ne remplace pas le statut actuel du paquet. **Claim physique reste à vérifier**, avec fermeture du panneau et aucune double attribution. Ne pas rejouer les validations déjà acquises sans changement pertinent.

## Round 30 (26/10) — BUG-0146 : sous-maillage de collision vide en 864 (erreur Havok depuis le 14/10) ignoré au lieu de perdre tout le fichier ; entrée en 864 0 ERR, `spawn.audit` 448/1003/864 PASS (`runs/mcp_20261026T163534`), 491 terminée 12 cas 0 FAIL (`runs/mcp_20261026T163915`). Ne pas rejouer sans changement du chargement des collisions.

## Round 29 (26/10) — `dungeon.multi` automatise WRONG_INSTANCE (1010 / boss de 803) et TWO_PLAYER_RACE (2 vrais clients : 1010 boss, 836 « Find the Lift » + Executioner) : 6/6 PASS en jeu, `runs/r29_multi_20261026_1136`. Round 29b : lag en instance partagée (`--relay`, 150±30 ms/sens, 1 % de perte, 2 clients) → TWO_PLAYER_RACE_LAG + LAG_PROFILE PASS, 9/9 (`runs/r29_multi_20261026_1200`) ; BUG-0144 (instance vide réutilisée sans boss) corrigé. Round 29e : pack par défaut 19 PASS/0 FAIL après les correctifs réseau, `dungeon.multi` 9/9 + `tandem.death_respawn` PASS (`runs/r29_multi_20261026_1431`). Round 29d : 21 donjons terminés dans `dungeon.matrix` avec serveur/harnais corrigés (`r29_matrix_rest2_20261026_1352` : 343 cas 0 FAIL) ; BUG-0145 (sessions fantômes après un client tué) corrigé et vérifié en jeu. Round 29c : `dungeon.matrix` abandonne l'état précédent avant de relancer une mission (faux PASS sur 502) ; 502 terminée en jeu, 12 cas 0 FAIL (`runs/r29_m502_20261026_1213`). Ne pas rejouer sans changement des missions/encounters/escouades.

## Round 28 (26/10) — dungeon.matrix EARLY_ORDER PASS en jeu (837, 838, 862, 863, 1010, 836 : étape suivante tentée trop tôt sans effet ; boss tué dès la première étape → mission terminée dans l'ordre). BUG-0143 : boss d'instance tué hors de l'arène crédite le joueur de l'instance (1010 ne bloque plus). `runs/mcp_20261026T073051`. TWO_PLAYER_RACE PASS (2 clients en escouade, 1010 et 836 : boss et étape « atteindre » en course → un seul crédit chacun, `runs/r28_two_player_race/results.md`). WRONG_INSTANCE PASS en jeu (boss de l'instance 803 tué avec 1010 active → aucun crédit ; GateKeeper en 1171 → 1010 terminée).

## Round 27 (26/10) — dungeon.matrix SERVER_RESTART PASS en jeu : 751 (étape 7) et 836 (étape 8) reprennent dans l'instance à la même étape après arrêt brutal + redémarrage de tous les serveurs et du client ; missions terminées, 0 FAIL / 154 cas (`Tools/testdrive/runs/r27b_restart_20261026_0141`).

## Round 26i (25/10) — PIPELINE RELEASE COMPLET VERT : build 0 erreur, C# 1604/1604, pytest 212, préflight OK, 16 scénarios en jeu PASS (all_items, all_machines, all_npcs 3109, all_thumpers, all_vehicles, thumping_full, missions, titan, warfront, 5 événements du monde, death_respawn).


## Round 26g (24/10) — dungeon.matrix 506+815 PASS en jeu, reconnexion 815 PASS (transport automatique vers 1100).


## Round 26e — suite complète **1596/1596** (Debug, 24/10 22:43), build 0 erreur.


## Round 26e — déchargement collisions validé en jeu : hub 331 381 statiques / 3050 Mo → Coral Forest 450 014 / 3535 Mo → retour hub : 4 chunks déchargés en 2 s, 331 381 / 2933 Mo, rayon lointain sans sol (libéré).


## Round 26e (24/10) — en jeu : 815 et 497 complètes après reconnexion ; 506/502 restaurées et retour crédité (runs r26_live3/r26_live4).


## Round 26d (24/10) — en jeu : all_machines 267/267 sans erreur client ; 838 complète sans forçage ; worldevent_lgv PASS.


## Round 26c (24/10) — dungeon.matrix en jeu : 11 missions complètes (751, 837, 497, 861, 862, 491, 863, 1010, 507, 1045, 836) ; reconnexions PASS ; échecs restants = BUG-0140 (815/506/502).


## Round 26b (24/10) — validé en jeu
- Streaming collision : rayon serveur Coral Forest wp 453 hit z 402,1 (avant : aucun sol). Capture `Tools/testdrive/runs/captures/20261024T134240_285042000.png`.
- 143125 : écran lockbox réel + inventaire (+7 pièces 8189, +1 arme 8190), capture `20261024T134712_483494700.png`.
- `release.worldevent_lgv` PASS (`runs/mcp_20261024T135255`). dungeon.matrix 751/837 complètes, RECONNECT 815 PASS (`runs/r26_live_20261024_1647`).
- Tests : 700/700 (Missions/Audit/Vendor/Movement/Bounty), audit naturel 205/278.


## Round 26 (24/10) — build 0 erreur, 1577/1577 ; message de refus 143125 (tests ciblés) ; BUG-0128 positions boss (non encore rejouées en jeu).


## Vérification ciblée du23octobre — paquet143125 (hors validation en jeu actuelle)

12 tests du code actuel .NET10 PASS,0FAIL/0SKIP ; build0erreur/1952warnings.3916 empreintes surveillées inchangées,9DLL enregistrées. Refus anti-perte41856 vérifié, **gains du paquet toujours OPEN**. Rapport : `research/testing/UNRESOLVED_REWARD_CACHE_CURRENT_VERIFICATION_20261023.md` ; TRX : `research/testing/runs/unresolved-reward-cache-current-20261023/cache-current-targeted.trx`.68/full/natif actuels NOT_RUN. Les captures historiques avant/après v2 sont des logos, pas une preuve visuelle d’ouverture/refus. Cette entrée ne requalifie aucune validation Round23–25 et évite un nouveau replay sans changement pertinent.

Mis à jour : 2026-10-16 (Rounds 19 → 23). Chaque ligne indique la preuve. Une ligne n'est à rejouer que si le code
du système concerné change. Les éléments « À FAIRE » sont listés en bas.

## Validé en jeu (vrai client prod-1962 + serveurs)
| Système | Résultat | Date / preuve |
| --- | --- | --- |
| **Aperçu 3D / Power Rating à la 1re ouverture (BUG-0156)** | 1re pression de P après connexion, gros inventaire : aperçu, Power Rating 399, Equipment Score 42 893 ; plus d'avertissement 80404 ; pack live 19 PASS | 11/11 17:32, Round 33 |
| **Boutique Red Beans (UI)** | icône HUD → achat Firecat 100 RB, OWNED, solde 171 persistant | 11/11 16:17, Round 32 |
| **Récompenses de connexion / temps de jeu** | série réelle (1), calendrier 10005 Check In → 98172, Claim jour 1 ; playtime Claim → Field Report + statusfx 6917, reprise après reconnexion (BUG-0153/0154/0155) | 11/11 16:16, Round 32 |
| **Garage par terminal (E physique)** | Character Overview complet, Réparer actif → Repair Shop ouvert ; Battleframe Station ouverte (BUG-0151) | 11/11 15:01, Round 32 |
| **Inventaire complet au login (3417 objets)** | tout l'équipement et le châssis reçus, `is_equipped` correct (BUG-0150/0152) ; suite 1773/1773 | 11/11 15:12, Round 32 |
| **Mission 635 « Battleframe Loadout » (entrées physiques)** | P → OpenedLoadout ; glisser l'arme dans Primaire → complétée (+500 XP), persistante après redémarrage | 11/11 14:08, Round 32 |
| **Loadout / garage (BUG-0149)** | slots remplis à l'ouverture, aperçu 3D visible ; secondaire + réacteur équipés par glisser-déposer, conservés après redémarrage | 11/11 14:13, Round 32 |
| **Glisser-déposer garage avec liaison d'événement différée (BUG-0156)** | 1re ouverture après connexion : aperçu 3D, Power Rating 399, score 42 893 ; arme secondaire échangée par glisser-déposer physique puis remise ; 0 ERR serveur ; pack live 19 PASS | 12/11 14:21, Round 34 |
| Suite .NET complète Round 32 | **1771 PASS / 0 FAIL** ; pack live 19 PASS | 11/11 14:05 |
| Transfert multizone 448→1030→448 | Chargement 13,7 s / 5,9 s, PlayerReady, Playing | 14/10, Round 21, `live_20261014T125828` |
| Mission 425 (garage) | SIN/interact/terminal_sin n'avancent plus ; étape 2 conservée après reconnexion | 14/10, Round 22 |
| Reroll Elite | `EliteLevels_RerollCompleted` reçu (3 cartes) | 14/10, Round 22 |
| Cartes Elite (`AdditionalInfo=[niveau]`) | plus aucune erreur « Found 0 uint data entries » au login/reroll | 14/10 22:28, Round 22e |
| Index réseau des objectifs (0-based) | plus aucun « objectiveIdx … found in order » ni « Could not find objectives for Mission 472 » | 14/10 22:28, Round 22e |
| Comptes stricts | 2 vrais clients (testdrive/testdrive2) en jeu sans 4xx ; requêtes non signées → 401 | 14/10, Round 22 |
| Portes (terminaux 3396/3397 + 3 autres) | interaction client `Player.BeginInteraction` → ShutterDoorPassage, 5 portes ouvertes | 14/10, Round 22 (all_machines) |
| Charge (Dreadnaught) — caméra libre après usage | validé en jeu par l'utilisateur (haut/bas/gauche/droite, sensibilité normale) | Round 22k |
| Donjons 838 / 836 (contenu dirigé approximatif) | parcours complet en jeu : 838 22/22 étapes + boss Ogrix + récompenses ; 836 14/14 étapes + Executioner ; 537 tests | Round 22l |
| Escouades | invitation, acceptation, départ, promotion, exclusion | Round 19 |
| Roster d'escouade (niveau, frame, genre, élite) | Squad.GetRoster complet des deux côtés (2 clients réels) via PlayerStateDetails (chat AltType 5/6) | Round 22j |
| Partage de kill d'escouade (13.11) | mission 306 complétée pour les deux membres | Round 19 |
| Marketplace | mise en vente objet unique (escrow durabilité/module), frais 5 % / 10 %, ordres d'achat | Round 19 |
| Inventaire | compteur de poids 14/155 → 14/165 après extension | Round 19 |
| Boutique Red Beans | achat extension d'inventaire, id personnage via `window.Red5` | Round 20 |
| Équipement | demandes invalides refusées (Result 0), slot/type/propriété vérifiés | Round 20 |
| Loot | ramassage Crystite | Round 19 |
| Dialogue courrier 11138→11139 (P1-3) | joué en jeu : le client détecte la boucle de données (« Dialog Script 11138 creates an infinite loop. Ending script at 11139 ») et l'arrête après 11139 ; pas de boucle visible | 14/10 23:57, Round 22f |
| Terminal de porte 3396 à 0,9 m | le serveur répond `AddOrUpdateInteractives` (type 0B GenericHold, 2000 ms) à chaque requête ; le client alterne ON_INTERACT_AVAILABLE/UNAVAILABLE (contrôle de visée/orientation côté client) — touche E physique non testable sans contrôle du PC | 14/10 23:58, Round 22f |
| **Certification multi-clients** : 6 vrais clients (6 comptes, dont 4 créés par le flux client en mode strict) répartis 2/2/2 sur 448, 1030 et 162 | tous Playing ; `tandem.*`/`protocol.*` PASS pour chacun (8–10 PASS, 2 SKIP) ; combat PNJ réel en 162 (20 PNJ) ; 10,8 min de charge : lag tick 31–33 ms, mémoire gérée ~205 Mo stable, **0 ERR/FTL** serveur | 15/10 00:52–01:03, Round 22g |
| **Lag réseau simulé** : relais UDP (Matrix 26000→25000, jeu 26001→25001) 40±10 ms par sens (RTT ~95 ms), 1 % de perte ; ports publics via `ServerData/public_ports.json` | connexion, monde, 15 scénarios `tandem/protocol/agent` PASS, transfert 448→1030 en 4,2 s, paquets perdus retransmis sans déconnexion | 15/10 01:08, Round 22h |
| **Endurance > 1 h** : 2 clients en 448 + 16 PNJ, 60 min continues (Round 22j, 15/10 14:01–15:01) : working set 2044→1850 Mo, GC 210→200 Mo, 0 ERR/FTL | validé |
| **Endurance** : 2 clients en 448 + 16 PNJ, 27 min continues | lag tick 31 ms stable, mémoire gérée 173–206 Mo (pas de fuite), working set ~2,1 Go stable, 0 ERR/FTL serveur | 15/10 01:11–01:38, Round 22i |
| **Porte Verides intérieure — touche E physique** (SendInput, client réel) | terminal 3397 → effet local 11488 (porte animée, joueur seul) → `ShutterDoorPassage` : verrou 3 s puis ForcedMovement de l'autre côté, permissions rétablies — séquence identique à la capture retail 2016 (2019,68 s → 2022,67 s) | 16/10 22:46, Round 23 |
| **Plateforme planeur (pad 2122) — chaîne retail** | marcher sur le pad : le client envoie `LocalProximityAbilitySuccess` 793655 → ability 37482 → effets 1051/2458/7081 → 3418/3417 (glider + HUD), ForcedMovement **Type 5** vitesse (0,0,30) comme le retail (Type 5, (0,0,33) sur 35181) ; plus d'auto-lancement serveur | 16/10 22:40, Round 23 |
| **Mission 471 complète** | pad → « Use the Glider Pad » ; course 6 anneaux démarrée par le lancement ; 6/6 anneaux → 471 complétée (+1250 XP, 125 Crystite) | 16/10 22:41, Round 23 (anneaux traversés par téléportation fixture ; positions d'anneaux approximées, voir BUG-0071) |
| **Tir / compétence / rechargement par entrées physiques** (souris gauche, touche 1, R via SendInput) | `SelectWeapon` → `FireBurst` → 13× `FireWeaponProjectile` → `FireEnd` ; `ActivateAbility` slot 0 (35366) ; `ReloadWeapon` puis `FireCancel` pendant le rechargement — tous traités côté serveur, 0 ERR/FTL | 16/10 22:49, Round 23 |
| **Spawn tables (invocations)** | Hisser Queen 1029 + ability 34415 → 3 Hisser Broodling créés (1 → 4 PNJ) ; 8 invocations reconstruites (voir APPROXIMATION_REGISTER), autres tables no-op journalisé | 16/10 22:52, Round 23 (serveur) |
| **Mission 472 « Retake the SIN Server Core » de bout en bout** | 3 Strifebringers (2102) → 3/3, base 709, 710, terminal SIN 3200 (1 seule étape), sorties 711/613/712/499 une par une, Corporal Platt → mission complétée (BUG-0102) | 17/10 04:05, Round 23 (fixtures téléport/interaction serveur) |
| **Mission 473 « Assist the Accord Thumper »** | défense 180 s au site 691 avec vagues d'Aranha toutes les 45 s, joueur immobile → complétée (+2000 XP, 200 Crystite, Personal Thumper 75117) (BUG-0103) | 17/10 04:14, Round 23 |
| **Mission 474 « Investigate the Melding Signature »** | arcporter 613 → groupe mêlé (4) au site 614, tué → LGV de Fuller → complétée (+2500 XP, 250 Crystite) (BUG-0104). Chaîne NPE 470→474 complète en jeu | 17/10 04:18, Round 23 |
| **Mission 470 « Investigate Verides SIN Relay Station »** | 777 → 2640 (1 étape) → 2742 (1 étape) → 776 → complétée | 17/10 04:46, Round 23 |
| Suite .NET complète après Round 23 | **1542 PASS / 0 FAIL / 0 SKIP** (5 min 34 s) | 17/10 04:44 |
| **Missions 469 / 633** | 469 : tour SIN → interface → complétée ; 633 : LGV 716 → défense 718 (vagues au niveau du joueur, survécu) → 691 → complétée (+500 XP) | 17/10 05:00, Round 23 |
| **Mission 508 « Investigate Chosen Presence »** | 17 waypoints → Executioner (2332) apparu/tué → contrôles de porte (seul le terminal 3492 valide) → complétée (BUG-0105) | 17/10 05:05, Round 23 |
| **Chaîne NPE 23 complète** (469, 475, 470, 471, 472, 633, 508, 851, 636, 849) | chaque mission jouée/validée en jeu Round 23 ; 851 ramène à Copacabana, 849 donne le Cobra XLR, enchaîne sur 815 (BUG-0106) | 17/10 05:18, Round 23 |
| **815 Everything Is Shadow** (WARCOM, zone 1100) | glider → transport 10 s → instance → boss Chosen Shadow Operative → retour → +9000 XP, enchaîne 867 ; ré-entrée après redémarrage OK (BUG-0107) | 17/10 05:55, Round 23 |
| **867 / 866 / 869** (réparation, perks, salvage/augmentation) | événements serveur réels (RepairRequest, SlotModuleRequest, SalvageRequest, ExecuteTinkeringPlan) → missions complétées, chaîne jusqu’à 817 (BUG-0108). UI garage à confirmer manuellement | 17/10 06:20, Round 23 |
| **817 Bathsheba** (zone 1104) et **495 Crash Down** (zone 1003, file 2101) | transport/file → contenu dirigé/boss → retour → missions terminées, chaîne vers 743 (BUG-0109) | 17/10 09:18, Round 23 |
| **743 Razorwind** (zone 1102) | Cato → transport → contenu dirigé → wp727 → fin, +11000 XP, enchaîne 1025 (BUG-0110) | 17/10 09:32, Round 23 |
| **1025 Red Bean Store** | ouverture boutique (pont) + achat glider pad 86514 (5 RB) → mission terminée, enchaîne 751 ; 866/867 via SetPerks/Repair (BUG-0111). UI boutique à confirmer manuellement | 17/10 10:02, Round 23 |
| **751 No Exit** (zone 1117) | Cato → transport → wp738 → vagues → +12000 XP, enchaîne 837 (BUG-0112) | 17/10 10:14, Round 23 |
| **837 Safehouse** (zone 1113) | Hammer (sans PNJ) auto → transport → arrivée → ligne cachée → attend niveau 15 (BUG-0113) | 17/10 10:18, Round 23 |
| **837 fin (niveau 15)** et **810 WARCOM** (zone 1101) | 837 terminée au niveau 15 ; 810 Mullen auto → transport → contenu dirigé → +16000 XP, enchaîne 850 (BUG-0114) | 17/10 10:32, Round 23 |
| **850** (module + agent wp788) et **868** (défense thumper) | événement module → proximité → +45000 XP ; 868 restauré → timers → vague → terminée (BUG-0115) | 17/10 10:36, Round 23 |
| **747 Catch of the Day** (zone 1134) | niveau 17 → Harrelson → transport → 2 lignes d’entrée → Behemoth → +16000 XP, enchaîne 742 (BUG-0116) | 17/10 10:46, Round 23 |
| **742 Off the Grid** (zone 1106) | Harrelson → transport → contenu dirigé → +18000 XP, enchaîne 497 (BUG-0117) | 17/10 10:55, Round 23 |
| **497 Prison Break** (zone 1155, file 2121) | Song → instance → niveau 20 → Warden → achat battleframe → +12000 XP, enchaîne 861 (BUG-0118) | 17/10 11:00, Round 23 |
| **861 Faulkner** (zone 1154) | niveau 23 → Prince → transport → contenu dirigé → +23000 XP, enchaîne 506 (BUG-0119) | 17/10 11:11, Round 23 |
| **506 Icebreaker** (revalidé) et **862 Agrievan** (zone 803) | 506 → +20000 XP ; 862 niveau 28 → Finch → transport → contenu dirigé → Agrievan → terminée (BUG-0120) | 17/10 11:16, Round 23 |
| **491 Unearthed** (zone 864, file 2102) | niveau 30 → LeRoy → instance → Colossus → terminée (BUG-0121) | 17/10 11:27, Round 23 |
| **863** (zone 1151) et **entrée directe Sertão** | 863 Bruce (FOB Sagan) → transport → double boss → +33000 XP, enchaîne 502 ; entrée sans avant-poste → avant-poste d’arrivée, plus de renvoi vers New Eden (BUG-0122) | 17/10 11:31, Round 23 |
| **502** (revalidé) et **1010** (zone 1171) | 502 → retour Sertão sans renvoi, +22000 XP ; 1010 niveau 38 → Dunai → transport → 2 lignes d’entrée → Gatekeeper → terminée (BUG-0123) | 17/10 11:44, Round 23 |
| **507, 536, 1045** (fin de campagne Accord) | 507 Rasheed → Razor’s Edge → +25000 XP ; 536 dropship wp703 ; 1045 balise auto → transport 1181 → Septix → terminée (BUG-0124) | 17/10 11:56, Round 23 |
| **Voix et scripts originaux des missions** (Round 24) | dialogues client joués (portrait + sous-titres) ; 810 et 837 rejouées avec leur script d’origine de bout en bout (BUG-0125) | 17/10 14:39, Round 24 |
| Téléportation zone 12 | refusée (garde `IsPlayableZone`) | Round 20b |

## Validé par balayage automatique exhaustif (TestDrive, vrai client)
| Balayage | Résultat | Preuve |
| --- | --- | --- |
| `exhaustive.all_abilities` | PASS | `mcp_20261014T130039` ; re-PASS après correctif Charge (Round 22k, `r22k_abilities`, + all_deployables 3902/3902, 401 tests unitaires) |
| `exhaustive.all_deployables` | 3902/3902 PASS | `mcp_20261014T141322` |
| `exhaustive.all_npcs` | 3109/3109 PASS | `mcp_20261014T144341` ; re-PASS Round 22k (`r22k_world`) |
| `exhaustive.all_thumpers` | 61/61 PASS | `mcp_20261014T151331` ; re-PASS Round 22k (`r22k_world`) |
| `exhaustive.all_machines` | 1er passage : 180+ machines OK ; 2e passage (`machines_r22`) : **AccessViolation GameServer** dans Bepu BroadPhase après ~96 machines → correctif (verrou `SimulationGate` + gardes NaN/double corps), 3e passage `machines_r22b` : **PASS 267/267, 0 erreur/exception serveur** | Round 22f ; 267/267 re-PASS Round 22k (`r22k_machines2`) |
| `exhaustive.all_items` | 60125/60125 objets créés/retirés, 0 exception serveur ; seul échec : le client a cessé de répondre quelques fois sous la charge (agent revenu) | `exh_r22` |
| `exhaustive.all_items_used` | 25 950 objets utilisés/équipés, 0 échec (arrêté à l'id 104649 à la demande du propriétaire, à reprendre) | `exh_r22` |
| Scénarios standards (agent/protocol/tandem/release) | 18 PASS, 5 SKIP structurels | Round 21 |

## Validé hors jeu (build / tests / paquet)
| Élément | Résultat |
| --- | --- |
| Build Release .NET 10 | 0 erreur ; serveurs en runtime 10.0.9 sans erreur |
| Tests ciblés (filtre `r13/test_filter.txt`) | 356/356 sous net10.0 |
| Identité des objets entre connexions | tests synthétiques + 2 personnages réels (257/258 objets) |
| Paquet portable `D:\DevBackups\pin_pkg_r22_net10` | Initialize OK, Smoke PASS, `StartServers.bat` lance les 3 serveurs |
| Effacement RGPD `--erase-account` | testé sur copie de ServerData |
| Pages légales `/legal/privacy`, `/legal/terms` | HTTP 200 |
| Dépendances NuGet signalées | résolues (Caching.Memory 9.0.20, SQLitePCLRaw 3.0.2) |
| Git | branche `release/2026-10-14` (a7e7e84, 1bffa30, f30bf0c) |

## Connu et accepté (ne pas rechercher à nouveau)
- « Failed to find the current battleframe in the elitelevels cache » au login : RE client 0x8d7a80 / 0x8a09d4 — le cache est
  remis à zéro à l'« Entering match » côté client puis rempli au ClientReady ; erreur transitoire unique, sans effet.
- `OnInventoryEntryChanged` (PaperdollSlotting) pendant les balayages : bug Lua retail (widget absent) — garde ajoutée dans
  `client_patch/.../PaperdollSlotting.lua` et dans l'installation locale.
- 404 AssetStream 00180091/00213608.bnk, « visual record 0 », poses/omesh manquants : fichiers absents de l'installation client.
- `all_battleframes` : l'API Lua de changement de loadout exige une action utilisateur ; limite du harnais.
- Station de réparation Copacabana : positions issues des captures 2016, interaction serveur présente.

## À FAIRE (non validé)
- **Round 25 (20/10)** : `exhaustive.all_items` **PASS 60 125/60 125** (runs `release_20261019_2240` + `r25_all_items_resume`, client relancé 6× automatiquement). Spawns : 21 entrées d'instance + 21 respawns OK, 173 waypoints audités (BUG-0137), 4 corrigés. Spawn tables 23/77 (205723 et 627073 vérifiés en jeu).
- (historique) `exhaustive.all_items` relancé le 19/10 (`Tools/testdrive/runs/release_20261019_2240`) : **FAIL**, 21 700/60 125 objets, client sans réponse vers les ids 99904 et 100104 (timeout agent). À reprendre à partir de 100104 après diagnostic du blocage client (reporté à la demande du propriétaire).
- Round 25 (20/10) : scripts/voix d'origine branchés pour les 12 instances restantes (BUG-0125). Validé en jeu : 836 complète (séquences lignes 2-13, voix Fuller/Aero, vagues Chosen, outro, +17 000 XP) et démarrage de la séquence 1045 (Dr Fong). Les 10 autres : tests unitaires seulement, à jouer ligne par ligne. 495 : textes d'instance absents des données client.
- Collisions serveur hors hubs : `LoadMapsCollision` reste `false` par défaut (vérifié 20/10).
- Tirs/skills : validés par entrées physiques (Round 23) ; plusieurs clients simultanés en entrées physiques non faisable sur un seul poste (un seul focus fenêtre).
- Contenu donjons (portes/consoles 838…) ; spawn tables : 8 invocations reconstruites (Round 23) ; inventaire 19/10 : 77 capacités, 20 tables reconstruites au total (12 ajoutées le 19/10, voir APPROXIMATION_REGISTER), le reste sans texte source.
- [x] `Firefall:OperatorContact` renseigné (29/10, `MSDOS10 via https://github.com/toskaman/PIN/issues` ; `/legal/privacy` affiche le contact, `/legal/terms` idem).

## Outils / infos de reprise
- Ports publics (NAT, relais de lag) : `ServerData/public_ports.json` (`{ "Matrix": p, "GameServer": p }`) ; le fichier de test a été renommé `public_ports.json.lagtest-disabled`.
- Balayages longs : `python -m Tools.testdrive run <scénarios> --all --launch --out <dossier>` lancé hors MCP ; ne pas faire d'autres appels MCP pendant ce temps.
- Lag : outils MCP `network_start` (relais 26000→25000 et 26001→25001) + `public_ports.json`.
- Comptes de test : testdrive@ … testdrive6@pin.local / testdrive (personnages Ares Operative, AresWingman, AresThird…AresSixth).
- Git : branche `release/2026-10-14` poussée vers `origin` (29/10 `3a413bb`), `upstream` à faire par le propriétaire.
- 2026-10-18 Round 24b: `dungeon.walkthrough` (21 missions) + `spawn.audit` (36 zones, real client) - BUG-0131 fixes; re-verification run `Tools/testdrive/runs/r24b_verify`.
