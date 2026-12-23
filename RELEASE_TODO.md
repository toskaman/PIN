# RELEASE_TODO — PIN (Firefall prod-1962)

## Round 35 — 16 novembre 2026 — launcher client (patch / restauration / jouer)
- [x] **`Tools/PinLauncher` : `PIN-Launcher.exe`** (WinForms .NET Framework 4.8, inclus dans Windows 10/11 → aucun runtime à installer chez les joueurs ; patch client embarqué). Boutons Installer/réparer, Restaurer le jeu d'origine, Ouvrir les sauvegardes, **JOUER** ; détection Steam (registre + `libraryfolders.vdf`) ; test TCP 4400 avant lancement ; liens confidentialité/CGU ; relance en administrateur si l'écriture est refusée.
- [x] **Sauvegarde/restauration** : chaque fichier remplacé est copié (vérifié SHA-256) dans `<Firefall>\_PIN_Backup\` avant toute écriture, avec `manifest.tsv` (existait/empreinte d'origine/empreinte installée). Restauration = originaux remis et vérifiés, fichiers et addons ajoutés supprimés, exe ramené à son SHA d'origine. Les addons déjà présents chez le joueur (même nom) sont sauvegardés et rendus.
- [x] **`FirefallClient.exe` n'est plus redistribué** : patch de 8 octets en place, réversible (octets d'origine relevés sur `_backups\bin\FirefallClient.exe.original`, B04C… ↔ 9EB5…). Exe inconnu → refus, rien n'est modifié.
- [x] Changement de serveur : les deux `firefall.ini` sont régénérés depuis le modèle (OperatorHost, AssetStream, VTRemote, DevMatrixAddress, MatrixOverride), marqueur `; Managed by PIN Launcher`.
- [x] États détectés : d'origine, installé, mise à jour du patch disponible, endommagé (vérification Steam → réparation en 1 clic), patché par l'ancien `Install-ClientPatch.ps1` (pris en charge ; originaux inconnus laissés en place à la restauration), version inconnue.
- [x] **Tests** : `Test-Launcher.ps1` 21/21 sur dossier jetable avec le vrai exe d'origine (restauration identique octet pour octet, 2 fois) ; `Tests/ReleaseScripts/test_pin_launcher.py` (6 tests, cycle complet si `PIN_ORIGINAL_CLIENT_EXE`) ; **pytest complet 396 PASS / 3 SKIP**. Build 0 erreur / 0 avertissement.
- [x] **Essai réel sur l'installation E:\** : installation par le launcher → client lancé avec `--host=127.0.0.1` → écran de connexion PIN, connexions TCP établies vers 4400, 4401 et 4402 (découverts via l'Operator) ; puis restauration + re-patch dev de l'exe → **30 898 fichiers identiques à l'instantané SHA-256**, `firefall.ini` de dev rendus à l'identique. Capture `Tools/testdrive/runs/captures/20261116T004912_*_pin_launcher_first_launch.png`, rendu UI `_scratch/launcher_ui.png`.
- [x] Paquet joueurs : `Tools/PinLauncher/Build-ClientPackage.ps1 -ServerHost <adresse>` → `dist/PIN-Client.zip` (exe + LISEZMOI). Refuse tout fichier TestDrive. `RELEASE.md` mis à jour.
- [ ] Ce poste : les Lua d'origine du client n'existent plus nulle part (E:, D:, Y:, Z: parcourus ; `D:\FAST-STORAGE` et `E:\Firefall-Public-Release-20261104` = anciens patchs). Sans incidence pour les joueurs (installations vierges).
- [x] **Refonte visuelle + tout en anglais (16/11, soir)** : WPF (.NET 4.8, toujours un seul exe sans runtime), fenêtre sans bordure aux coins arrondis Windows 11, ciel de New Eden (étoiles, mur du Melding qui dérive, limbe de planète, météore occasionnel), nom du serveur en Unbounded Black rempli par le Melding animé, interface en Geist (polices OFL embarquées + licences livrées), bouton Play ambre unique qui sert de barre de progression, dialogues et notifications intégrés (plus de MessageBox), latence serveur affichée, animations coupées si Windows les désactive. Nouvelle icône (éclat de crystite). Textes moteur/CLI/README joueurs en anglais (`PlayerReadme.txt` → `README.txt` du paquet). Rendus hors écran `--screenshot --view=main|busy|dialog|log` : `_scratch/launcher_ui_*.png`. Corrigé au passage : statut lu depuis un thread de travail (message d'erreur Windows affiché à la place de l'état).
- [ ] À faire : signer l'exe (SmartScreen/antivirus), mécanisme de mise à jour du launcher, webhooks patchlog/preview non postés (URL non disponibles dans cette session).

## Round 34 — 12 novembre 2026 — passe de release, glisser-déposer rejoué, patch client resynchronisé
- [x] **Passe complète rejouée sur l'arbre courant** : build Release 0 erreur / 0 avertissement, **suite .NET 1779/1779**, pytest 390 PASS / 3 SKIP, préflight sans BLOCK (REVIEW : arbre non commité → commit de ce round ; journal serveur → relu, voir ci-dessous). Sorties : `_scratch/r33/*_final.txt` (horodatées 12/11 14:07–14:15).
- [x] **Pack live par défaut : 19 PASS / 0 FAIL / 4 SKIP** (SKIP attendus : entrée capacité/tir sans API Lua, paramètre d'objet absent, aucune mission active). Rapport `Tools/testdrive/runs/mcp_20261112T141600/report.md`.
- [x] **Glisser-déposer d'équipement rejoué avec la liaison d'événement différée (reste du Round 33)** : personnage « Ares Operative » (~700 objets), première pression de P après connexion → aperçu 3D, Power Rating 399, Equipment Score 42 893 (capture `r34_first_open`) ; glisser-déposer physique (bouton maintenu, déplacement réel) d'une arme secondaire de la liste vers le slot Secondaire → slot et liste échangés (`r34_after_drag_secondary`) ; glisser-déposer inverse → état d'origine, score 42 893 après réouverture (`r34_after_drag_back`, `r34_reopen`). Journal GameServer de la session : **0 ERR/FTL**.
- [x] **Journal serveur du 11/11 relu (REVIEW du préflight)** : 0 ERR, 0 FTL ; avertissements connus uniquement (BaseStatModifier 51/52, InventoryType Powerup/Blueprint, RollMode 2, hub TestDrive actif en session de test).
- [x] **Zip du patch client resynchronisé** : `client_patch/Firefall_Client_Patch_PIN.zip` contenait encore les README sans les lignes Garage.lua / PaperdollSlotting ; les deux README du zip sont maintenant identiques au dépôt (54 entrées, les 52 autres fichiers déjà identiques octet pour octet aux sources). SHA-256 `4AA34F9DE84A0342E6C00A8EFB8DFB2CE3DB41A1470F5071687CB62D417F42F7`. Ancienne archive : `_scratch/r34/Firefall_Client_Patch_PIN.before_readme.zip`.
- [ ] Laissé volontairement en l'état (non bloquant, toucher la séquence de connexion sans besoin serait un risque) : `PlayerReady` reçu deux fois à la connexion (le client l'envoie ~0,2 s après EnterZoneAck puis à la fin de l'écran de chargement, 11–17 s plus tard ; inventaire complet envoyé 3 fois) ; avertissement client « Failed to load calendar entries from data id 10005 » (le calendrier fonctionne en jeu) ; message serveur « Too many items… clamping » trompeur depuis BUG-0150 (le surplus part bien en paquets partiels).
- [ ] Reste hors de portée d'une session sur ce poste : ACT-109 (multi-postes), ACT-106/112 (données externes absentes du client), push upstream (propriétaire), redirection de ports/pare-feu et essai depuis une autre connexion Internet, ACT-101 (audit naturel 210/278 ; les 68 restantes sont les instances d'histoire couvertes en assisté par `dungeon.matrix`, les interactions client 399/425/867/1025 à jouer à la main, et les missions non proposées, sans contenu distribué ou hors saison — détail dans `research/testing/MISSION_NATURAL_AUDIT.md`).

## Round 33 — 11 novembre 2026 (soir) — aperçu 3D à la 1re ouverture, points de mérite, tests instables
- [x] **BUG-0156 aperçu 3D / Power Rating vides à la 1re ouverture après connexion — corrigé et vérifié en jeu** (personnage « Ares Operative », ~700 objets : aperçu, Power Rating 399 et Equipment Score 42 893 dès la première pression de P ; capture `r33_first_open_bug0156_fixed`). Cause mesurée par instrumentation du composant : une rafale de plusieurs centaines d'`ON_INVENTORY_ENTRY_CHANGED` à la connexion (gros inventaire) fait que le composant ne reçoit plus **aucun** message d'un autre composant (ni `panel_open`, ni Liaison/WebCache, ni événement `MY_*`) alors que ses callbacks et les événements moteur continuent. Mesures : 234 événements = OK (personnage neuf), 301 = composant sourd ; sans la liaison XML, tout arrive. Correctif (patch client) : `PaperdollSlotting.xml` ne lie plus l'événement, `PaperdollSlotting.lua` le lie au premier `panel_open`. Copie installée + zip du patch + README mis à jour ; test `test_paperdoll_inventory_event_binding.py`. L'essai précédent (événement `MY_PIN_PANEL_MESSAGE` dans Loadout.lua) était sans effet : retiré, fichiers conservés dans `_scratch/r33/bug0156_event_attempt`.
- [x] **Points de mérite Accord (80404) stockés comme objets** : chaque point devenait une entrée d'inventaire (707 entrées sur le personnage de test, avertissement client « Found resource item 80404 in the items pile » ×5656 par connexion). `AddItemOrResource` range désormais en ressource les objets de base marqués ressource dans la SDB (drapeau 0x10) ; les entrées déjà sauvegardées sont regroupées au chargement. Limité aux objets de type de base (les consommables/modules marqués gardent leur traitement). Tests `ResourceFlaggedItemTests`. Vérifié en jeu : plus d'avertissement 80404.
- [x] **Tests instables `DailyStreakTests` (2 échecs sur la suite complète)** : dépendaient d'un calendrier de connexion laissé chargé par un autre test (état statique). `DailyLoginCalendar.Override` restaure l'état ; les deux classes de test sont isolées.
- [x] **Outil MCP `bind_key`** : refuse une action/catégorie inconnue ou un code de touche non numérique au lieu de créer une liaison vide ; agent TestDrive réinstallé.
- [x] Passe complète après ces changements : build Release OK, **suite .NET 1779/1779**, pytest 390 PASS / 3 SKIP, préflight sans BLOCK (2 REVIEW : arbre non commité, journal serveur à relire) ; pack live par défaut 19 PASS / 0 FAIL. Sorties dans `_scratch/r33/*_final.txt`. `_scratch/claude_stage/release_run.ps1` relance désormais cette passe (build, tests .NET, pytest, préflight).
- [ ] Non rejoué ce soir : glisser-déposer d'équipement dans le garage avec la liaison d'événement différée (validé Round 32 avec le même gestionnaire).
- [ ] Observé, non traité : « Client ready » reçu deux fois à la connexion (inventaire complet renvoyé 3 fois) ; avertissement client « Failed to load calendar entries from data id 10005 » ; un inventaire > ~250 entrées envoyé d'un bloc reste capable de rendre sourd tout composant qui écoute `ON_INVENTORY_ENTRY_CHANGED` (côté retail : `Durability` seulement).
- [ ] Reste : ACT-101 (missions PARTIAL, audit naturel 210/278), ACT-109 (multi-postes), ACT-106/112 (données externes), push upstream (propriétaire). Travail non commité (dont les changements du 1er au 5 novembre).

## Round 32 — 11 novembre 2026 — loadout 635, garage, suite complète
- [x] **Suite .NET complète : 1771/1771 PASS** (build Release OK) ; pytest TestDrive 179 PASS/2 SKIP ; harnais Lua ClientPanel 7 PASS/2 SKIP (extraction native `_scratch/gui_lua` absente → skip explicite) ; pack live par défaut 19 PASS/0 FAIL.
- [x] **Mission 635 complète en jeu par entrées physiques** : touche P → `OpenedLoadout` (rang 0), glisser-déposer du RC-01 Wendigo dans le slot Primaire → rang 1, mission complétée (+500 XP, récompense, enchaîne 167). Persistance vérifiée après redémarrage complet serveurs+client (635 non relancée).
- [x] **BUG-0149 loadout vide** : l'écran Character Overview affichait « Drop to equip » sur tous les slots (le rafraîchissement à l'ouverture dépendait du widget LoadoutToggle absent de ce build). `PaperdollSlotting.lua` rafraîchit les slots sur `panel_open` ; copie installée + zip du patch client mis à jour ; test `test_paperdoll_panel_open_refresh.py`. L'aperçu 3D du personnage s'affiche (plus de texture à damier).
- [x] **Garage (équipement)** : secondaire et réacteur équipés par glisser-déposer physique, score d'équipement mis à jour, loadout conservé après redémarrage (primaire, secondaire, module châssis). 0 ERR serveur.
- [x] Test MPU `run_mpu_queue_tick_test.py` aligné sur l'URL multijoueur `?cid=`.
- [x] **BUG-0150 inventaire > 764 objets** : le paquet d'inventaire complet coupait arbitrairement ; le châssis et l'équipement porté pouvaient manquer côté client (aperçu vide, « Requires Mammoth » en rouge, slots OS/torse/bras/jambes/capacités vides). Équipé + châssis envoyés d'abord, le reste en paquets partiels (254) → le client reçoit tout (vérifié : tous les slots remplis dès la connexion).
- [x] **BUG-0152** : l'équipement restauré n'était pas marqué « équipé » (`is_equipped=false` après chaque connexion, armes portées aussi listées dans l'inventaire). Corrigé à l'envoi de l'inventaire ; vérifié en jeu.
- [x] **BUG-0151 garage** : terminal garage (touche E physique) → Character Overview **vide** (autorisation du terminal écrite 2× → l'UI ouvrait/fermait le panneau). Dé-doublonnage serveur (même terminal < 2 s) → panneau complet. Et `Garage.lua` (patch client) : l'id du terminal arrive comme entity id, `tonumber()` donnait nil → « Garage Required » sur Réparer. Corrigé : bouton Réparer actif, **Repair Shop s'ouvre** (liste vide : le client prod-1962 n'expose pas de durabilité sur cet équipement). Battleframe Station (changement de frame) ouverte par E physique.
- [x] Suite .NET **1773/1773** ; pack live 19 PASS ; 0 ERR serveur.
- [x] **Boutique Red Beans (UI en jeu)** : ouverte depuis l'icône du HUD, achat physique du Firecat (100 RB) → « Purchase complete », bouton OWNED, solde 271 → 171, frame persistée.
- [x] **BUG-0153 connexions consécutives** : le panneau affichait toujours « 7 consecutive logins » et proposait Claim sur les jours 2-7 (refusés par le serveur). La vraie série est envoyée ; jour 1 réclamé en jeu (+250 86704).
- [x] **BUG-0155 calendrier de connexion** : le calendrier 10001 n'avait d'objet que pour quelques jours (aucun « Check In »), et le serveur payait 500 Crystite + 93675 fixes. Calendrier 10005 (un objet par jour) chargé côté serveur et payé à l'identique de l'affichage (même projection RepeatMode vérifiée sur 31 jours) ; Check In en jeu → 98172 x1 + 1 RB.
- [x] **BUG-0154 récompense de temps de jeu** : chaque apparition forçait l'état ROLLED sans résultat → « Claim reward! » ne faisait rien et le client tentait un commit automatique (« Requires user interaction »). Minuteur STARTED, roll/commit validés, palier suivant après 15 min, progression conservée en cas de reconnexion le même jour. En jeu : Claim → Field Report (récompense + 14:52), +10 % Crystite (statusfx 6917), après reconnexion palier 1 à 886 s.
- [x] Suite .NET **1777/1777**.
- [ ] Ouvert : aperçu 3D du personnage (damier) et Power Rating vides à la 1re ouverture après connexion, OK après /reloadui (diagnostic 11/11 : Loadout poste bien `panel_open` à `PaperdollSlotting:Main`, mais aucun message — ni PanelFrame ni Liaison, ni via le harnais — n'atteint le composant, alors que son chargement se termine ; tentatives Deselect/Liaison sans effet, retirées ; jeu et dépôt remis à l'état du commit 4e6749b). Boutique : action ToggleStore sans touche par défaut dans le client et icône HUD inaccessible (fenêtre au-dessus) → non testée cette fois (achat validé Round 20/23). Outil MCP `bind_key` : ajoute des entrées vides au lieu de lier (à corriger).
- [ ] Reste : aperçu 1re ouverture, boutique (ACT-108) ; ACT-109 (multi-postes), ACT-106/112 (données externes), push upstream (propriétaire).

## Round 31 — 9 novembre 2026 — travail sans client (collisions, audit missions, MCP)
- [x] **ACT-104 collisions** : précalcul complet des caches de collision de **toutes** les zones (281 chunks, 3 118 171 statiques, 0 échec ; avant : 12 caches). Les pièces convexes plates (sols/panneaux) devenaient des boîtes en diagonale : extrusion de 5 cm le long de leur normale (BUG-0147). **400 → 15** pièces approximées (15 vrais volumes en boîte englobante). Cache v4.
- [x] **Audit missions naturel** : le harnais fait apparaître les PNJ placés aux avant-postes comme un vrai shard (Platt, Oilspill, Harrelson…). **208 → 210/278** (472, 496 complètes) ; les missions Accord avancent jusqu'à leurs étapes d'instance (couvertes par `dungeon.matrix` en live).
- [x] **MCP** : les payloads de timeline > 4096 caractères sont conservés en entier sur disque (`testdrive_spill/`, 2000 derniers fichiers) et l'entrée porte le chemin `full`.
- [B] **ACT-106 spawn tables** : les 54 tables restantes n'ont ni nom ni description ni contenu côté client ; reclassées bloquées (données externes), pas d'invention.
- [x] Streaming de collision vérifié en jeu hors hub (5 chunks, sol serveur = client).
- [x] Matrice donjons live : 21/21 missions, 786 cas, 638 PASS / 96 N/A / 51 ASSISTED / 1 FAIL harnais (corrigé). Restent les familles multi-clients (6 clients, lag partagé) — ACT-109.
- [~] **635** : tutoriel `NPE_LOADOUT_TUTORIAL` désormais envoyé par le serveur ; vérifié en jeu jusqu'à `ON_NPE_LOADOUT_TUTORIAL_START` côté client. Reste l'ouverture du loadout et la pose de l'arme par un joueur (ACT-108).
- [ ] Reste : ACT-107/108 (manuel), ACT-109 (multi-postes).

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

Rapport : `research/testing/PACKAGE_CLAIM_PHYSICAL_RESUME_20261029.md` ; preuves : `research/testing/runs/package-claim-physical-20261025/`. Prochaine priorité : obtenir le rendu réel pour finir Claim, puis interactions client 399/425/635/867/1025 (garage/boutique/carte/équipement), tirs/skills physiques simultanés, reprise autorisée de `exhaustive.all_items_used`. Restent aussi contenus absents/non distribués, autres paquets non couverts et charge réelle multi-zones ; les succès à deux clients ne certifient pas toute cette charge. OperatorContact renseigné (GitHub issues) ; publish upstream propriétaire à faire (`! git push upstream release/2026-10-14`), origin déjà poussé.


## Clôture documentaire du25octobre — essai de refus143125 du23octobre

Portée historique uniquement : **31 tests ciblés PASS et9 contrôles natifs PASS** sur le gel du23octobre. Le message privé « This package cannot be opened right now. Your item has been kept. » est lisible dans la capture réelle `Tools/testdrive/runs/captures/20261023T162536_758922400_after-package-refusal-chat.png`, inspectée par le parent. Plage réseau complète :3212–3263, AbilityFailed41856/Unk2=0 puis ChatMessageList Encounter privé ; aucun succès/gain.323 objets,144 ressources, cooldowns/progression/loadout et sauvegarde conservés. Pins source/binaires/client/SDB avant/après identiques ; assembly .NET10 réelle contrôlée. Flushtrue, arrêt normal,0killforcé/0identité propre restante. Erreur cache client1 avant refus et11 lignesERROR au total conservées ; aucune certification de cache propre. Activation moteur refusée puis invocation administrative : aucun clic naturel d’ouverture attesté.

**Ne pas réappliquer ce refus comme état actuel : Round26b a depuis implémenté l’ouverture avec8objets et écran lockbox.** Les résultats Round26i (1604C#,212pytest,16scénarios) restent séparés. Les anciens rapports de recherche décrivent l’absence de liaison retail prouvée ; la politique de reconstruction actuelle est documentée dans APPROXIMATION_REGISTER.

Reste pour ce point actuel : clic physique sur **Claim**, fermeture du panneau/restitution des contrôles et absence de double attribution. Un ACK0 historique seul ne prouve pas le clic. Étude : `research/testing/COMPENSATION_CLAIM_REMAINING_SURVEY_20261025.md`. Les serveurs actifs d’une autre session ne sont pas attribués à l’essai fermé du23octobre ni arrêtés par cette clôture.

## Round 30 — 26 octobre 2026 — erreur Havok de la zone 864 (BUG-0146)
- [x] **BUG-0146 corrigé** : l'erreur `ProcessTagfileBytes Failed Initial leaf capacity must be positive` (à chaque entrée en 864, depuis le 14/10) venait d'un sous-maillage de collision vide (moins d'indices qu'un triangle) ; l'exception faisait perdre **toutes** les collisions serveur de ce fichier. Le sous-maillage vide est maintenant ignoré, le reste est chargé. Test `TagfileEmptyMeshSubpartTests` ; build 0 erreur, tests ciblés collision/donjons/instances **260/260**.
- [x] En jeu : entrée en 864 **sans aucune erreur serveur** (0 ERR/FTL) ; `spawn.audit` 448/1003/864 PASS (`runs/mcp_20261026T163534`, 864 posé au sol, 1,4 m) ; **491 Unearthed terminée** dans `dungeon.matrix`, 12 cas 0 FAIL (`runs/mcp_20261026T163915`).
- [x] Captures : `game_capture` (PrintWindow) renvoie de nouveau le rendu réel quand la fenêtre du client est affichée → capture de 864 vérifiée et postée.

## Round 29 — 26 octobre 2026 — TWO_PLAYER_RACE et WRONG_INSTANCE automatisés (scénario `dungeon.multi`)
**Bilan Round 29 (reprise automatique, 26/10 10:20–14:40)** : commits 6458e85, 2798dee, 6650ea0, 4f3b308 et 29e. Corrigés : **BUG-0144** (instance vide réutilisée sans boss), **BUG-0145** (sessions fantômes des clients tués/plantés, P1). Automatisés : TWO_PLAYER_RACE, WRONG_INSTANCE, lag en instance partagée (`dungeon.multi --relay`). **Les 21 donjons terminés dans `dungeon.matrix`, 0 FAIL** au dernier passage. Pack par défaut après les correctifs réseau : **19 PASS / 0 FAIL / 4 SKIP** (`runs/r29_smoke3_20261026_1429`) ; `dungeon.multi` + `tandem.death_respawn` PASS (`runs/r29_multi_20261026_1431`). Captures : `game_capture` ne renvoie toujours que le logo Firefall (PrintWindow) → aucune capture postée.
**Reste (propriétaire / hors d'un poste unique)** : clic **Claim** / garage / boutique à la main, push upstream, tirs/skills simultanés multi-clients en entrées physiques, `exhaustive.all_items_used` (en pause), capture d'écran du rendu réel (fenêtre client au premier plan). `Firefall:OperatorContact` renseigné 29/10. ~~Erreurs Havok préexistantes zone 864 (`ProcessTagfileBytes`, 2 par passage) à examiner.~~ → corrigé Round 30 (BUG-0146).
- [x] **Round 29e** : `release.server_fire` vérifiait le retour client tout de suite et seulement les marqueurs de tir ; il passait jusqu'ici en SKIP (aucune cible). Avec une cible tuée d'un coup par le « fire » serveur, le client affiche la récompense de kill (pas de marqueur sans arme côté client) : attente de 8 s et `ON_REWARD_INFO` accepté → PASS.
- [x] Nouveau scénario **`dungeon.multi`** (`Tools/testdrive/scenarios/dungeon_multi.py`) : rejoue sans intervention les cas faits à la main au Round 28. **WRONG_INSTANCE** (1 client) : 1010 en attente à l'étape du boss, boss de l'instance 803 tué dans son arène → 1010 ne bouge pas ; retour en 1171, son boss la termine. **TWO_PLAYER_RACE** : le lanceur démarre un 2ᵉ vrai client (testdrive2 / AresWingman), escouade créée, même instance ; 1010 boss tué à coups alternés → terminée une fois pour chacun, répétition sans gain ; 836 « Find the Lift » vérifiée pour les deux dans le même tick (×2) → une seule étape chacun, puis Executioner en course → mission terminée pour les deux. Paramètres `dungeon.multi.wrong_instance`, `race_boss`, `race_reach`.
- [x] Lanceur : `start_extra_client` + `stop_extra_client`, le runner expose `hub.add_client` / `hub.stop_client` (avec `--launch`) ; le 2ᵉ client est arrêté à la fin du scénario (les autres scénarios ciblent le dernier client connecté).
- [x] En jeu (`runs/r29_multi_20261026_1136`) : **6/6 PASS**, serveurs 0 erreur. Premier essai (`r29_multi_20261026_1129`) : faux résultats corrigés dans le harnais (« terminée » lu dans les missions déjà finies des personnages de test → on exige le statut 3 ; mission interrompue reprise à mi-chemin → remise à zéro avant le cas). pytest TestDrive 151 passed (+7 tests `test_dungeon_multi.py`).
- [x] **Lag dans une instance partagée** (Round 29b) : option `--relay` du runner (avec `--launch`) : tous les clients passent par deux relais UDP multi-clients (Matrix 26000→25000, jeu 26001→25001, ports annoncés par `PIN_PUBLIC_*_PORT`), une source distincte par client côté serveur ; `hub.set_lag` règle le retard en cours de route. `dungeon.multi` refait la course au boss de 1010 avec **150 ms ± 30 ms par sens et 1 % de perte** pour les deux joueurs → **TWO_PLAYER_RACE_LAG PASS** (chacun crédité une fois, répétition sans gain), **LAG_PROFILE PASS** (2 clients relayés, 157 ms de moyenne, 18 paquets perdus, aucun joueur éjecté). `runs/r29_multi_20261026_1200` : **9/9 PASS**, serveurs 0 erreur.
- [x] **Harnais `dungeon.matrix` : faux PASS corrigé (Round 29c)** — un état de mission laissé par un run précédent (502 déjà terminée) faisait déclarer la mission « terminée » sans jouer une seule étape (`runs/r29_m502_20261026_1209` : 29 s, 5 cas). La mission est maintenant abandonnée avant d'être relancée (idem `dungeon.multi`). **502 rejouée en jeu : terminée, 12 cas, 0 FAIL** (EARLY_ORDER, RECONNECT, doublon sans gain ; `runs/r29_m502_20261026_1213`) — première fin propre de 502 dans la matrice ; les 21 missions ont désormais toutes été terminées au moins une fois dans `dungeon.matrix`.
- [x] **Balayage complet `dungeon.matrix` des 21 donjons (Round 29d)** avec le serveur et le harnais corrigés : les 21 missions se terminent (`runs/r29_matrix_full_20261026_1218` : 8 missions ; `r29_matrix_rest_20261026_1306` : 861, 506 ; `r29_matrix_rest2_20261026_1352` : 11 missions, **343 cas, 0 FAIL**, 273 PASS, 38 ASSISTED, 32 NOT_APPLICABLE). Serveurs : 2 ERR Havok préexistantes (zone 864, depuis le 14/10, pièces dégénérées).
- [x] **BUG-0145 corrigé** (trouvé par ce balayage) : un client tué ou planté restait **pour toujours** dans le jeu comme session fantôme (« Playing ») dans son instance : le délai de 60 s se basait sur la dernière activité, qui bouge aussi à chaque ENVOI du serveur. Effets : instances jamais libérées ; en 803 la séquence de 862 faisait apparaître ses combats autour du fantôme → lignes 13, 16, 17 bloquées. Correctif : délai mesuré sur les paquets REÇUS (`NetLastReceived`), éviction des anciennes sessions du personnage dans toutes les instances à la connexion, et un fantôme évincé ne sauvegarde plus son état périmé par-dessus la session vivante ni ne retire son entité. Test `ActualShardGhostReplacedByANewerSessionLeavesTheLiveCharacterAndItsSaveAlone_BUG0145` ; build 0 erreur, tests ciblés 605/605 + réseau/session/persistance 200/200 ; en jeu : plus aucun fantôme (1 seul client, instances libérées).
- [x] Harnais (Round 29d) : mémoire du runner bornée (timeline déversée sur disque, `MemoryError` au 11ᵉ donjon) ; FAILURE_RETRY compare à l'étape juste avant la mort ; mission terminée pendant la reconnexion reconnue ; RECONNECT passé avant le boss précoce (747/497 testaient une mission déjà finie) ; fin normale après une ligne qui se valide seule (497 ligne 4) ; pytest TestDrive 157.
- [x] **BUG-0144 corrigé** (trouvé par ce cas) : une escouade qui relançait une mission et revenait dans son instance moins de 2 min après en être sortie retrouvait la même instance **sans boss** (zone déjà active → boss jamais réapparu ; 1010 bloquée). Le premier joueur qui entre dans une instance vide fait réapparaître le boss s'il a été vaincu (`ShardHost.Transfer`) ; un équipier qui rejoint une instance occupée ne le fait pas revenir. Test `ReenteringAnEmptyInstanceAfterItsBossWasBeaten_RespawnsTheBoss_BUG0144` ; build 0 erreur, tests C# ciblés 604/604 ; vérifié en jeu (course avec lag après une 1ʳᵉ victoire : boss présent).

## Round 28 — 26 octobre 2026 — dungeon.matrix EARLY_ORDER, boss d'instance tué hors de l'arène (BUG-0143)
- [x] `dungeon.matrix` exécute la famille **EARLY_ORDER** : (a) le joueur est posé sur le repère (ou l'ancre dirigée) d'une étape suivante avant la courante → elle ne doit pas se valider ; (b) le boss d'instance est tué dès la première étape qui attend le joueur, d'où qu'il soit → aucune étape sautée, la mission doit se terminer dans l'ordre (victoire différée BUG-0131).
- [x] **BUG-0143 corrigé** : un boss d'instance tué alors que personne n'était dans le rayon de l'arène (tir à longue portée, boss sorti de son arène) ne créditait personne → l'étape liée restait bloquée pour toujours (trouvé en jeu : 1010 « Complete Mission »). Dans une instance d'histoire, tout joueur présent qui suit la mission de l'instance participe désormais (`TitanBossEncounter.OnSuccess`) ; monde ouvert et raids gardent la règle de l'arène. Tests `InstanceBossKilledWhileNobodyStoodInTheArena_*` (862, 1010).
- [x] Harnais : étape « atteindre » sans repère (836 « Find the Lift ») menée jusqu'à son ancre dirigée (avant : bloquée puis forcée selon la position du boss) ; la ligne de boss créditée par une victoire antérieure n'est plus comptée comme un saut (NO_SWEEP_NEXT).
- [x] En jeu (vrai client, `runs/mcp_20261026T065456` puis `runs/mcp_20261026T073051` avec le correctif) : EARLY_ORDER **PASS** sur 837, 838, 862, 863, 1010, 836 ; **1010 se termine maintenant après un boss tué à distance** (avant : forcée) ; 815, 817, 751, 837, 838, 862, 863, 1010, 836 terminées. Build 0 erreur, tests C# ciblés 603/603, pytest 218 passed.
- [x] **TWO_PLAYER_RACE PASS en jeu** (2 vrais clients en escouade, même instance de groupe ; `runs/r28_two_player_race/results.md`) : 1010 boss tué à coups alternés par les deux joueurs hors de l'arène → les deux crédités une seule fois, mission terminée pour chacun ; doublons (CompleteMission ×2, victoire rejouée) sans gain ; 836 « Find the Lift » atteint par les deux dans le même tick (×2) → une seule étape chacun, puis Executioner course → étape 12, mission terminée une fois chacun.
- Observation (non bloquant) : les étapes dirigées « combat » font apparaître un groupe par joueur ; une escouade de 2 affronte deux groupes.
- [x] **WRONG_INSTANCE PASS en jeu** : 1010 à l'étape du boss, joueur envoyé dans l'instance 803 (862), Agrievan tué en participant → 1010 reste à l'étape 4 (aucun crédit) ; retour en 1171, GateKeeper tué → 1010 terminée.
- [x] TWO_PLAYER_RACE / WRONG_INSTANCE / lag en instance partagée automatisés au Round 29 (`dungeon.multi`, `--relay`).
- Note : PrintWindow ne renvoie que le logo Firefall (fenêtre du client non affichée), comme au Round 27 → aucune capture postée (changement non visuel).

## Round 27 — 26 octobre 2026 — redémarrage serveur dans les donjons (dungeon.matrix SERVER_RESTART)
- [x] `dungeon.matrix` exécute la famille **SERVER_RESTART** (lancement `--launch`) : écriture des checkpoints de mission comme à l'arrêt normal du serveur, puis arrêt brutal de tous les serveurs et du client, redémarrage, l'étape doit revenir. Le suivi du journal repart sur le nouveau serveur (sinon faux résultats HUD après redémarrage).
- [x] En jeu (vrai client, `runs/r27b_restart_20261026_0141`) : **751 et 836 SERVER_RESTART PASS** (751 étape 7, 836 étape 8 : retour direct dans l'instance à la même étape), missions terminées ; 154 cas : 127 PASS, 5 ASSISTED, 22 NOT_APPLICABLE, **0 FAIL** ; serveurs 0 erreur. pytest 213/213 (+1 test du redémarrage).
- [x] ~~Restent NOT_RUN dans la matrice : TWO_PLAYER_RACE, WRONG_INSTANCE, multi-clients/escouade/lag~~ → automatisés et PASS en jeu au Round 29 (`dungeon.multi`). (EARLY_ORDER : Round 28, PASS en jeu)

## Round 26i — 25 octobre 2026 — pipeline de release complet VERT
- [x] Build Release/Debug 0 erreur ; **C# 1604/1604** ; pytest 212 passed / 1 skipped ; préflight OK.
- [x] En jeu (vrai client) : all_items, all_machines (`runs/release_20261025_1215`) ; all_npcs 3109, all_thumpers, all_vehicles, thumping_full, titan, warfront, worldevent bandits/droppod/lgv/thumper/tornado, death_respawn (`runs/r26_release_rest_20261025_1659`) ; release.missions (`runs/mcp_20261025T171924`) — **tous PASS**.
- [x] Correctifs d'outillage trouvés par ce run : balayages exhaustifs qui attendent un client relancé et refont le lot ; release.missions sur un personnage sans mission restante.
- [x] Note : le premier run s'est arrêté net à 12:09 (serveurs, client et runner tués ensemble, run lancé comme enfant du serveur MCP) ; relancé en console détachée.


## Round 26h — missions sans contenu
- [x] Le repli « n'importe quelle mission non terminée » ne distribue plus 489, 493, 503, 744, 809, 822, 865 (aucun donneur/chaîne/tableau, aucun événement ne les termine). Tests 495/495.


## Round 26g — outillage reconnexion
- [x] TestDrive choisit la session vivante après une reconnexion (l'ancienne session restait jusqu'à son timeout et faussait évaluations/états). Contrôle RECONNECT : attend le retour par transport ; missions à file → retour assisté.
- [x] En jeu : `dungeon.matrix` 506,815 **PASS** (`runs/r26_live5_20261024_2302`), reconnexion 815 PASS (renvoyé seul dans 1100).


## Round 26f — 24 octobre 2026 (nuit)
- [x] Déchargement des collisions **validé en jeu** (3535 → 2933 Mo au retour au hub). Suite complète **1596/1596**.
- [x] Pièces Havok dégénérées (39 dans les 12 chunks du hub, « hull with 0 points ») : remplacées par leur boîte englobante au bon endroit au lieu d'un bloc de 1 m à l'origine de la pièce (trou + obstacle parasite). Cache v2, reconstruit et rechargé en jeu.
- [x] Audit naturel des missions classé : `research/testing/MISSION_NATURAL_AUDIT.md` (208 OK, 21 instances couvertes en jeu, 5 validées en jeu, 6 interactions client manuelles, 29 non distribuées/retirées, 9 contenus [B]).


## Round 26e — 24 octobre 2026 (nuit) — rejeu en jeu
- [x] **BUG-0140 validé en jeu** : 815 complète, retour crédité (« Return gate … ok », `runs/r26_live3_20261024_2208`). 506 et 502 : sauvegardées au rang de retour avec victoire, restaurées à la reconnexion puis créditées (journal 22:16:42 et 22:21:34).
- [x] **497 validé en jeu** : complète sans forçage, reconnexion PASS (« Restored mission 497 stage 3 »).
- [x] (Round 26g : session vivante choisie, retour assisté pour les missions à file) ~~Limite du runner : après une reconnexion, 506/502/491/495/497/507 (missions à file de matchmaking) se rejouent via la file, que le runner n'utilise pas ; il lit aussi parfois l'ancienne session restée dans l'instance. Pas un défaut de jeu.~~


## Round 26d — 24 octobre 2026 (soir)
- [x] **BUG-0140 cause trouvée** : la restauration à la reconnexion ignorait toute mission déjà terminée ; une mission répétable rejouée (497/506/815, fréquence 2) perdait sa progression. Corrigé (fréquence 2 restaurée), tests 487/487. À rejouer en jeu : dungeon.matrix 506/815/502.
- [x] 838 rang 18 (4e console GiGi) : plus forcé — **validé en jeu** (`runs/r26_live2_20261024_1811`, 838 done sans forçage).
- [x] Étapes « atteindre » revérifiées chaque seconde pour un joueur immobile.
- [x] 167 Cargo Hunt : rang final validé au centre de commandement du Trans-Hub (approximation). Audit naturel **208/278**.
- [x] `exhaustive.all_machines` : **267 machines, 0 erreur client** (vs 20/63 en échec quand des appels MCP tournaient en parallèle). Construction des caches de collision en priorité minimale.
- [x] `release.worldevent_lgv` PASS en jeu (`runs/r26_live_20261024_1647`).
- [x] (Round 26e : 497/815 complètes en jeu, 506/502 retour crédité) ~~Rejouer 497 en jeu (correctif frame avancé) et 506/815/502 (retour).~~


## Round 26c — 24 octobre 2026 (fin d'après-midi)
- [x] Streaming collision : déchargement des chunks à plus de 600 m de tout joueur ou d'une autre zone (pool mémoire par chunk). Tests 62/62 ; à valider en jeu (mémoire).
- [x] 497 « Upgrade to an Advanced Battleframe » : validé d'office si le joueur possède déjà un frame avancé (la boutique refuse de revendre un frame possédé → blocage définitif). Tests 481/481.
- [x] Harnais : étapes scriptées serveur exclues du contrôle NO_SWEEP_NEXT (faux FAIL 862 rangs 4/16).
- [x] dungeon.matrix en jeu (`runs/r26_live_20261024_1647`) : complètes 751, 837, 497 (rang 4 forcé, corrigé depuis), 861, 862, 491, 863, 1010, 507, 1045, 836 ; 838 en cours à l'arrêt.
- [x] (Round 26d/e : cause trouvée — restauration des rejeux — corrigé et validé en jeu) ~~**BUG-0140** : 815, 506 et 502 (les 3 missions à « Return to New Eden ») non créditées au retour en jeu. Non reproduit en tests unitaires (transfert de shard et reconnexion passent). Journal de diagnostic « Return gate » ajouté : relancer un donjon à retour avec le build actuel et lire la raison.~~
- [x] (Round 26d : all_machines 267/267, worldevent_lgv PASS) ~~Non rejoués : `exhaustive.all_machines`, `release.worldevent_lgv` (run interrompu à la demande).~~


## Round 26b — 24 octobre 2026 (après-midi)
- [x] **Collisions hors hubs (ACT-104)** : streaming des chunks autour des joueurs (décodage + construction de cache en arrière-plan, insertion par tranches de 4000). Vérifié en jeu : rayon serveur au waypoint 453 (Coral Forest, 2 km du hub) sans sol → sol à z 402,1. `LoadMapsCollision` reste false (inutile).
- [x] **Paquet 143125** : ouverture réelle — set épique niv. 40 (table 8189, 7 pièces) + 1 arme aux (8190). Vérifié en jeu : écran lockbox « Arsenal Compensation Package », inventaire +7/+1, paquet consommé. Reste : clic « Claim » à vérifier à la main (entrée réelle interdite).
- [x] **Audit de complétion naturelle des missions** (test `MissionNaturalCompletionAuditTests`) : les « 278 PARTIAL » = toutes les missions jouables (les 285 WORKING sont des hauts faits). 176 → **205/278** terminables par événements réels. Ajouts : statistiques (réanimations, crystite, XP, réputation, achats, temps en ligne, distance en véhicule en groupe, public d'emote), mots-clés rencontres errantes/ARES, 635 « Open Loadout Menu ».
- [x] Bounties impossibles retirées du pool (881/950, 900/969 conversion crystite inexistante ; 938/995 Skydock inexistant). Journalières impossibles retirées de la rotation (7, 437, 440, 441 — 437/440/441 étaient proposées aujourd'hui).
- [x] Harnais : étapes chronométrées → NOT_APPLICABLE (faux FAIL 743/810 du 20/10) ; `all_machines` attend un client relancé ; `worldevent_lgv` voit les déployables (PASS en jeu).
- [x] Matrice donjons en jeu : 751 et 837 se terminent (reconnexion corrigée), reconnexion 815 PASS.
- [x] (Round 26e : corrigé et validé en jeu) ~~**BUG-0140** : 815 « Return to New Eden » non crédité après une reconnexion dans l'instance (victoire vérifiée présente). À reproduire.~~
- [x] (Round 26h : classées dans research/testing/MISSION_NATURAL_AUDIT.md, 208/278 naturelles) ~~Restent bloquées (audit naturel, 73) : 21 instances (couvertes par dungeon.matrix), tutoriels d'interface (garage/réparation, Red Bean Store, carte), conduite 161/167, anneaux 471, groupe 822/1005/1043, contenu de test/invisible (813/814/857/859/879, 640-643, 734-737).~~


## Round 26 — 24 octobre 2026
- [x] Build 0 erreur, suite **1577/1577** ; commit 76e77d3. Refus 143125 expliqué au seul propriétaire (objet conservé) ; 11 boss d'histoire Accord + patrouilles replacés sur la carte (BUG-0128) ; nettoyage de fichiers temporaires des tests fiabilisé.
- [~] Pipeline release live complet lancé 12:01 (`Tools/testdrive/runs/release_20261024_1201`) — résultats à intégrer.
- [x] (Round 26 : 143125 ouvre, missions auditées 208/278, collisions hors hubs streamées ; restent OperatorContact et upstream, à la charge du propriétaire) ~~Toujours ouverts : gains réels du 143125, 278 missions PARTIAL, collisions hors hubs, OperatorContact (propriétaire), upstream git.~~


## Vérification du 23 octobre — point unique paquet143125

Cette mise à jour concerne uniquement le paquet143125 ; elle ne remplace pas les validations Round23–25 ni l’audit général du20octobre.

- Protection contre la perte : refus central de l’aptitude41856 avant engagement de la chaîne. Vérification du code actuel sous .NET10 : **12PASS/0FAIL/0SKIP**, compilation Release0erreur/1952avertissements.3916 empreintes surveillées inchangées ;9DLL enregistrées. Aucun code modifié ni jeu/serveur lancé pour cette vérification. `UNRESOLVED_REWARD_CACHE_CURRENT_VERIFICATION_20261023.md`.
- Les anciens68PASS et natifs du14octobre restent historiques : AbilitySystem a changé depuis. Aucun nouveau68/full/natif n’est revendiqué. Le run générateur interrompu reste ABORTED et la violation de backup RUNTIME_PASSIVES reste un incident non réparé rétroactivement.
- Relecture du natif v2 historique :8 contrôles d’état vrais et deux plages réseau de refus41856 décodées ; activation moteur refusée puis invocation administrative, pas clic naturel. Pas de pins source/binaire avant/après permettant d’attester la version exécutée. Les deux captures avant/après ne montrent que le logoFirefall et sont rejetées ; seule la capture reconnectée montre monde/HUD. Aucune validation globale du visuel/refus utilisateur.
- **Toujours OPEN** : attribution du set épique niveau40 promis, liaison exacte aux tables de gains, texte de refus clair, ouverture naturelle du paquet et autres chaînes de récompense. La sécurité anti-perte ne rend pas cette récompense fonctionnelle. Les statuts cache/portes/donjons/multijoueur des lots plus récents ne sont pas requalifiés par cet audit historique.
- Contrôle global23octobre : aucun FirefallClient/FirefallProcess/GameServer/MatrixServer/WebHostManager. Preuves courantes : `research/testing/runs/unresolved-reward-cache-current-20261023/` ; revue des anciennes captures : `research/testing/runs/unresolved-reward-cache-20261013/root-native-v2-visual-review-20261023.json`.

> **Avant de tester : consulter `VALIDATION_REGISTRY.md`** (tout ce qui est déjà validé, avec preuves — ne pas retester sans modification du code concerné).


## Audit de cohérence du 20 octobre 2026 — état vérifié (prévaut sur tout le reste)

Vérifié dans le code, git et les derniers runs (pas seulement dans les MD). **Release NON CERTIFIÉE.**

**Vérifié FAIT**
- [x] Branche `release/2026-10-14`, dernier commit 9f5243a (19/10, BUG-0135). Les ~1750 « modifications » de `git status` sont des fins de ligne CRLF (diff vide en ignorant CR) : rien de non commité de réel.
- [x] Corrections du 12–13/10 terminées (anciennes lignes `[~]` périmées, corrigées ci-dessous) : Initialize obsolète/MigrateOut même socket, checkpoints avant entrée d'instance 1008/1007, ordre arrivée448→restauration 506/502, identité des châssis à la reconnexion (tests `ChassisIdentityPersistenceTests`, `InstanceEntryCheckpointRestoreTests`, `DungeonVictoryCheckpointAuthorityTests`).
- [x] Campagne : NPE 469–475/508/633/636/849/851, chaîne 124, Accord (815…1045) complétables en jeu (BUG-0105→0124). 836/838 jouables avec contenu dirigé reconstruit.
- [x] Portes : mécanisme retail (Round 23) → BUG-0073b (passage scripté de contournement) remplacé, statut mis à jour.
- [x] 6 clients/3 zones, lag simulé, endurance 1 h : validés (Round 22g–j).
- [x] BUG-0131→0135 corrigés ; « double battleframe » = pas un bug.

**Vérifié RESTANT**
- [x] (Round 26 : 278 = toutes les missions jouables ; audit naturel 208/278, reste classé) ~~**Missions : 278/563 `PARTIAL`** dans `MISSION_COMPATIBILITY_MATRIX.md` (285 `WORKING`).~~
- [x] **Scripts/voix d'origine (Round 25, 20/10)** : les 12 instances restantes branchées depuis la table de dialogues du client (BUG-0125) ; 836 validée en jeu de bout en bout, 1045 démarrage validé ; build 0 erreur, suite **1557/1557**. Reste : jouer 838, 862, 863, 497, 491, 506, 502, 1010, 507, 1045 ligne par ligne en jeu ; 495 sans texte d'instance dans le client.
- [x] Donjons : scénario `dungeon.matrix` (Round 25) exécute les familles automatisables avec le vrai client ; ~~reprise des 12 autres + 815/751/837~~ → **les 21 missions terminées au Round 29d** (`runs/r29_matrix_rest2_20261026_1352`, 0 FAIL). EARLY_ORDER / TWO_PLAYER_RACE / WRONG_INSTANCE PASS en jeu (Round 28) ; lag multi-clients en instance : PASS (Round 29b, `dungeon.multi --relay`) ; SERVER_RESTART PASS en jeu (Round 27, 751/836).
- [x] **Spawns (Round 25)** : audit complet vrai client (BUG-0137) — 21 entrées + 21 respawns d'instance OK, 173 waypoints audités, 4 marqueurs corrigés, 1125 corrigé, 20 waypoints hors cartes (dailies retirées de la rotation).
- [x] (Round 26 : streaming autour des joueurs + déchargement, validés en jeu ; pièces Havok dégénérées → boîtes englobantes) ~~**Collisions serveur hors hubs** : `LoadMapsCollision` par défaut `false` (`GameServerSettings.cs`) — confirmé. 48 avertissements Havok sur cache vierge.~~
- [~] Spawn tables : **23**/77 (Round 25 : +Marauder Drop Pod, Chosen Drop Pod, K9 Wrangler ; 2 vérifiées en jeu) ; 38 capacités portées par des déployables/modules sans nom ni source restent no-op (liste dans APPROXIMATION_REGISTER).
- [ ] Tirs/skills simultanés multi-clients en entrées physiques (impossible sur un seul poste).
- [x] **Round 25 : `exhaustive.all_items` PASS 60 125/60 125** (gel client = FPS effondrés sous le flot d'inventaire ; service de relance en cours de scénario, BUG-0138). ~~(run `Tools/testdrive/runs/release_20261019_2240`) : FAIL** — 21 700/60 125 objets traités, le client ne répond plus vers les ids 99904/100104 (timeout agent). À reprendre à partir de 100104 et diagnostiquer le blocage client.
- [x] `Firefall:OperatorContact` renseigné (29/10 : `MSDOS10 via https://github.com/toskaman/PIN/issues` → remplace fallback, légal/privacy affiche le contact ; propriétaire peut mettre un e-mail direct si souhaité).
- [ ] Manuel : boutique (raccourci non lié), garage perks/réparation/augmentation, aperçu personnage/caméra.
- [x] (Round 26 : 143125 ouvre le set épique ; les 222 autres écrans restent sans gain connu) ~~Récompense 143125 consommée sans gain + 223 chaînes d'écran récompense ouvertes.~~
- [x] Branche poussée vers `origin` (29/10, `9a45f1d` puis `3a413bb` OperatorContact) ; `upstream`/`themeldingwars` reste à faire par le propriétaire (`! git push upstream release/2026-10-14`).
- [B] Scripts retail M01–M22, S.O.S., ARES, formule Nian, dates d'événements : données externes absentes.

## Bilan du 16 octobre — Round 23 (portes, planeur, mission 471, tirs physiques, spawn tables)

Ce point prévaut sur les bilans antérieurs pour les sujets cités. Détails/preuves : `VALIDATION_REGISTRY.md` (lignes Round 23), `research/BUG_DATABASE.md` BUG-0101, `research/APPROXIMATION_REGISTER.md`.

- [x] **Portes** (P0 « portes/monde », lignes « Portes : essais E natifs… », « P0 portes réintégrées ») : mécanisme retail reconstruit depuis la capture 2016 (effet local 11488 sur la porte pour le seul joueur, verrou 3 s, ForcedMovement de l'autre côté). Validé à la **touche E physique** sur la porte intérieure de Verides, permissions rétablies. Le mur de l'encadrement existe aussi en retail : le passage scripté EST le comportement original.
- [x] **Plateformes planeur** : chaîne retail (proximité client 793655 → ability 37482 → 3418/3417) au lieu de l'auto-lancement serveur ; ForcedMovement Type 5 comme le retail ; `TargetByNPC` garde les joueurs pour les chaînes de dispositifs.
- [x] **Mission 471** complète en jeu (+1250 XP / 125 Crystite). Positions des 6 anneaux toujours approximées (donnée serveur absente).
- [x] **Tirs / compétence / rechargement** par entrées physiques : traités serveur, 0 ERR/FTL.
- [x] **Mission 472** débloquée et complète (Strifebringers, étape sans waypoint, cascade du terminal SIN corrigée) — BUG-0102.
- [x] **Missions 473/474** : défense au site du thumper avec vagues (BUG-0103), source mêlée dirigée (BUG-0104) ; chaîne NPE 470→474 jouable de bout en bout.
- [x] **Round 24 — scripts et voix d’origine** pour 815, 817, 837, 810, 742, 751, 743, 747, 861 (BUG-0125). À FAIRE : mapper 836, 838, 862, 863, 495, 497, 491, 506, 502, 1010, 507, 1045 ; puis audit des points de spawn de toutes les cartes.
- [x] **Chaîne 124 (815, 867, 866, 869, 817, 495) entièrement complétable** (BUG-0107/0108/0109). 743 Razorwind aussi (BUG-0110). 1025 (BUG-0111) aussi. 751 (BUG-0112) aussi. 837 jusqu’au palier niveau 15 (BUG-0113). 837 terminée au niveau 15, 810 (BUG-0114). 850, 868 (BUG-0115). 747 (BUG-0116). 742 (BUG-0117). 497 (BUG-0118). 861 (BUG-0119). 506 revalidée, 862 (BUG-0120). 491 (BUG-0121), 863 + retour Sertão (BUG-0122). 502, 1010 (BUG-0123), 507, 536, 1045 (BUG-0124). **Campagne Accord jouable de bout en bout** (contenu d’instance approximé, voir APPROXIMATION_REGISTER). Suite : mission suivante. À FAIRE manuel : ouvrir la boutique (raccourci non lié dans le client de test), garage perks/réparation.
- [x] **Tutoriels équipement 867/866/869** câblés sur les vraies requêtes client (BUG-0108). À FAIRE : test manuel UI garage/perks/augmentation.
- [x] **Entrée des instances story sans file d'attente** (815/810/817/836/838...) : transport serveur 10 s vers la zone (BUG-0107). 815 validée en jeu. À FAIRE : jouer 817/495 et les autres chaînes avec ce transport.
- [x] **Chaîne NPE 23 entière** jouable : 508 (Executioner, contrôles de porte), 633 (défense sur site), 851 (dropship → Copacabana), 849 (LGV) — BUG-0105/0106.
- [x] **Spawn tables** : `ActivateSpawnTable`/`UpdateSpawnTable` câblées ; 8 invocations reconstruites d'après le nom/description SDB, 46 tables sans données restent no-op journalisé.
- [ ] Restent ouverts (inchangés) : ~~erreurs Broadphase client en transition 803/1114~~ (bénignes : 192 corps locaux du client, BUG-0132), collisions serveur hors hubs (`LoadMapsCollision=false`), `exhaustive.all_items_used` à reprendre (reporté par le propriétaire), `Firefall:OperatorContact` (donnée propriétaire), outillage MCP.

## Bilan du 13 octobre, 23h46 — identités de châssis et oracle MCP

Ce point prévaut sur les suivis antérieurs. **Release NON CERTIFIÉE.** Interruption de disponibilité18h24→23h38, aucune activité continue revendiquée ; reprise sans jeu/serveur résiduel.

- Correctif CharacterInventory : les châssis persistés éligibles sont chargés avant les defaults, GUID ulong/durabilité/modules conservés, un châssis par frame. Allocateur automatique évite les GUID enregistrés et réservés des équipements sauvegardés ; migration legacy protégée, GUID partagés/dupliqués/malformés traités sans écraser l’équipement. Pas de nouveaux droits ni extension du schéma de métadonnées.
- TDD : RED initial9FAIL/1PASS, challenges18PASS/5FAIL conservés, final41 ciblés PASS dont23 nouveaux. Suite complète gelée **1527PASS/0FAIL/0SKIP** ; compilation Release incrémentale0erreur/0warning. Revue indépendante, empreintes des deux sources vérifiées.
- MCP : discriminateur de méthode de comparaison ajouté sans masquer le repli textuel ; cas moteur/repli/erreur testés. **168PASS/1SKIP**,77.92s, lien symbolique Windows non privilégié ; source/install identiques. Natif vrai moteur `isequal` confirmé sur GUID texte exact supérieur à2^53 et GUID voisin négatif, sans approximation float.
- Natif **8 contrôles PASS** : clients40520→38044, chargements448 terminés,323 objets GUID/SDB/durabilité/modules et six descriptors de châssis stables après remplacement ; sauvegarde complète identique après SaveNow/flush explicitementtrue. Ressources/progression et récompense506 sans répétition. Ce digest couvre les propriétés nommées, pas toutes les métadonnées ni l’utilisabilité d’équipement.
- **Aucun nouveau PNG validé** : deux captures refusées car fenêtre non restaurée/au premier plan. Aucun résultat visuel, combat/skills/porte/collision déduit. Client cacheERROR initial1/remplacement0, autresERROR15/10 : défaut initial et erreurs UI/assets restent OPEN. Flushtrue/stopnormal/0killforcé ; contrôle root global0 jeu/serveur.
- Prochain défaut préparé : paquet143125 consommé sans gain par ability41856/chain1564363. Description client équipement épique niveau40, tables8189/8190 candidates non reliées avec certitude. Refus borné sans consommation à préparer, sans inventer de gain ; autres223 chaînes d’écran récompense restent OPEN. `REWARD_CACHE_CONSUMPTION_SURVEY_20261013.md`, `UNRESOLVED_REWARD_CACHE_GUARD_PLAN_20261013.md`.
- Preuves : `research/testing/runs/persistent-chassis-identity-20261013/`. Métadonnées non persistées, transactions/concurrence, cache,23mappings/188objectifs naturels,2862cas planifiés, portes/spawns/collisions/IA, six clients/trois zones/tirs/skills/lag/streaming/performance et tous systèmes restent à certifier. MCP `all_release_tests_executable=false`,773 exigences originales intactes.

## Bilan du 13 octobre, 18h14 — protection des anciennes sessions

Ce point prévaut sur les suivis précédents. **Release NON CERTIFIÉE.**

- Suite complète du nouveau gel : **1504PASS/0FAIL/0SKIP**, dont les1482 anciens tests tous conservés et22 nouveaux ; neuf fichiers source/test vérifiés. Premier passage1503PASS/1FAIL conservé : fixture JobBoard corrigé par installation de son service, assertions intactes. Build v2 recompilé :0erreur/1000warnings existants ; build v3 incrémental :0erreur/0warning. Pas de promesse de dépôt sans warnings.
- Correctif borné : Initialize obsolète rejeté avant restauration/écriture ; nettoyage pending/arrivée/disconnect limité au propriétaire exact ; MigrateOut réel rejette l’ancien joueur remplacé sous le même socket avant sauvegarde/retrait. Revue indépendante et22 tests ciblés réussis. Activation primaire/secondaire avant hydration, export/detach et concurrence globale restent OPEN.
- Natif MCP réel : PID27044 remplacé par35952, chargements448 terminés. Rappels Initialize/disconnect du véritable ancien joueur rejetés sans modification du nouvel état après drains avant/après. Empreintes complètes :7 états de missions/5801octets, sauvegarde936octets/1 état,323 GUID/SDB inchangés dans la session remplacée. **7 contrôles PASS/1FAIL connu** : identité de l’inventaire entre connexions toujours différente ; aucune certification de l’inventaire complet.
- Deux captures inspectées : monde/HUD, niveau11/XP6950 sur87000. SkillsNone, ammo et apparence différents : équipement/skills non certifiés. Logs complets : initial1ERROR cache, replacement0 ; défaut initial intermittent reproduit, autres erreurs UI/objets/assets ouvertes. Ce test utilise une preuve506 antérieure authentique et des callbacks administratifs ; aucun parcours naturel de donjon validé.
- Clé temporaire supprimée, flushtrue, arrêt normal, aucun kill forcé ; contrôle global root :0jeu/serveur. Preuves : `research/testing/runs/stale-mission-initialize-20261013/`.
- Erratum143125 : disparition expliquée par consommation observée via aptitude41856/chaîne1564363 ; écran récompense aux listes vides à vérifier séparément. Le défaut distinct des six GUID de châssis recréés à la reconnexion est la prochaine correction préparée. Métadonnées d’objets non persistées restent hors de ce correctif.
- Les23 mappings/188objectifs naturels,2862 cas planifiés, portes, spawns/collisions/IA, six clients/trois zones, tirs/skills concurrents, lag et streaming/performance restent à exécuter/certifier. MCP encore incomplet ; `all_release_tests_executable=false`.773 exigences originales conservées intégralement.

## Reprise du 13 octobre — résultats checkpoints/MCP, prochains défauts

**Release NON CERTIFIÉE.** Ce bilan remplace le point intermédiaire de11h01. Les1482 tests correspondent au gel checkpoints/Ready avant le prochain correctif d’autorité, actuellement en cours ; aucune activité continue revendiquée pendant les interruptions de disponibilité.

- [x] Checkpoints avant entrée d’instance : activation différée, progression complète/proof506/502 conservées, état importé récent/vide prioritaire.55 nouveaux tests ; `INSTANCE_PRE_RESTORE_CHECKPOINT_FIX_20261012.md`. Chemin natif avant toute initialisation non reproduit par la politique actuelle de connexion448.
- [x] Gate Ready des retours vérifiés :26 nouveaux cas,232 ciblés inclus dans **1482PASS/0FAIL/0SKIP** ; build solution Release incrémental0erreur/0warning. Gel combiné15 fichiers et TRX intacts. Compte historique de cette vague, à revalider après toute nouvelle modification C#.
- [x] MCP : comparaison native sur champs bruts avant export JSON, type moteur exact `{entity}`, refus champs invalides/fonctions, faux chassis/loadout détectés. Source et Lua installé identiques ; suite finale propre **168PASS/1SKIP** Windows symlink,77.70s. Échecs d’oracle et nettoyage pytest global conservés, relance isolée propre. `all_release_tests_executable=false` reste exact.
- [x] Natif v3 du13 octobre via vraie preuve506 sauvegardée : initialPID10060 puis remplacement25680, deux chargements448 terminés, API Elite et chassis76331/loadout26331 comparés aux valeurs serveur, attentes erronées explicitement fausses.506 unique, progression11/6950 et144 ressources stables, une seule récompense journalisée. Deux captures monde/HUD inspectées, aucune validation de parcours naturel/portes/combat/équipement. Flushtrue, arrêt normal, aucun kill forcé ni processus résiduel.
- [ ] (Round 22c : deux tests ajoutés — 3 reconnexions synthétiques et rechargement des deux personnages réels (257/258 objets, aucun GUID placeholder ni doublon) : GUID+SDB identiques ; reste à recomparer côté client natif) **Inventaire complet : échec de stabilité des identités.**323 objets, empreinteGUID/SDB différente après remplacement ; préfixe200 stable. Déduplication des chassis sauvegardés/defaults recréés identifiée ; perte d’un ancien143125 entre seed et fichier final également à isoler. Pas de certificat inventaire complet. Erratum des anciens bilans :201 lignes signifiaient200 objets+sentinelle de troncature, pas201 objets ni preuve de stabilité de l’inventaire entier.
- [ ] Cache initial : natif v1 du13 octobre1ERROR avant restauration/récompense ; v2 initial0ERROR mais oracle interrompu ; v3 initial/remplacement0/0ERROR cache. Le défaut initial intermittent reste OPEN ; pas de réordre spéculatif. AutresERROR client22/10 dont objet/UI/assets restent à diagnostiquer. Images montrent aussi des différences skills/ammo ; RR14 non certifié.
- [x] ~~(fait 13/10 18h14, voir bilan)~~ Prochaine correction : Initialize obsolète avant restauration/écriture, retrait de pending d’un nouvel owner, et MigrateOut ancien joueur/même socket. `MISSION_PREINIT_AUTHORITY_SURVEY_20261013.md` et `STALE_MISSION_INITIALIZE_FIX_PLAN_20261013.md`. Activation primaire/secondaire trop tôt, concurrence globale/transactions et export/detach restent séparément ouverts.
- [ ]23 mappings/188objectifs naturels,2862 scénarios PLAN/NOT_RUN, portes, spawns toutes surfaces, collisions/nav/IA, six clients/trois zones, attaques/skills simultanés, lag, chargement/déchargement/performance, sécurité et tous systèmes du maître restent à certifier.
- [x]773 exigences originales strictement conservées UTF8/hash44b51e9f… ; backup avant ces trois suivis `D:/DevBackups/PIN/PIN_2026-10-13_11-24-07.zip`, aucun ZIP expiré90jours. Les trois nouvelles sessions natives sont fermées ; échecs précédents restent immuables.

## Reprise du12 octobre — retour vérifié et watchdog, bilan22h58

**Release NON CERTIFIÉE.** Ce point prévaut sur les bilans antérieurs ; la suite1401 correspond au code gelé avant le prochain correctif.

- [x] Ordre réel arrivée448→restauration corrigé pour les seuls retours506/502 à preuve durableversion1 :31 tests ciblés inclus dans **1401PASS/0FAIL/0SKIP**, build Release0erreur. Identité réelle joueur/service/shard/zone contrôlée ; rappels répétés sans progression/récompense supplémentaire. `VERIFIED_RETURN_ARRIVAL_REPLAY_FIX_20261012.md` et revue indépendante.
- [x] Natif v3 via MCP : véritable preuve506 sauvegardée lors de la victoire administrative précédente, consommée à la connexion448 ; client remplacé13156→36984,506 complétée une fois, checkpoint retiré, mission suivante475. Niveau11/XP6950,201 objets et144 ressources inchangés après rappels puis remplacement. Captures du monde/HUD inspectées ; mailbox ouverte sur l'image initiale, aucune validation de messagerie. Ce n'est pas un parcours naturel de donjon.
- [x] Watchdog : disparition/accès refusé d'un enfant ne ferme plus toute la stack ; identités PID/création/exécutable conservées. RED4FAIL/6PASS, GREEN13PASS. Natif v3 achevé19h52:55, flushtrue, arrêt normal, aucun kill forcé ni identité résiduelle. Ancien v2 interrompu reste conservé avec ses erreurs de cleanup ; aucun succès rétroactif de sa reconnexion.
- [x] (corrigé 13/10 : checkpoints avant entrée d’instance) **Défaut distinct entrée1008/1007 avant restauration : checkpoint durable potentiellement écrasé.** Investigation dédiée en cours, non couvert par le correctif d'arrivée448. Politique reconnexion dans la même instance/LastZoneId et atomicité durable économie restent ouvertes.
- [ ]23 mappings/188 objectifs naturels A–Z ;2862 cas de la matrice restent PLANIFIÉS/NOT_RUN. Portes, scripts, collisions, spawns, six clients/trois zones, tirs/skills concurrents, lag, IA, déchargement/performance et gates publiques restent non certifiés. Aucune sous-suite additionnée à1401.
- [x] Sept boots natifs conservés dans les preuves, avec succès/échecs distincts. Vérification globale22h56 : aucun processus jeu/serveur ; aucune activité continue revendiquée pendant les interruptions de disponibilité.773 lignes originales inchangées.


Fichier de suivi vivant. Mis à jour après chaque changement. Ordre = priorité.
Légende : [ ] à faire · [~] en cours · [x] fait · [B] bloqué (donnée/action externe)

## Reprise du12 octobre — nouvelles preuves et retour de mission en cours

Ce point prévaut sur les bilans antérieurs du même jour ; **release toujours NON CERTIFIÉE**.

- [x] Fixtures MCP natives positives862/803 : statut complété,1250→34750XP (+5500 encounter/+28000 mission), répétition sans nouveau gain.506/1008 : retour3/proofversion1,34750→39950XP encounter, répétition sans gain. Chargements803/1008 réellement terminés ; captures HUD inspectées sans certifier sol/collision/combats naturels. Voir `NATIVE_POSITIVE_DUNGEON_PROOFS_20261012.md`.
- [x] Reconnexion forcée : arrivée448 Playing/Connected, preuve506true/version1 conservée. Same-instance1008 NON PROUVÉ ; retour506 reste actif. Flush et arrêt confirmés des deux nouvelles stacks, PID vérifiés. Ancien watchdog corrigé après fermeture (identités création/exe pinées) ; six tests simulés passent, sans nouveau boot.
- [x] (corrigé 12/10 22h58) **Bug ordre login/restore** : arrivée448 traitée avant restauration506 ; aucun replay du retour vérifié. RED réel arrivée→restauration, correction étroite506/502 et revue indépendante en cours. Pas de changement de politique startup448/LastZoneId. `NATIVE_DUNGEON_RECONNECT_GATE_SURVEY_20261012.md`.
- [x] Matrice exacte23mappings/188objectifs :2862 cas PLANIFIÉS/NOT_RUN (2632 objectifs+230 par mapping),156 oracles/scripts à résoudre,28 bindings composants,4 prérequis bypass CUSTOM. `DUNGEON_ACTION_COVERAGE_MATRIX_20261012.md`. Pas d'addition aux tests exécutés.
- [x] Erreurs Broadphase :1114=44IDs×24,803=8IDs×24 ; décompilation revalidation de corps client existants. Bornes1114 sentinelles et803brutes discordantes à mesurer avec transform/runtime, aucune correction de coords supposée. `NATIVE_BROADPHASE_SURVEY_20261012.md`.
- [x] Auditeur visuel v3 rejette loading0% et PrintWindow incertain ;9tests outils réussis. V2 booléens visuels supersédés, artefacts anciens conservés. Suite1386 est baseline AVANT correction replay en cours ; nouvelle suite complète obligatoire après gel.

## Reprise du12 octobre 2026 — autorité donjons, bilan courant

**Release complète NON PRÊTE / NON CERTIFIÉE.** Ce bilan prévaut sur les historiques. Rapport : `research/testing/NATIVE_DUNGEON_AUTHORITY_RESULTS_20261012.md` ; audit indépendant : `DUNGEON_RELEASE_EVIDENCE_AUDIT_FINAL_20261012.md`.

- [x] Faux succès de donjons corrigés : encounter enregistré, boss réellement créé/vaincu, même instance/zone/roster et objectif exact. Une victoire ne saute plus les portes/consoles/étapes suivantes ; décès générique sans bonne cible refusé.836/838 refusent les identités contradictoires sans inventer leurs scripts.
- [x] Paiement unique par objet encounter, même après reset de phase ; roster de mission/XP/rewards cohérent. Ce garde n'est pas une transaction durable ni une certification de contribution/escouade.
- [x] S.O.S. : bug du second bouclier1000000 reproduit/corrigé. Preuve de victoire version1 pour retours506/502 ; anciennes preuves non vérifiées invalidées sélectivement en préservant les checkpoints. Composants migration/reconnect passent ; nouveaux retours durables natifs ouverts.
- [x] Suite .NET complète **1386PASS/0FAIL/0SKIP**, dont405 ciblés (non additifs). Build solution Release0erreur/18avertissements. MCP/Lua45PASS/1SKIP Windows, sous-suite recoupée avec précédentes. Neuf fichiers production gelés vérifiés ; RED et erreurs de compilation/teardown conservés distinctement.
- [x] MCP installé/rechargé dans client réel : inventaire runtime correct (consolefalse, supportscreenshottrue, fichier non garanti) et refus console explicite. Aucun screenshot moteur fichier/image événement complet certifié. `all_release_tests_executable=false`.
- [x] Natif administratif838/1114 : victoires2159 laissent ordres3/15/20 inchangés ; répétition du même encounter n'ajoute pas d'XP. Il ne s'agit pas de portes/consoles/boss naturels ni de rewards exacts de quête.
- [x] Chargement réel803 confirmé dans deux sessions ; la capture1114 est Loading0%, aucun monde1114 chargé prouvé. Quatre PNG inspectés (CopHUD/monde,1114loading) ; acquisitions échouées exclues. Deuxième command002 non dispatché exclu.
- [ ] P0 donjons : scénarios23 mappings/188objectifs, interaction/escort/cores/rubble/escape et boss naturels A–Z. Conflits836 Executioner2332/Pterothan2104 et838 Ogrix2272/Rashnu2159 à résoudre.862/506 positifs/reconnect/redémarrage natifs non exécutés avec succès dans ce lot.
- [ ] P0 physique : **192 erreurs client Broadphase pendant transition803** dans la deuxième session ; erreurs1114 également. Chargement803 ne certifie ni collision ni spawn sain. Cibler corps/positions/limites/assets, puis portes et trajets naturels bidirectionnels.
- [ ] P0 spawns/géométrie/IA : surfaces combat de toutes les cartes, tables de spawn, navigation/tirs/collisions, patrols/respawn/factions. Catalogues hubs120/58/48 points ne certifient pas couverture totale ;803ambiance0points n'exclut pas son boss.
- [x] **(Round 22g : 6 clients / 3 zones validés en jeu — tous Playing, scénarios tandem PASS, combat PNJ, 10,8 min sans erreur serveur, lag tick ~32 ms ; lag réseau simulé validé Round 22h (RTT ~95 ms, 1 % de perte, scénarios PASS, transfert de zone OK) ; endurance 27 min sans erreur Round 22i ; endurance 1 h sans erreur ni fuite Round 22j ; reste skills clients simultanés)** P0 multijoueur/lag/performance : six clients/trois zones, skills/tirs concurrents avec barrière mesurée, RTT/jitter/perte/réordonnancement/rewind, IA entre factions, cycles chargement/déchargement et profils ressources/soak.
- [ ] MCP/paquet/UI : tracesIA/rewind/tickbarrier/GPU/teardown et payload4096tronqué ; préflight public strict/ownership/chemins/migration ; camera/paperdoll/usage équipement ; transaction durable rewards/checkpoints et tous systèmes du maître.
- [x] **773 lignes d'exigences originales conservées intégralement.** Jeu et serveurs des deux stacks fermés, zéro processus vérifié ; flush seconde session confirmé, flush première échoué conservé. Seed seconde session tutoriel, pas restart durable des victoires de la première. Sauvegarde delta suivis : `D:/DevBackups/PIN/PIN_2026-10-12_12-32-40.zip` (RELEASE_TODO, MASTER_QA_TEST_PLAN uniquement).

## Reprise du12 octobre 2026 — missions/MCP, bilan historique précédent

**Release complète NON PRÊTE / NON CERTIFIÉE.** Ce bilan prévaut sur les statuts historiques ci-dessous. Rapport : `research/testing/MISSION_RELEASE_REPAIRS_20261011.md`.

- [x] SIN répété/faux reçus ne remplacent plus le garage425 ; équipement exige un slot secondaire possédé et accepté. Route native TC4/MID196 traitée et reçus malformés rejetés. Rééquipement secondaire existant prouvé par request/response natifs ; achat/usage et UI complets restent ouverts.
- [x] Checkpoints persistés ;425stage1/stage2 après reconnexion,636stage0 puis475 après redémarrage serveur complet. Rejet de checkpoint ne bloque plus l'activation normale ; écriture échouée reste visible au flush. Transaction récompenses/checkpoints encore ouverte.
- [x] Défaut475 découvert en natif et corrigé : jumpjet ne remplace plus l'arrivée aux waypoints.13 régressions réussies ; reçu client natif négatif. Essai physique après correction sans mouvement observé : NON CERTIFIÉ ; parcours complet encore à tester.
- [x] Suite finale .NET1298PASS/0FAIL/0SKIP ; build incrémental Release0erreur/0warning. Python final169PASS/1SKIP (privilège symlink Windows),77.28s, avec recorder inclus ; les24 cas ciblés se recoupent. Ancien abort242 et1283PASS/2FAIL conservés ; sous-suites non additives.
- [x] MCP : logs de stack possédée/rotation client ; sous-zone native corrigée (`Copacabana`) ; pages limitées sans consommation de la fin, export JSONL borné/reprenable/hashé. Natif80 marqueurs48+32 ; export2+78 avec reprise. Redaction des artefacts JSON corrigée pour les prochaines sessions et testée ; fichiers historiques malformés conservés avec dérivation documentée.
- [x] Chunk collision absent/vide/malformé retentable :8 régressions. Aucun déchargement ni géométrie complète certifié.
- [ ] P0 donjons :23 mappings/188objectifs audités ; une victoire saute encore portes/consoles/escortes et des kills quelconques satisfont certains boss/débris. IDs Ogrix/Agrievan et scripts précis à établir avant bindings ; wrapper de victoire ne certifie pas le contenu. Voir `DUNGEON_PROGRESSION_REMEDIATION_SURVEY_20261011.md`.
- [ ] P0 portes/monde : ciblage natif, ouverture visible, passage naturel dans les deux sens ; couverture des mobs sur toutes les régions/surfaces et tables de spawn ; collisions/nav sur tous les trajets. Caméra/aperçu personnage et deux dernières captures montrant le logo restent ouverts.
- [x] **(Round 22g : 6 clients / 3 zones validés en jeu — tous Playing, scénarios tandem PASS, combat PNJ, 10,8 min sans erreur serveur, lag tick ~32 ms ; lag réseau simulé validé Round 22h (RTT ~95 ms, 1 % de perte, scénarios PASS, transfert de zone OK) ; endurance 27 min sans erreur Round 22i ; endurance 1 h sans erreur ni fuite Round 22j ; reste skills clients simultanés)** P0 multijoueur/réseau/performance : six clients simultanés/trois zones, skills et tirs concurrents, lag réel/RTT par tireur, IA entre factions, streaming/déchargement/compteurs de ressources et charge soutenue. Trois clients Playing historiques ne ferment pas ces gates.
- [ ] MCP encore incomplet : barrière tick, traces IA/rewind, profiler GPU et teardown ; payloads du ring tronqués au-delà4096caractères, historique écrasé non récupérable. `all_release_tests_executable=false` reste exact.
- [ ] Préflight public strict, ownership/migration, chemins d'assets E:, transaction rewards/checkpoints, gameplay A–Z et variantes de reprise/failure de chaque contenu.
- [x]773 lignes d'exigences conservées. Plan externe restauré depuis le ZIP16:19:38 après disparition ; sauvegarde01:30:54 échouée explicitement exclue. Captures/logs/artefacts conservés ; toutes les cinq stacks de ce lot fermées, processus vérifiés.

## Audit release du 11 octobre 2026 — client décompilé et serveur

État courant : **release complète NON PRÊTE / NON CERTIFIÉE**. Rapport et backlog
RR-01 à RR-14 : `research/testing/RELEASE_READINESS_CLIENT_SERVER_20261011.md`.
Ce bilan courant prévaut sur les entrées historiques contradictoires ci-dessous.

- [x] Inventaire reproductible : 563 missions (278 non-succès), 1715 objectifs dont650 pour ces278 missions, 39 zones/565 sous-zones ; CSV par mission et zone dans `research/testing/runs/release-readiness-20261011/`. Les anciens waypoints absents ne concernent aucune des278 missions non-succès.
- [x] Tests frais : **294 .NET réussites, 0 ignoré** (missions/spawns/IA/portes/monde) ; **53 Python réussites, 1 ignoré** (MCP/QA/réseau simulé). Pas de nouvelle session native ni de certification gameplay complète.
- [x] Scan NuGet frais : 26 projets, aucune vulnérabilité signalée. Les alertes dépendances du1 octobre sont historiques, pas le résultat courant.
- [x] P0 missions : SIN répété avance425 **(Round 22, 2026-10-14 : vérifié en jeu : sin_uplink/interact/terminal_sin n'avancent plus 425 ; stage2 conservé après redémarrage client))** ; étape perdue après reconnexion ; validation de la bonne cible/slot/item/action serveur encore incomplète. Parcours469→425 et sauvegarde de tous les checkpoints à reprendre.
- [ ] (Round 22c revue : le code actuel ne crédite que la ligne finale liée exactement (mission/titre/boss) et jamais les retours ; les étapes portes/consoles de 838 restent du contenu à reconstruire) P0 donjons : `OnInstanceEncounterWon` complète les étapes non classées retour. Mission838 prévoit porte, combats et quatre consoles GiGi : restituer chaque étape obligatoire et ne pas certifier le scénario par le seul décès du boss. Les bons IDs de plusieurs boss sont déjà corrigés ; leurs phases/contenus complets restent ouverts.
- [ ] P0 portes **réintégrées à la demande utilisateur** : liste interactive native vide aux derniers essais ; caméra obstruée, ciblage/réplication/collision à isoler. Passage naturel dans les deux sens, multijoueur et interactions spécifiques de mission non validés.
- [ ] P0 monde/spawns : seuls catalogues ambiants448/1030/162 =120/58/48 points. Types SDB valides ; couverture des surfaces/régions inconnue. Commandes ActivateSpawnTable/UpdateSpawnTable non câblées ; activation ignorée dans le dernier log. Des boss/patrols/encounters existent aussi dans les instances.
- [ ] P0 géométrie : configuration source `LoadMapsCollision=false`, chunks locaux de hubs seulement ; garantir collisions serveur le long de tous les trajets et tirs. Navigation initiale23 nœuds en448 uniquement, destination directe sans chemin ; validation terrain/IA sur toutes les cartes ouverte.
- [x] **(Round 22g : 6 clients / 3 zones validés en jeu — tous Playing, scénarios tandem PASS, combat PNJ, 10,8 min sans erreur serveur, lag tick ~32 ms ; lag réseau simulé validé Round 22h (RTT ~95 ms, 1 % de perte, scénarios PASS, transfert de zone OK) ; endurance 27 min sans erreur Round 22i ; endurance 1 h sans erreur ni fuite Round 22j ; reste skills clients simultanés)** P0 certification : six clients/trois zones, skills/tirs simultanés, lag réel/rewind par tireur, IA entre factions, chargements/déchargements et performances soutenues restent à exécuter. Trois clients Playing multizone déjà prouvés le10 octobre ne ferment pas ces gates.
- [ ] MCP : compléter barrière par tick, profiler/teardown/trace IA/rewind ; corriger logs serveur anciens et gros exports. `all_release_tests_executable=false` reste exact.
- [x] **(Round 22k : paquet frais `PIN_release_22k` → préflight PASS : mode strict, ClaimUnownedCharacters=false, admin restreint, TestDrive désactivé)** P0 public : préflight frais BLOCK — comptes `open`, `ClaimUnownedCharacters=true`, trois chemins d'assets pointant vers une autre installation. Assets locaux présents surE:, configuration/paquet strict et migration à valider avec les vrais clients.
- [ ] Aperçu personnage/caméra et équipement secondaire natif positif restent non résolus. Déchargement des chunks serveur et retentative après chunk manquant à vérifier ; contenu ARES encore approximatif faute de scripts originaux.
- [x] Plan maître773 exigences distinctes conservées ; aucun PASS gameplay ajouté par cet audit statique et ces tests de composants. Distribution spatiale illustrée dans le rapport, sans faux pourcentage de couverture.

## Archive du client — 11 octobre 2026

- [x] Dernière reprise statique : 41 292 entrées LPF, 29 506 animations faciales distinctes décodées ; 381 ressources inspector avec leurs noms, dont 221 textes et 159 images. 69 blocs candidats BNV/SCZN supplémentaires.
- [x] Textures : 2 464 mipmaps faibles décompressés, 2 462 aperçus PNG ; surplus bruts préservés, volume 3D correctement réduit. Les 2 418 corps DXT concordent exactement avec les DDS installés. Deux formats sans aperçu restent explicitement conservés. 33 niveaux OVLM structurés, bits des masques encore inconnus.
- [x] Shaders : 9 753 bytecodes désassemblés ; 432 ensembles nommés, 188 312 variantes et aucune référence manquante. Sources HLSL originales et sens des flags non certifiés.
- [x] Accès rapide : assets-v8.sqlite (84 364 ressources contenues), search-archives-v2.sqlite (45 103 documents), dialog-reference.sqlite (39 261 dialogues / 175 293 textes). Toutes les entrées LPF rejoignent un dialogue SDB. Preuves : resource-recovery-verification-v2.json et RESOURCE_ARCHIVE_RECOVERY_20261011.md.
- [x] Géométrie virtuelle : 14 814 pages non vides, 397 076 442 octets et 16 271 881 enregistrements bruts ; tous les CRC natifs et populations d’usage concordent. Collisions/rendu/sens des enregistrements encore inconnus.
- [x] Textures virtuelles : sept tables vérifiées avec un codec indépendant ; 15 660 tuiles installées récupérées (769 720 320 octets), zéro échec CRC. 63 tests d’outils et vérifications indépendantes réussis ; trois aperçus supplémentaires inspectés. Les tentatives échouées restent conservées.
- [ ] Cinq JBA restent sans extraction complémentaire. Niveaux virtuels0–2 absents localement (964 900 références) ; 1 166 324 823 octets VT non référencés restent à analyser.
- [x] Lecteur0129e560 réparé dans une session Ghidra en lecture seule : faux NoReturn/CALL_RETURN retirés en mémoire, 65 octets et boucle des sept niveaux retrouvés ; changements abandonnés en fin de session. Catalogue courant code-v4.sqlite (780 082 appels), recherche complémentaire search-native-controlflow-v1.sqlite.
- [ ] Auditer les autres appels inférés sans retour/blocs oubliés : 20 891 fonctions candidates sur le moteur pré-patch, dont le lecteur réparé ; omissions encore à démontrer pour les autres. Audits séparés nécessaires pour les deux autres variantes. Réindexer aussi les nouveaux appels indirects du lecteur.
- [ ] JBA : hypothèse de pointeurs/blocs bornés enregistrée pour les cinq chemins (quatre empreintes), sans lecteur natif ni décodage des payloads ; statut provisoire conservé.
- [ ] Lacunes sémantiques : Les 578 noms de colonnes restent non résolus ; 150 occurrences disposent désormais de candidats à examiner. Les validations gameplay/client/serveur/réseau restent ouvertes.

- [x] Base locale consultable : `research/client_knowledge/README.md`. Inventaire de 31 905 fichiers avec empreintes (sauvegardes incluses), 7 061 ressources texte, chaînes et métadonnées des exécutables.
- [x] SDB réelle entièrement extraite : 575 tables, 1 523 277 lignes ; noms des tables vérifiés, schémas et valeurs brutes conservés. Colonnes sémantiques encore à vérifier.
- [x] 3 091 noms de colonnes sur 3 669 rapprochés par hash des structures serveur ; 578 inconnus conservés. `query_table.py` permet les recherches par colonne : mission id469 retrouvée à la ligne116 avec 12 colonnes nommées. Sémantique de gameplay encore à valider.
- [x] Six assemblages .NET décompilés, 203 fichiers C# indexés. Désassemblage du moteur pré-patch Steam enregistré (environ 317 Mo). Catalogue de 897 chaînes de documentation API.
- [x] Index v2 : intégrité SQLite OK, provenance .NET conservée, scripts actifs prioritaires. Six tests des outils réussis ; finaliseur testé sur processus actif/terminé et timeout incomplet.
- [x] Première passe native terminée : 790 566 fonctions exportées, 89 échecs C et un plugin Flash non importé. Index `search-final.sqlite` intègre cette passe, intégrité OK et aucune empreinte manquante.
- [x] Reprise native : les 14 échecs des trois variantes du moteur sont récupérés, ainsi que deux fonctions de dépendances. Chacune des trois variantes possède maintenant un export C pour ses 188 668 fonctions découvertes. Les 73 échecs C restants disposent de p-code : 14 494 instructions, zéro erreur d'export. Pas de sources originales revendiquées.
- [x] Code relié aux API : 895/897 chaînes d'usage avec références natives ; 260 029 liens d'appel, 41 989 chaînes définies. `code_index.py` permet l'accès direct à la routine et ses appels par adresse/empreinte.
- [x] Assets : sommets/bornes de 8 891 modèles, 533 conteneurs worldMap et 38 en-têtes de zones ; 281 gtchunk, 25 571 blocs et 5,94 Go décompressés. Écarts de taille conservés ; collisions et sémantique des blocs non certifiées. 14 tests d'outils passent.
- [x] Flash exporté : 55 714 fonctions ; désactivation des références constantes toujours signalée. Deux échecs supplémentaires récupérés. Les 54 empreintes natives attendues sont exportées : 846 280 fonctions découvertes, 98 échecs C restants avec 17 623 instructions de p-code, zéro erreur d'export bas niveau.
- [x] Publication enrichie vérifiée : 2 430 194 documents. `code-v3.sqlite` intègre les 18 récupérations et les trois graphes moteur (780 081 appels). `assets-v4.sqlite` donne accès par identifiant numérique de fichier, nom ou empreinte ; `search-supplementary.sqlite` contient les derniers ajouts.
- [x] Modèles : structure connue des 8 891 bMesh lue jusqu'à EOF, 24 180 888 faces et squelettes/points d'attache/matériaux conservés. Modèle217988 : 60 UV non finis, bits exacts préservés ; sens inconnu, pas de corruption ni de collision certifiée.
- [x] Ressources : 4 164 fichiers binaires avec en-têtes/chaînes, 2 808 blocs candidats dans les 38 zones ; 10 317 en-têtes d'images, sans décodage des pixels. 383 textes supplémentaires, dont matériaux terrain, shaders, OBJ et deux Lua avec séparateurs de contrôle. Deuxième chemin SDB identique par empreinte.
- [x] 28 tests d'outils réussis, compilation Python vérifiée. Bilans de provenance et limites dans `research/client_knowledge/README.md` ; fichiers de couverture par chemin disponibles.
- [x] Métadonnées des 22 polices, six vidéos et onze curseurs ; index dédié `search-font-media.sqlite`, catalogue final `assets-v4.sqlite`. Couverture V3 : trente chemins sans extraction complémentaire, formats propriétaires explicitement listés. Les autres ressources n'ont pas toutes une sémantique entièrement décodée.
- [ ] Assets binaires, erreurs natives, liens sémantiques et vérification dynamique restent nécessaires. Pas de récupération totale revendiquée ni de sources C++ originales garanties.
- [x] Jeu et serveurs QA fermés ; les analyses statiques n'ouvrent pas le jeu.

## Reprise du 11 octobre 2026 — missions, priorité actuelle

- [x] Deux faux succès corrigés et reproduits en RED : ouverture d'inventaire validant l'équipement ; mauvais terminal validant les missions SIN469/636. Contrôles natifs négatifs/positifs avec captures et logs : `research/testing/NATIVE_MISSION_TRIGGERS_20261011.md`.
- [x] Missions/récompenses194 réussites, suite .NET complète1206 réussites, zéro ignoré. Récompense469 unique (+250XP/+10Crystite), valeurs et mission active conservées après reconnexion.
- [x] Interaction SIN répétée avance encore **(Round 22, 2026-10-14 : corrigé, voir ci-dessus)** les étapes garage425 ; progression d'objectif425 retombe de stage2 à1 après reconnexion. Deux défauts prouvés à corriger.
- [ ] Équipement secondaire natif positif non validé ; aperçu du personnage défectueux ; vérification du slot/item réel et des assets nécessaire.
- [ ] MCP : tail serveur ancien renvoyé pendant nouvelle stack ; corréler les logs de processus possédés. Gros snapshots refusés ; petite pagination timeline réussie.
- [~] Portes mises de côté pendant cette reprise nocturne ; réintégrées dans l'audit release du11 octobre à la nouvelle demande utilisateur. Pas de certification des missions complètes/donjons/multijoueur/lag/IA.
- [x] Toutes les sessions de jeu de cette reprise arrêtées. Nouvelle demande : décompilation et base locale consultable du client.

## Reprise du 10 octobre 2026 — état prioritaire

- [x] Corrections ciblées : ACK de sortie tardif, corps physique en réentrée, annulation des portes après départ/mort, permissions conservées. Régressions documentées dans `research/testing/QA_RESUMPTION_20261010.md` ; les sous-suites se recoupent.
- [x] Captures du monde réel/HUD inspectées ; backend MCP desktop avec PID/HWND et contrôles de visibilité. L’ancien blocage « seulement logo » ci-dessous est historique.
- [x] Séquences GSS conservées : PlayerReady natif et trois clients Playing dans trois shards distincts (448/1030/162), mouvement réel et captures inspectées. Première correction seule insuffisante : historique conservé.
- [x] Arrivée par défaut : hubs55/72, 22 régressions ciblées ; transferts natifs sans avant-poste vers1030/162 en Playing. Retour448 et réentrée448 en Playing ; déplacement latéral/arrière observé. Géométrie complète non certifiée.
- [x] Charge35366 activée par touches réelles : activation serveur et cooldown client corrélés. Batch Lua refusé (API user-initiated), donc aucune simultanéité certifiée.
- [x] Suites finales après correctifs : .NET1196/1196, zéro ignoré ; TestDrive/scripts Python172 réussites/1 ignoré. Ancienne suite concurrente abandonnée767 reste invalide.
- [ ] Portes : essais E natifs sans interaction confirmée ; terminaux présents/interactifs côté serveur mais liste native vide, caméra/géométrie/ciblage/réplication à investiguer. Aucun passage naturel ni reward validé. Deux sens/multijoueur/slots restent ouverts.
- [x] Entrées MCP : numpad/bouton central, relâchement garanti, refus SendInput partiel explicite, clavier sans déplacement du curseur, focus déjà actif conservé. 15 régressions ciblées.
- [ ] Diagnostics MCP : export timeline trop volumineux refusé au-delà200000 caractères ; prévoir export borné/fichier. Événements perdus/filtrés documentés. Sandbox natif sans loadstring ; ne pas compter les appels API refusés comme gameplay.
- [ ] Missions/objectifs/donjons/rewards A à Z, six clients/trois zones, combat/skills simultanés, lag/rewind, IA, chargements/déchargements et performance restent non certifiés. Commands aptitude non implémentées signalées par les audits récents.

Évidence et plan de reprise : `research/testing/QA_RESUMPTION_20261010.md` ; artefacts `research/testing/runs/repair-20261010/`. Dernier bilan natif : `research/testing/NATIVE_ARRIVAL_DOOR_PROBES_20261010.md`. Jeu et serveurs de test fermés, PIDs vérifiés. Release non certifiée.

## Reprise des tests du 7 octobre 2026 — résultats historiques

- [x] Build Release : 0 erreur, 18 avertissements. Suite serveur actuelle : **1168/1168**, zéro échec/ignoré (4 min 15 s). Le fichier `full-reviewed.log` du 4 octobre contient aussi une fin **1164/1164** : son ancien statut « en cours » est dépassé.
- [x] Python TestDrive/scripts release/agent : **152 réussites, 0 échec, 1 ignoré**. Le test de confinement par lien symbolique est ignoré faute de permission Windows ; exception de nettoyage du répertoire temporaire partagé conservée dans le log. Ces réserves ne sont pas une réussite de couverture complète.
- [x] Client et serveur réels via transport MCP stdio, sur copie isolée de ServerData : **9 scénarios réussis, 1 ignoré**. Identité, position au repos, santé, progression, cache Elite et trafic contrôlés. L'ignoré concerne les missions : les 51 infos natives portent des noms mais aucun identifiant comparable.
- [x] **P0 multizone reproduit** (corrigé 2026-10-14 Round 21 : scope du personnage perdu quand le client demande son keyframe avant EnterZoneAck ; 448→1030→448 vérifié en jeu) : deux clients distincts connectés ; premier joueur en `Playing` sur 448, second transféré administrativement vers 1030 et resté `Loading` pendant 120 s. Son journal confirme `system/maps/1030.zone`. Aucun succès de jeu simultané dans les deux zones, de combat, de missions ou de déchargement n'est revendiqué. Investiguer la fin de chargement et le trajet `PlayerReady` ; cause non démontrée.
- [ ] **Capture visuelle non valide pour gameplay** : `game_capture` fournit le logo Firefall, y compris avec une fenêtre ciblée par PID. Une image non noire ne prouve pas une vue de jeu actuelle. Distinguer écran de chargement réel et surface graphique ancienne ; obtenir une capture native du rendu avant les validations visuelles.
- [ ] Journaux client : avertissements GUI/son/ordre des objectifs toujours présents. Les scénarios MCP réussis ne certifient pas un client sans erreurs. Les tails serveur/Matrix examinés sont sans WRN/ERR, mais restent une fenêtre limitée.
- [x] Agent installé à jour (CheckOnly) ; SHA256 du `clientdb.sd2` conforme à l'inventaire du plan. Toutes les stacks de cette reprise arrêtées ; aucun commit/tag/push.

Preuves et réserves : `research/testing/TEST_RESUMPTION_20261007.md`. Artefacts : `research/testing/runs/resume-20261007/`, `resume-20261007-multizone/`, `resume-20261007-multizone-retry/` ; rapport natif `Tools/testdrive/runs/mcp_20261007T181204/report.md`. Le master QA reste non certifié : ces vérifications ne couvrent pas tous les contenus et variantes.

Backup delta du suivi et du pilote : `D:\DevBackups\PIN\PIN_2026-10-07_18-09-55.zip` ; pilote seul avant ajustement : `D:\DevBackups\PIN\PIN_2026-10-07_18-11-37.zip`.

## Validation MCP du 4 octobre 2026 — état actuel

### Suite : isolation des sauvegardes et reconnexion (4 octobre, 18 h 40)

- [x] Cache des personnages limité à chaque dépôt/fichier ; reproduction RED du mélange entre deux fichiers, corrigée. Récupération des couleurs `null` limitée aux lectures de stockage, avec identité, propriétaire et progression conservés.
- [x] Rechargement des écritures de même date mais de taille différente ; attribution de compte synchronise toute la liste ; disponibilité des noms et suppression voient les personnages créés par une autre instance. Régressions ciblées finales : 59/59.
- [x] Suite complète après isolation/migration/fraîcheur : 1164/1164, zéro échec/ignoré. Répétition sur les deux derniers rechargements en cours ; cinq anciens échecs de persistance absents.
- [x] Client et serveur lancés ensemble via MCP : sélection Elite, redémarrage du client et respec vérifiés sur fixture isolée ; points/amélioration conservés après reconnexion. 9/9 scénarios MCP, aucun ignoré ; stack arrêtée proprement.
- [x] Reroll : commande227 **(Round 22, 2026-10-14 : handler implémenté, EliteLevels_RerollCompleted reçu par le vrai client avec 3 nouvelles cartes ; coût non débité, voir APPROXIMATION_REGISTER)** traitée mais aucune réponse après sa requête ; les deux anciennes réponses capturées appartiennent à la sélection/respec. Coût/respec et bonus appliqués au gameplay restent ouverts.
- [x] **(Round 22e : validé en jeu 14/10 22:28 — plus d'erreur « Found 0 uint data entries »)** Nouvelle preuve native : cartes Elite123/124/120 rejetées car `AdditionalInfo` contient zéro entier ; valeur exacte à extraire d'une capture brute. Les 9 scénarios ne certifient pas l'absence d'erreurs client.

Preuves : `research/testing/PERSISTENCE_ISOLATION_REROLL_20261004.md` ; vérification physique `Tools/testdrive/runs/mcp_20261004T183702/report.md`. Ces résultats remplacent les anciens constats de persistance et nuancent la validation des cartes Elite.

### Suite : récupération MCP et radio (4 octobre, 17 h)

- [x] `stack_start` renvoie désormais `isError:true` pour `LaunchError`/absence de session en monde ouvert au lieu de couper la réponse HTTP ; les processus démarrés par une tentative échouée sont arrêtés, les processus externes restent intacts. Régression serveur/client/session et reprise couvertes.
- [x] Radio : liaison XML `ON_DEBUG_EVAL → OnDebug` orpheline retirée ; `OnDebug` n'existe pas dans le Lua prod-1962 extrait ni installé. Événements radio réels, portraits et sous-titres conservés. Source du patch, installation locale et deux archives ZIP synchronisées.
- [x] Tests : RED 6 échecs/25 réussites ; GREEN 31/31 ; suite Python élargie 99/99 ; session physique finale MCP 8/8 sans ignoré. Réveil TestDrive répété sans aucune erreur radio.OnDebug ; tentative de second démarrage renvoie une erreur exploitable et la session existante survit. Stack de test arrêtée proprement à la fin.
- [ ] (Round 22e validé en jeu : objectifs sans avertissement ; erreur cache elitelevels = transitoire au login, expliquée par RE (reset client à l'« Entering match ») ; CraftPin/MPU : logs de chargement seulement) Restent : cache elitelevels, doublons CraftPin/MPU, DNS/RPC HTTP, objectifs 301/303/305/306 absents, categories d'inventaire à confirmer par SDB. Aucun warning n'a été supprimé pour masquer ces défauts ; aucune classification d'inventaire devinée.

Preuves : `research/testing/MCP_RECOVERY_RADIO_20261004.md`. Backups ciblés : `PIN_2026-10-04_17-05-36.zip` (MCP, tests MCP, Radio.xml installé), `PIN_2026-10-04_17-11-03.zip` (deux archives client, RELEASE_TODO.md, runner de validation). Archives plus anciennes que 90 jours purgées dans `D:\DevBackups\PIN`.

Rapport : `research/testing/MCP_AUDIT_LOG_ROLLOVER_20261004.md`. Ce complément prévaut sur les anciens blocages de lancement ; les entrées datées plus anciennes restent historiques.

- [x] Autorisation propriétaire : lancement de FirefallClient.exe et tests via MCP ; interdiction active retirée. Aucun commit/tag/push.
- [x] Build Release réussi ; suite complète finale **1161/1161**, zéro échec/ignoré. Première passe : 1156 réussites/5 échecs de persistance ; reproduction isolée 5/5, nouvelle suite complète 1161/1161. Cause des échecs initiaux non démontrée, conserver cette réserve.
- [x] Python : TestDrive **64/64**, scripts release/login/agent **28/28**. Paquet portable généré et smoke web/Matrix réussi (requête non signée refusée HTTP401).
- [x] Session réelle MCP en monde ouvert : deux passes de 7 réussites/2 ignorés chacune ; retest final 7 réussites/0 ignoré. Identité, position, santé, progression, téléportation, chat, changement de frame et transport contrôlés sur les passes correspondantes.
- [x] Journaux saturés : rotation à la limite de taille activée pour master, journaux par système et Matrix ; fichier `master_20261004_001.log` réellement créé, nouveaux événements relus par MCP.
- [ ] Priorités restantes : comptes stricts avec client natif/proxy TLS ; charge multi-client ; persistance/reconnexion longue ; erreurs client radio.OnDebug, HTTP et objectifs SDB ; avertissements de catégories d'inventaire ; scripts retail et contenu authored manquants. Le mode de cette session de développement reste `open` ; aucun certificat de production générale n'est délivré.

Backups delta : `D:\DevBackups\PIN\PIN_2026-10-04_16-47-31.zip` et `PIN_2026-10-04_17-00-52.zip` (RELEASE_TODO.md uniquement), `PIN_2026-10-04_16-50-43.zip` (GameServerModule.cs et MatrixServerModule.cs uniquement).

Contraintes permanentes : **ne jamais commit** (aucun commit, tag ni push) · backup delta avant édition → `D:\DevBackups\PIN`. Lancement de FirefallClient.exe et tests via MCP autorisés explicitement par le propriétaire le 4 octobre 2026.

## Audit indépendant du 3 octobre 2026 — revue de code, correctifs appliqués

Revue statique complète des chemins réseau, comptes, économie et distribution. **Aucun build ni test n'a pu être
exécuté pendant cette session** (pas de SDK .NET dans l'environnement disponible) : tout ce qui suit est écrit mais
**non compilé**. Première action obligatoire : `dotnet build PIN.sln -c Release` puis la suite complète
(`Tests/PIN.Tests`, nouvelle classe `Release/ReleaseHardening20261003Tests.cs`).

Décisions propriétaire (3 octobre) : la licence n'est pas un frein (studio disparu, reconstruction libre) ; le
`FirefallClient.exe` patché reste dans le paquet client ; aucun commit.

### P0 corrigés (nouveaux, non couverts par les audits précédents)
- [x] **SocketID Matrix limité à 256 valeurs** (`0xFF00FF00 | 0..255`, hérité d'upstream) → collisions entre joueurs simultanés et énumération triviale des sessions. Désormais 32 bits aléatoires cryptographiques, jamais 0. `UdpHosts/MatrixServer/MatrixServer.cs` (`GenerateSocketId`).
- [x] **Détournement de session UDP** : le GameServer routait les datagrammes par SocketID seul. Une session est maintenant liée à l'adresse+port qui l'a ouverte ; tout datagramme d'un autre endpoint est rejeté (journal échantillonné). `UdpHosts/GameServer/GameServer.cs` (`RetrieveClient`, `SameEndpoint`). Conséquence : un client dont le NAT change de port doit se reconnecter.
- [x] **Déni de service UDP** : chaque SocketID inconnu créait un joueur sans plafond, file d'entrée non bornée, Matrix journalisait chaque paquet en hexadécimal au niveau Information. Ajouts : `MaxClients` 1000, `MaxSessionsPerAddress` 16, `MaxPendingSessions` 128, éviction des sessions sans Login silencieuses depuis `PendingSessionTimeoutSeconds` 15 s (suivi des réceptions propre, `NetLastActive` bougeant aussi à l'envoi) ; file d'entrée bornée à 65 536 datagrammes avec abandon compté (`Lib/Shared.Udp/PacketServer.cs`) ; traces Matrix passées en Verbose/Debug. Paramètres dans `App.config` / `App.Default.config`.
- [x] **Élévation admin par nom de personnage** : `validate_name` n'était qu'indicatif, `POST /api/v1/characters` acceptait n'importe quel nom (doublons compris) ; avec `AdminCharacterNames`, n'importe quel compte pouvait devenir admin. Corrigé à deux niveaux : (1) création : nom 3–20 caractères, lettre en tête, lettres/chiffres/`_`/`-`, unicité vérifiée sous verrou, `IsDev` client ignoré, frame de départ restreinte aux 7 frames de création, limite 40 personnages par compte (`CharactersController.cs`, `CharactersRepository.cs`) ; (2) admin : nouveau `AdminAccountUids` ; **en mode comptes strict, les noms ne donnent plus aucun droit** (`AdminService.IsAuthorized`).
- [x] **Crystite infinie** : `SanitizeRecord` remettait tout solde 0 à 10 000 à chaque sauvegarde. Supprimé ; le chargement applique maintenant aussi un solde 0 (`LocalCharacterPersistence.cs`, `CharacterInventory.cs`). Les fiches anciennes sans champ gardent la valeur par défaut 10 000.
- [x] **Relais de chat non authentifié** (`/chat/send` acceptait n'importe quel `SenderName`, `/chat/messages` exposait escouade/armée) : réservé aux appels loopback, message ≤ 1024 caractères, `limit` borné. Ne jamais exposer ces routes via le proxy.
- [x] **Speed hack** : 150 m acceptés par mise à jour de pose sans limite de fréquence (≈ 3 km/s à 20 Hz). Budget désormais `120 m/s × temps réel écoulé + 10 m`, plafonné à 150 m (`CharacterEntity.SetPoseData`). À valider en jeu : planeurs, véhicules, propulseurs, téléportations serveur (drapeau `IsTeleporting` inchangé).

### P1 corrigés
- [x] **Modération** : champ `Banned` sur le compte (`ServerData/accounts.json`) → 403 `ERR_ACCOUNT_BANNED` sur toute requête signée, plus de ticket Oracle, et refus au Login UDP même avec un ticket non expiré (`LoginGrants.IsAccountBanned`). Commande admin `kick <nom>` (`KickServerCommand.cs`). `current/status` renvoie l'état réel.
- [x] **Limitation de débit HTTP** (inexistante) : 600 requêtes/min par adresse, 5 créations de compte/h par adresse ; loopback et streaming d'assets exemptés ; configurable `Firefall:RateLimit` (`Lib/Shared.Web/BaseWebServer.cs`, `appsettings.json`).
- [x] **Proxy TLS** : prise en charge de `X-Forwarded-For`/`Proto` (proxies loopback de confiance + `Firefall:TrustedProxies`). Indispensable : les tickets Oracle sont liés à l'IP vue par l'hôte web, sinon le Login UDP échoue derrière un proxy.
- [x] Swagger désactivé hors Development (`Firefall:EnableSwagger`) ; le journal des 404 n'écrit plus les corps de requête (mots de passe possibles) hors Development (`Firefall:LogNotFoundBodies`) et jamais pour la création de compte.
- [x] Anti-rejeu : les nonces des requêtes en lecture restent en mémoire du processus ; seule une mutation réécrit `account-nonces.json` (avant : réécriture complète du fichier sous verrou global à chaque GET). Un nonce de GET reste inutilisable pour une mutation.
- [x] **Patch client** : l'auto-login de développement (compte « Ares », mot de passe sauvegardé, personnage « Hello ») était encore dans `system/bin/firefall.ini` distribué → vidé. `Install-ClientPatch.ps1 -ServerHost <adresse>` configure les deux `firefall.ini` (OperatorHost, assets, Matrix) et les lanceurs. README `.md` complété, `.txt` régénéré (il était corrompu en mojibake). Les deux `Firefall_Client_Patch_PIN.zip` régénérés (même liste de 39 fichiers ; SHA-256 `45ab1abe1f97e73d71462ea394bb97b685e8d369b8317de5b54986a359d19fad`).
- [x] Seq (`docker/compose.yaml`) : authentification conservée (`SEQ_FIRSTRUN_ADMINPASSWORD` obligatoire), ports liés à 127.0.0.1.
- [x] `Tools/release/RELEASE.md` : check-list de déploiement public (proxy, admins par UID, bannissement, limites, configuration client).

### Reste à faire (ordre de priorité)
- [ ] **Compiler et lancer la suite complète** sur la machine Windows ; corriger toute erreur de compilation introduite le 3 octobre. Puis smoke packagé (`Tools/package-release.ps1` → `Smoke-Release.ps1`).
- [ ] Session client réelle (P0-1, lancement via MCP autorisé le 4 octobre 2026) incluant désormais : connexion à travers le proxy TLS (compatibilité du client legacy non vérifiée), Login UDP après proxy (IP du ticket), déplacement rapide (planeur, véhicule, propulseurs) sans retour en arrière, création de personnage (noms refusés affichés correctement par le client ?), `kick`/`Banned`.
- [ ] Test de charge multi-clients (P1-4) : plafonds UDP, débit HTTP.
- [ ] Architecture à remplacer avant une population importante : achats via la paire de fichiers `transaction_request/response.json` (un appel à la fois, sondage 300 ms, délai 3 s) ; tous les personnages dans un seul `characters.json` réécrit à chaque sauvegarde ; aucune sauvegarde automatique de `ServerData`.
- [ ] Mot de passe de création de compte en HTTP clair tant que le proxy TLS n'est pas validé avec le client ; `accounts.json` contient des clés équivalentes au mot de passe (schéma imposé par le client) : protéger le fichier.
- [x] **(Round 22c : migration .NET 10 — Directory.Build.props, AeroMessages, PIN.Tests, FirefallServerManager en net10.0 ; scripts/launcher/bats/CI/RELEASE.md mis à jour ; build Release 0 erreur, 356/356 tests ciblés sous net10.0 ; serveurs démarrés sous runtime 10.0.9 sans erreur)** .NET 9 hors support le 10 novembre 2026 → migrer vers .NET 10 (LTS) et retester.
- [~] **(Round 22c : effacement `WebHostManager --erase-account` + `Remove-Account.ps1` (sauvegarde horodatée, JSON sans perte — testé sur copie : compte et personnage retirés, autre personnage identique) ; rétention des journaux 30 jours (GameServer/Matrix) ; modèle `PRIVACY.md` livré dans le paquet. Politique de confidentialité et CGU rédigées (`legal/`) et publiées par ClientApi sur `/legal/privacy` et `/legal/terms` (vérifié HTTP 200) ; opérateur MSDOS10, hébergement France ; **seul `Firefall:OperatorContact` (e-mail de contact obligatoire RGPD) reste à renseigner)** Données personnelles (e-mails, IP dans les journaux) : politique de confidentialité, conditions d'utilisation, suppression de compte, durée de conservation des journaux (RGPD, hébergement en France).
- [x] **(Round 22d : commit `a7e7e84` + sous-modules `62f8703`/`9b297dff` sur la branche `release/2026-10-14` ; `.gitignore` exclut ServerData, research, scratch, *.sd2 ; non poussé — les commits des sous-modules n'existent que localement)** Arbre Git : ~2 400 changements non suivis/non commités et modifications locales des sous-modules (`Lib/AeroMessages` 18 fichiers réels, `Lib/BepuPhysics2` 3) : la version publiée doit être produite depuis cet arbre de travail (pas depuis un clone). Décision : aucun commit.
- [ ] Items antérieurs toujours ouverts ci-dessous : 48 avertissements Havok à cache vierge, dette d'analyseurs, CI hébergée jamais exécutée, scripts retail manquants, décision 100 RB / 10 000 Crystite.

Backups delta de cet audit (`D:\DevBackups\PIN`) : `PIN_2026-10-03_00-19-47.zip` (25 fichiers source/config/doc avant correctifs), `PIN_2026-10-03_00-24-55.zip` (`CharacterInventory.cs`), `PIN_2026-10-03_00-26-32.zip` (appsettings, scripts release, README), `PIN_2026-10-03_00-27-35.zip` (deux `firefall.ini` du patch), `PIN_2026-10-03_00-30-50.zip` (ancienne archive du patch client).

Fichiers créés : `UdpHosts/GameServer/Systems/Admin/Commands/KickServerCommand.cs`, `Tests/PIN.Tests/Release/ReleaseHardening20261003Tests.cs` (socket IDs, liaison d'endpoint, plafonds/éviction, admin strict, noms, Crystite 0, budget de déplacement, loopback du chat, création de compte, bannissement ticket + filtre).

## Audit final du 1 octobre 2026 — release publique complète NON prête

### Correctifs et validation du 2 octobre 2026

Rapport actuel : `research/testing/RELEASE_REMEDIATION_RESULTS_20261002.md`.
Les observations de l'audit ci-dessous décrivent le baseline ; ce complément précise les corrections réalisées.

- [x] Anti-rejeu des mutations, concurrence des comptes, attribution exclusive et conservation du propriétaire ; ticket Oracle lié au compte pour UDP strict ; dispatch de jeu refusé avant authentification. Retries/reconnexion conservés.
- [x] Dépendances SQLite/cache corrigées ; rollback natif vérifié ; scan NuGet transitif : **0 entrée vulnérable signalée, 26 projets**.
- [x] Suite complète **1091/1091**, 0 échec/ignoré ; ciblés finaux **33/33** ; Python **56/56**, quatre Lua + contrôle négatif et sept tables JSON validés.
- [x] Paquet portable publié hors checkout ; initialisation et lanceur validés ; API/Matrix démarrent ; HTTP signé Oracle200, rejeu401 et retry GET200 vérifiés sur les binaires publiés.
- [~] GameServer publié prêt et vivant, mais **48 avertissements de conversion collision Havok sur cache vierge** ; le gate sans avertissement échoue. Investigation géométrie requise, aucune suppression.
- [~] CI corrigée (tests portables, WPF Windows séparé, smoke du paquet). Jobs hébergés non exécutés ; dette d'analyseurs encore présente.
- [B] Session physique et doubles logs, interopérabilité des nouveaux tickets, scripts retail manquants, transport distant/runtime et décisions produit restent requis avant « finale et complète ». Installation de développement laissée en mode existant ; paquet neuf strict sans appropriation automatique.

Sauvegardes delta et liste des fichiers : rapport ci-dessus, sous `D:\DevBackups\PIN` ; aucune sauvegarde globale.

Rapport actuel : `research/testing/FINAL_RELEASE_READINESS_20261001.md` ; preuves dans
`research/testing/runs/release-audit-20261001/`. Cet audit remplace les anciennes affirmations
globales de certification ; les notes historiques ci-dessous restent conservées.

- [x] Suite Release : **1071/1071**, 0 échec/ignoré (30 septembre), tests Python **56/56**, quatre harnesses Lua et contrôle négatif anti-fuite validés.
- [x] Rebuild complet du 1 octobre, analyseurs actifs : **0 erreur, 1399 avertissements**. Un build incrémental ou `WarningLevel=0` ne prouve pas leur résolution.
- [x] Smoke serveur Release isolé : prod-1962, GSS V74/Matrix V32, UDP 25001, zones 448/1030/162, spawners 120/58/48, 0 WRN/ERR/FTL ; aucun client lancé.
- [x] Patch installé : SHA-256 identique pour **32 fichiers jeu + 4 addons**.
- [x] Préflight : décompte Git corrigé (`??` traité comme préfixe littéral). Inventaire observé : **680 entrées non suivies, 674 changements suivis**, pas 1354 fichiers non suivis.
- [x] **P0 sécurité** : (Round 22b, revue : écritures signées à usage unique (store persistant), lectures rejouables par route volontairement (client web frame) ; ticket UDP réutilisable 30 min volontairement (reconnexions) mais lié à l'IP, au compte propriétaire du personnage vérifié à chaque Login et au bannissement ; deux comptes derrière la même IP (127.0.0.1) validés en jeu chacun sur son personnage.) (Round 22 : `accounts.json` passé en `strict` + `ClaimUnownedCharacters=false`, deux vrais clients connectés/en jeu sans 401, requêtes non signées → 401 ; reste anti-rejeu/grant UDP/2 comptes même IP) comptes encore `open` ; migration des personnages sans propriétaire à sécuriser ; requête signée identique acceptée deux fois et grant UDP réutilisable confirmés par sonde isolée ; liaison de session authentifiée / test de deux comptes derrière une même IP / anti-rejeu compatible retries à réaliser. Activation strict seulement après validation du flux réel.
- [x] **P0 dépendances** **(Round 22, 2026-10-14 : résolu : Caching.Memory 9.0.20 et SQLitePCLRaw 3.0.2 dans tous les project.assets.json)** : `Microsoft.Extensions.Caching.Memory 8.0.0` et `SQLitePCLRaw.lib.e_sqlite3 2.1.6` signalés High par le scan NuGet (six projets chacun). Corriger les chaînes, vérifier SQLite natif, retester persistance/économie et rescanner.
- [x] **P0 distribution** **(Round 22, 2026-10-14 : `.bat` portables (paquet → Release → Debug, `PIN_ROOT` en paquet, `exit /b 0`), copiés par `package-release.ps1` ; bug `Initialize-Release.ps1` (affectation XmlNode) corrigé ; paquet `D:\DevBackups\pin_pkg_r22` : Initialize OK, Smoke PASS, `StartServers.bat` lance les 3 serveurs du paquet, 401 non signé, UDP 25000/25001)** : lanceur du paquet CI reproduit en échec (exit 1), trois `.bat` absents ; chemins Debug des scripts source incompatibles avec la publication plate. Préparer un paquet portable avec configuration/stockage initial puis tester hors checkout.
- [~] **P0 client réel** : achats, réparation, économie, LGV, escouade, changement de zone, comptes, persistance/reconnexion et doubles logs actuels ; lancement de `FirefallClient.exe` via MCP autorisé le 4 octobre 2026.
- [ ] **MCP (Round 22)** : un appel MCP concurrent pendant un `run_scenarios` long fige le runner sans erreur (progress figé : all_items 88099, all_machines 180). Lancer les exhaustifs sans autre appel, puis corriger la concurrence du serveur MCP.
- [ ] **P1 qualité/CI** : intégrer les tests et gates au workflow, traiter les avertissements, vérifier jobs Linux/macOS avec gestionnaire WPF, transport protégé et runtime maintenu ; .NET 9 arrive en fin de support le 10 novembre 2026.
- [B] **Complétude retail** : étapes authored M01–M22, terminal/virus S.O.S., scripts ARES et association complète tableaux/arcs, formule Nian et calendriers exacts. Source contemporaine février 2016 trouvée : fin Lunar New Year le 15 février, build exact inconnu ; fenêtre actuelle non confirmée, aucune valeur modifiée.
- [x] **(Décision propriétaire 2026-10-14 : oui, 100 RB / 10 000 Crystite conservés)** Décision produit : 100 RB / 10000 Crystite au démarrage ; acceptation explicite des approximations et ports volontaires avant l'étiquette « complète ».

Backups delta : `D:\DevBackups\PIN\PIN_2026-09-30_17-51-03.zip` (préflight + suivi),
`D:\DevBackups\PIN\PIN_2026-10-01_21-52-45.zip` (suivi avant cet audit). Purge >90 jours effectuée.

Dernière suite complète : **1071/1071** (2026-09-30) après durcissement comptes, hôtes web, ponts, durabilité et correction du duo S.O.S. ; build Release réussi (0 erreur), smoke GameServer headless Release : UDP 25001, zones 448/1030/162, spawners 120/58/48, 0 WRN/ERR/FTL dans le log du 30 septembre. Vérification physique du client toujours interdite. Détails : `research/testing/RELEASE_HARDENING_20260930.md`, `research/testing/RELEASE_BUILD_SMOKE_20260930.md`, `research/testing/SOS_ALIYAN_TARANTUS_20260930.md`.
Lancement de FirefallClient.exe et tests via MCP autorisés par le propriétaire le 4 octobre 2026. Backup avant édition → `D:\DevBackups\PIN`.

## Round 8 (2026-09-29) — détails `research/testing/ROUND8_MISSIONS_DUNGEONS_20260929.md`
- [x] Respecs de perks consommés (règles PerkSelection.lua, minuteur 24 h, solde réel côté web).
- [x] Capacité d'inventaire 155 + 10/extension, ramassage refusé au-delà (récompenses toujours accordées).
- [x] Succès LGV (381) + succès comptés (world events, tornades, crashed thumpers, kills par faction, niveaux, Élite, escouade).
- [x] Missions : compteurs lus dans le texte, kill par description, paliers de niveau du Golden Path, progression auto sans bounties/dailies/tests, daily 435.
- [x] Donjons : Dredge 1032→1173, Proving Ground 861→1155, Kanaloa 1022 désactivé, timestamp Crash Down corrigé.
- [x] Bounties réels (round 9, `BountyBoard`) : clés JSON relevées dans FirefallClient.exe (bountyDefId, missionId, bountyType, bountyIsRare…), 60 bounties solo SDB + jumeaux [Rare] (10 %), 3 Quick/h, 5 Daily/jour, 3 Weekly/mardi, activation = mission secondaire, fin → BountyStatusChanged + point. Progression par encounters (LGV, crashed thumper, tornade, « zone events »). Exclus : bounties de groupe, saisonniers, « featured ARES job ».
- [x] Daily challenges (round 9) : 5 missions fréquence 3 par jour UTC (rotation), suivies sans remplacer la mission de campagne, reset à minuit, `SetClientDailyInfo` envoyé (Unk1 = secondes avant reset — sémantique non confirmée en jeu).
- [~] P1 Accord Missions instanciées (ta modif : cycle entrée/victoire/retour ; vérif 2026-09-29 : 4 zones inversées corrigées — 1101=810 Trespass, 1134=747 Catch, 1099=836 Taken, 1106=742 Off the Grid ; missions 1163/1164/1089 inexistantes dans le SDB pour Dredge/Jericho/ARES-Team ; boss génériques au lieu des vrais (Agrievan 2276, Serkan 1658, Septix 3133, Pyrexion 3145, Warden 2927)) : lien mission↔zone (entrée/victoire/retour) + contenu des 20 zones M01–M22 (positions réelles via chemins `.zone`).
- [x] PNJ de mission placés (round 9, `MissionNpcs`) : 17 PNJ SDB (Draper, Harrelson, Cato, Prince, Finch, LeRoy, Song, Hammer, Platt, Fuller, Ratchet, Crank, Cortese, Oilspill, Bruce, Dunai, Rasheed) posés à l'avant-poste cité par le texte ; s'approcher à 8 m valide l'objectif. PNJ introuvables dans le SDB (ex. Sgt. Levvy) → étape auto.
- [B] P2 ARES Jobs / Arcs (799) — transport natif et flux tableau→acceptation reconstruits au Round 10 ; l'arc Flight Recorder 1226 est maintenant rattaché à Sertao/FOB Sagan (zone 1030) d'après les notes officielles 1.6.1946. Les scripts retail et le lien complet tableau→arcs restent absents du SDB disponible ; les encounters ciblés actuels restent une approximation.

- [x] Round 9 : vrais boss SDB (Necronus 22 Razor's Edge, Agrievan 2276, Septix 3133 Homecoming, Warden 2927 ARES-Team, Serkan 1658 Gatecrasher) + succès de fin d'instance (401/388×10, 509/450, 717, 842, 1012/1017, 1018, 1201).

- [x] Dredge / Jericho / ARES-Team : liens vers des missions inexistantes (1163/1164/1089) retirés ; récompense = boss + succès (Dredge 1018, ARES-Team 1012/1017). Jericho : aucune mission ni succès dans le SDB → récompense du boss seulement.

- [x] Round 9b : 14 encounters monde des bounties (Super Bugs, Wounded Tanken, Campfire, Aranha Infestation, Crossfire, Firefight, Bandit Cache, Brontodon Carcass, Bird Ambush, Loot Pinata, Ambush, Captive Civilian Rescue, Brontodon King, Drop Pod) — `AmbientEncounterCatalog`, monstres SDB, planifiés au hasard, fin → objectifs correspondants.
- [x] Sgt. Levvy = SDB 2578 « Sergeant Levy » (Nutretic Processing).
- [x] Holdout: Jericho (v2) : répulseur destructible (SDB 2349, « Melding Repulsor is under attack »), butin accumulé, dropship d'extraction (SDB 2937) 30 s après chaque vague (texte SDB 748517), extraction = paiement + retour monde ouvert, répulseur détruit = butin perdu.
- [x] Bounties de groupe (1 carte : 1028/1026/1020, progression via opérations/missions à 2+). Encounters corrigés d'après les textes SDB (Giant Aranha 2346, Brontodon King 2077, Black Hills 1304, otages 2075 et Wounded Bandit 1180 à protéger).
- [x] Bounties saisonniers (Nian 20 jan–28 fév : encounter Nian Beast SDB 3106 + adorateurs ; Heart Candy 1–21 fév : bonbons Spicy/Honey/Valentine sur un autre joueur) et « featured ARES job » (1046-1051, via le job board).
- [x] ARES Jobs (round 10, `ArcJobService`) : protocole relevé dans FirefallClient.exe — EncounterToUIMessage « ENC_MENU_ARC_JOB_BOARD » {"<board>":[{arc,completed,pr,rep}]} (parseur 0xd27620), acceptation UIToEncounterMessage « StartArc » {arc,board} (0xd287c2), réponse « ENC_MENU_ARC_ACKNOWLEDGE » {status,info,arc}. 155 arcs PvE SDB (niveau = colonne « faction » = LevelBand), tableau = hub le plus proche (19 boards SDB), 8 jobs/jour. Contenu des arcs perdu → un job lance un encounter monde ciblé, fin = arc complété + bounties. Non vérifié en jeu. ENC_JOB_PROVIDERS fait (round 10b) : {"added":[{guid,jobBoardId,location{x,y,z}}],"removed":[]} (parseur 0xd27d80) envoyé à la connexion pour les terminaux job board du shard ; noms des clés de location supposés x/y/z.
- [x] S.O.S. M17 : le duo de boss est maintenant autoritaire (Aliyan SDB 2286 + Tarantus SDB 2287), avec victoire seulement après les deux décès et prise en compte de `CharacterDiedEvent` avant retrait des entités. Preuves et limites : `research/testing/SOS_ALIYAN_TARANTUS_20260930.md`.
- [B] Nian : les notes officielles demandent un scaling selon le nombre de participants, mais la formule retail n’est pas disponible ; aucune valeur arbitraire n’est livrée.
- [B] S.O.S. terminal : l’objectif « Install the Virus » et le verrouillage sont localisés dans le SDB, mais le script authored retail complet manque encore.
- [x] Web (6 oct.) : Steam — patch 1.6.1942 (11 févr. 2016) confirme l'événement Nian en février et sa mise à l'échelle selon le nombre de joueurs (implémenté : roster ×joueurs proches, max 5) ; Update 1.7 (26 avr. 2016) : Jericho niveau 45, récompenses par manche augmentant toutes les 5 manches (implémenté : +50 % par palier de 5). « Module Credits » absents du SDB prod-1962 → XP/Crystite conservés. Build/tests NON relancés (outil Windows déconnecté).
- [B] Dates exactes des événements Nian / Saint-Valentin : recherche web sans résultat Firefall (quota WebFetch épuisé jusqu'au 5 oct.) → fenêtres par défaut conservées.
- [x] Ancienne entrée remplacée par les travaux Round 9/10 ci-dessus : bounties de groupe, événements saisonniers et featured ARES job. Vérification en jeu toujours couverte par P0-1.
- [x] ~~ARES Jobs bloqué~~ : piste exe — « Arc Job List unpack failed » référencé à 0xd28565, « Arc Job Providers unpack failed » à 0xd28e92 (lecture Aero native, appel virtuel [eax+0xac] id 0xe2). Aucune source web (wikis Fandom 402, repos Melding Wars sans ce format).

## Bloqué par données externes
- [x] ~~Prix retail~~ → fait sans la capture (round 6) : frames 100 RB / 10 Pilot Tokens (constante du client), extensions 5/10/15/25 RB, respec 1 RB, change 100 CY = 1 Credit, 1000/jour. Seul reste reconstruit : prix des objets SIN chat (10 Credits).
  Preuve : `research/testing/RELEASE_GATE_TRANSACTION_AUDIT_20260928.md`, `GARAGE_TRANSACTIONS_20260928.md`.

## Valeurs de reconstruction (à confirmer si une source apparaît)
- [x] Réparation : formule exacte du client (`(1.8×CU×0.053+100)×dommage`, cvars SDB), round 6.
- [x] LGV : script retail SDB (défense Data-Worm 4000 PV / courier Courier Cycle). Restent reconstruits : 180 s d'extraction, vagues 3→6, 50/50, limite courier, récompenses.
- [x] Exchange RB sans frais : confirmé par le client (total = rb × ppu, bornes 100..500).
- [x] World events : 150 s, 4 simultanés max, zones distinctes (décision propriétaire, round 7).

## Serveur — corrigeable
- [x] Multi-shard : `AdminCommandBridge` exécute sur `player.AssignedShard` (round 5).
- [x] Multi-shard : départ d'un shard → deployables/tiny objects retirés avec le personnage (existant), **véhicules possédés retirés**, participation aux encounters retirée, thumper solo abandonné (échec) s'il ne reste aucun défenseur (round 5, `ShardDepartureCleanupTests`). Comportement retail : on ne garde pas ses calldowns en changeant de zone.
- [x] Multi-shard : warfront (incursions indexées par avant-postes de la zone), loot (sans état), vendeurs (cache de catalogue statique) → par shard **par conception**, rien à partager.
- [x] ARES Jobs : `StartArc` valide maintenant l'accès au terminal, la distance, le tableau, la zone, l'offre du jour et l'unicité de la mission active ; annuler/échouer/quitter le shard arrête l'encounter sans crédit de victoire ; payload numérique hors plage rejeté. Tests ciblés 8/8 ; voir `research/testing/ARES_JOB_AUTHORITY_20260930.md`. Parité client physique encore ouverte sous P0-1.
- [x] BUG-0075 : déjà résolu par BUG-0077 (table open-beta autoritaire, décision utilisateur) ; statut corrigé dans `research/BUG_DATABASE.md`.

## Client — corrigeable via patch
- [x] Retries http://0/1/2 : cause documentée LOG-ISSUE-0005 (login_alerts). Le contrôleur renvoyait un `HttpResponseMessage` (sérialisé en JSON-objet par ASP.NET Core) → maintenant tableau JSON conforme à `AccountLogin.lua` (round 5). Pages InGame `login_alerts`/`panelmanager` → vrai HTML (`ContentResult`). Hypothèse VTRemotePath abandonnée.
- [x] Widget `LoadoutToggle` : commenté dans le XML retail, Lua protégé par `if LOADOUT_TOGGLE` → warning d'origine, sans effet.
- [x] Texture `PerkBucketNotLockedIn` : référencée par le XML retail (`bucket-notLockedIn.png`), widget `visible:false` → warning d'origine, sans effet.

## Recherche prix (piste)
- Steam 2014-07-20 (ère 1.0, niveau 40) : 10 Pilot Tokens par frame au max ; code ATI « 20 pilot tokens (2 frames avancées) » ; licences au marché joueurs 3k–6k Credits. **Pas applicable à prod-1962** (pilot_tokens_gain = 0 dans le SDB). Reste bloqué sur la capture SAZ 2015.

## Fait (rounds 1–5, 2026-09-28)
- [x] Validation cadence/chargeur armes · progression par frame · scheduler world events · re-run boss d'instance.
- [x] Shard-per-zone + migration joueur + instances par squad.
- [x] Slots Accord : unlock par niveau uniquement (certs 754–764 xp_value 0).
- [x] Transactions perks / unlock_slot / repair via TransactionBridge · exchange Red Beans (escrow).
- [x] LGV = défense · persistance inventaire (merge) · wallet Red Beans · mail persistant.
- [x] CPU idle · verrou inter-process characters.json · HUD encounters · addons client.

## Audit release (round 6) — voir `research/testing/RELEASE_AUDIT_20260928.md`
- [ ] **P0-1** Session de test en jeu (double log) : acheter une frame (RB puis tokens), acheter une extension d'inventaire, un respec, convertir de la Crystite, réparer un objet (coût affiché = débité), faire un Crashed LGV des deux variantes, poster dans le Squad Builder, changer de zone.
- [x] **P0-2** Patch installé : contrôle SHA-256 du 30 septembre, 32/32 fichiers jeu et 4/4 fichiers addons identiques aux sources `client_patch`. Seuls `CraftPin.lua` et `MPU.lua` étaient décalés (ligne `require "string"`) ; déployés avec backup delta. Le client n'a pas été lancé : comportement UI toujours à vérifier sous P0-1. Voir `research/testing/CLIENT_PATCH_PARITY_20260930.md`.
- [~] **P0-3** Comptes : signature HMAC-SHA1 durcie (champs ver/nonce/host/path/body/cid obligatoires et liés à la requête), configuration absente/invalide en échec fermé, personnages non attribués refusés sans revendication atomique, filtres d'ownership enregistrés sur ClientApi/Store/Market/InGameApi. `ServerData/accounts.json` reste explicitement `open` tant que le flux client réel ne peut pas être observé.
- [x] **P1-1** Commandes admin du chat et pont local protégés (`AdminCommandsForEveryone=false`, `EnableLocalAdminCommandBridge=false` par défaut). Renseigner les noms admin voulus et activer explicitement le pont seulement pour un environnement local.
- [x] **P1-2** Sources RB/tokens (round 7, décision propriétaire) : RB thumper 1 %, tornade 10 %, boss 20 %, ennemi 0,001 %, +1 récompense quotidienne ; Pilot Tokens : 1 par frame niveau 45, boss 1 %, tornade 0,5 %, LGV/crashed thumper 0,25 % (+ mission 479, streak jour 7). `Systems/Economy/EconomyRewards.cs`.
- [x] World events doublés (150 s, 2 par tick) et répartis dans plusieurs zones (max 4 à la fois, ≥ 300 m d'écart, ancrés sur joueurs et avant-postes).
- [x] **(Round 22f : vérifié en jeu — le client coupe la boucle de données après 11139, voir VALIDATION_REGISTRY.md)** **P1-3** Vérifier que le dialogue courier 11139 ne boucle pas.
- [ ] **P1-4** Test de charge à plusieurs clients réels.
- [~] P2 : compteurs LGV, consommation des respecs et capacité d'inventaire implémentés au Round 8 ; `RequireItemDurability` contrôle maintenant les trois chaînes médicales actives (slot 123, durabilité > 0). `ImpactMarkInteractives` reste volontairement non câblé : quatre définitions SDB sans chaîne active ni sémantique confirmée. Validation client reste sous P0-1.

## Round 6
- [x] Recherche : `research/testing/ROUND6_RESEARCH_20260928.md` (formule de réparation du client, script SDB du Crashed LGV, prix frames 100 RB / 10 Pilot Tokens, change 100 CY = 1 Credit limite 1000/jour, extensions d'inventaire 5/10/15/25 RB, respec 1 RB).
- [x] Implémentation : réparation exacte, achats frames/trade, change Crystite, LGV défense+courier, Squad Builder, protection admin.

## Round 7
- [x] Red Beans / Pilot Tokens en jeu, world events doublés et répartis, comptes. Détails : `research/testing/ROUND7_ACCOUNTS_ECONOMY_20260928.md`.
- [x] **(Décision propriétaire 2026-10-14 : oui, 100 RB / 10 000 Crystite conservés)** Décider : les nouveaux personnages démarrent avec **100 Red Beans** et 10 000 Crystite (valeur existante de `CharactersRepository.CreateCharacter`) — 100 RB = une frame avancée gratuite.
- [x] Ancienne liste P2 : consommation des respecs, capacité d'inventaire et compteurs LGV implémentés au Round 8. Validation en jeu reste sous P0-1.

## Journal
- 2026-10-03 : audit indépendant (revue de code) et correctifs P0/P1 — socket IDs, liaison d'endpoint et plafonds UDP, élévation admin par nom, Crystite infinie, relais de chat, speed hack, bannissement/kick, limitation de débit, proxy, Swagger/journaux, nonces, patch client (auto-login retiré, `-ServerHost`), Seq. Non compilé faute de SDK dans la session ; détails et reste à faire en tête de fichier. Aucun commit. Backups delta `D:\DevBackups\PIN\PIN_2026-10-03_*.zip`.
- 2026-09-30 : audit release poursuivi : pont admin local désactivé par défaut ; authentification fail-closed et liaison d'ownership étendues aux hôtes Store/Market/InGameApi ; contrôle de durabilité ajouté aux trois chaînes médicales actives ; pont nanoprinter refuse désormais toute sélection arbitraire en multi-client ; arc Flight Recorder 1226 corrigé vers zone 1030/FOB Sagan d'après les notes 1.6.1946. Tests ciblés comptes 7/7, durabilité 1/1, résolution nanoprinter 1/1 ; suite complète **1070/1070** ; builds Store, Market et InGameApi 0 erreur ; smoke Release UDP 25001 avec 0 WRN/ERR/FTL. Backups delta : `D:\DevBackups\PIN\PIN_2026-09-30_13-30-59.zip` (configuration pont admin et tests), `D:\DevBackups\PIN\PIN_2026-09-30_13-31-17.zip` (durabilité), `D:\DevBackups\PIN\PIN_2026-09-30_13-34-17.zip` (pont nanoprinter et test), `D:\DevBackups\PIN\PIN_2026-09-30_13-48-21.zip` (comptes), `D:\DevBackups\PIN\PIN_2026-09-30_13-48-47.zip` (filtres Store/Market), `D:\DevBackups\PIN\PIN_2026-09-30_13-49-45.zip` (filtre InGameApi), `D:\DevBackups\PIN\PIN_2026-09-30_13-51-31.zip` (arc_jobs, suivi ARES, RELEASE_TODO.md), `D:\DevBackups\PIN\PIN_2026-09-30_14-02-11.zip` (sorties GameServer Release), `D:\DevBackups\PIN\PIN_2026-09-30_14-03-28.zip` (suivi release et hardening). Le client reste interdit de lancement ; le mode comptes reste `open` jusqu'à observation du flux réel.
- 2026-09-30 : recherche publique approfondie et correction M17 : les notes officielles 1.6.1942 confirment le cas Aliyan/Tarantus et le besoin de scaling Nian ; les notes 1.6.1946 confirment les corrections Flight Recorder/Modern Medicine ; 1.7 confirme le terminal S.O.S. et les correctifs ARES. Le scénario serveur M17 utilise désormais 2286+2287 et attend les deux décès ; tests ciblés Titan/Story 41/41 ; suite complète **1071/1071** ; build Release 0 erreur/0 avertissement ; smoke headless UDP 25001, zones 448/1030/162, spawners 120/58/48, 0 WRN/ERR/FTL. Backups delta : `D:\DevBackups\PIN\PIN_2026-09-30_14-18-13.zip` (TitanBossEncounter.cs), `D:\DevBackups\PIN\PIN_2026-09-30_14-23-27.zip` (RELEASE_TODO.md), `D:\DevBackups\PIN\PIN_2026-09-30_14-31-54.zip` (RELEASE_HARDENING_20260930.md). Le client reste interdit de lancement.
- 2026-09-29 : préflight release lecture seule ajouté (`Tools/release-preflight.ps1`) : contrôle mode comptes, accès admin, état Git et fraîcheur du dernier log serveur. Premier run : comptes `open`, admin pour tous, dernier log 27 sept. L'inventaire Git rencontre des chemins Windows trop longs dans `research/` ; le préflight signale cet inventaire incomplet au lieu d'afficher un faux décompte exhaustif. Ce contrôle ne remplace ni installation du patch, ni test client/double log. Backups delta : `D:\DevBackups\PIN\PIN_2026-09-29_23-24-36.zip` (`RELEASE_TODO.md`) et `D:\DevBackups\PIN\PIN_2026-09-29_23-25-12.zip` (`Tools/release-preflight.ps1`, `RELEASE_TODO.md`).
- 2026-09-29 : audit des items ouverts et de la recherche publique : le blocage ARES « protocole absent » était périmé depuis Round 10, remplacé par les lacunes encore prouvées (scripts retail et association tableau→arcs). `RequireItemDurability` et `ImpactMarkInteractives` identifiés comme pistes distinctes ; aucun flux client déclaré validé. Voir `research/testing/OPEN_RELEASE_ITEMS_AUDIT_20260929.md`. Backup delta : `D:\DevBackups\PIN\PIN_2026-09-29_23-06-36.zip` (`RELEASE_TODO.md`).
- 2026-09-29 : audit du suivi : entrées historiques Round 7/8 dédoublonnées sans déclarer les essais client terminés. Recherche web ciblée Nian/Saint-Valentin/courier : aucun calendrier Firefall ni preuve de comportement du dialogue 11139 trouvé ; fenêtres saisonnières et P1-3 restent non confirmés. Backup delta : `D:\DevBackups\PIN\PIN_2026-09-29_23-02-59.zip` (`RELEASE_TODO.md`). Purge des archives >90 jours bloquée par l'approbation automatique ; aucune archive supprimée.
- 2026-09-28 : création du fichier (post round 4).
- 2026-09-28 round 7 : économie RB/tokens, world events x2 multi-zones, comptes (signature client).
- 2026-09-28 round 6 : recherche (formule réparation, script LGV, prix client), implémentation, audit release, correctif DI trouvé au smoke (routes d'échange en 500).
- 2026-09-28 round 5 : admin bridge multi-shard, nettoyage au départ de shard, contrat login_alerts/pages InGame, BUG-0075 clos, warnings client triés. Tests ciblés 24/24, suite 974/974, smoke OK.
# Validation complémentaire — 2026-10-04, installation addons

- Correction de la réinstallation CraftPin/MPU : copie des fichiers par chemin relatif, sans dossiers imbriqués. Doublons locaux identiques supprimés après sauvegarde ; deux ZIP du patch synchronisés.
- Test de réinstallation RED/GREEN ; session native MCP : 8 PASS, 0 SKIP. Logs client/serveur conservés.
- Cache elitelevels encore défectueux : paramètres natifs à zéro et battleframe absent. Vérification de réception/layout prod-1962 requise ; aucune correction protocole spéculative.
- Détails : `research/testing/ADDON_INSTALL_ELITE_CACHE_20261004.md`.
# Validation complémentaire — 2026-10-04, cache Elite et reconnexion

- Cache Elite restauré à la readiness native : paramètres, rang et XP lisibles et corrélés au serveur dans la même session.
- MCP attend désormais le nouvel agent après redémarrage client. Validation native : 9 PASS avant reconnexion et 9 PASS après, 0 SKIP.
- Suite C# complète : 1161 PASS, 0 FAIL, 0 SKIP ; progression : 31 PASS ; TestDrive : 69 PASS ; 5 tests dédiés de détection/readiness PASS.
- Nonzero Elite, sélection des récompenses, respec et persistance par autre frame restent à vérifier. Voir `research/testing/ELITE_READY_CACHE_20261004.md`.
# Validation complémentaire — 2026-10-04, cartes et sélection Elite

- Cartes stat issues des vrais IDs/bonus/localisations SDB ; cache natif rafraîchi après sélection et respec.
- Fixture isolée client/serveur : rang2, XP1234 ; sélection ID117, points2→1, bonus natif Ability Damage0,3 ; respec points1→2. Neuf scénarios MCP PASS.
- Inspect MCP corrigé (chemin de propriété). Tests progression32 PASS ; TestDrive75 PASS.
- Suite C# finale : 1157 PASS, 5 échecs de persistance/session ; les cinq passent ensemble en processus isolé. Anomalie de suite encore ouverte, résultat global non vert.
- Reroll, coût du respec, application des bonus gameplay, migration des anciens IDs et pools rares restent ouverts. Notes historiques non vérifiées annotées.
- Rapport : `research/testing/ELITE_STAT_CARDS_ROUNDTRIP_20261004.md`.

## Round 11 (2026-10-06) — QA client réel
- [x] Défis quotidiens : plus de paquets mission (erreur client « Could not find objectives »), plus d'auto-validation du minuteur defend (435).
- [x] RequireJumpedCommand : vérifie l'état aérien (suite C# verte).
- [x] PhysicsEngine : monstres SDB sans données chassis (89 PNJ) ne lèvent plus de NullReference.
- [x] Tornade d'Amalgame jouable : entonnoir 552 + Fragments 553/559/560/561, cristaux → boss → succès.
- [x] `worldevent end` nettoie réellement (OnFailure, ambushes, invocations).
- [x] **(Round 22f : reproduit pendant `exhaustive.all_machines` — AV dans `Tree.Refine2`/BroadPhase. Correctif : toutes les entrées publiques de PhysicsEngine prennent `SimulationGate` (les handlers de paquets de plusieurs clients tournent en parallèle), garde NaN sur les poses, pas de corps orphelin si création double. 401/401 tests ; balayage `exhaustive.all_machines` de vérification PASS 267/267 sans exception)** AccessViolation GameServer vu une fois (run 05:52), non reproduit — surveiller.
- [x] **(Round 22e : garde ajoutée dans `client_patch/.../PaperdollSlotting.lua`)** Erreur Lua retail OnInventoryEntryChanged (PaperdollSlotting) en stress-test — bruit client.
- [ ] Preflight : Account mode=open / ClaimUnownedCharacters laissés tels quels (choix utilisateur).

## Round 12 (2026-10-06)
- [x] Régénération de santé hors combat (attribut 7, 5 s après le dernier combat).
- [x] Textures virtuelles servies par WebAsset (fin des requêtes http://0/1/2).
- [x] Entrées réelles clavier/souris via MCP `game_input` + capture `game_capture`.
- [x] New You : accessoires à 0 ignorés.
- [ ] Multijoueur réel : second compte + sélection de personnage dans le harness.
- [ ] Dégâts de chute : aucune donnée SDB pour les joueurs (non implémenté volontairement).

- [x] **Round 22j** : roster d'escouade (niveau/frame/genre/élite) alimenté via PlayerStateDetails (ChatService) ; endurance 60 min validée.
- [~] **Round 22k** : Charge (Dreadnaught, slot 1) bloquait la caméra → les effets Hidden (ex. 15456, MaxTurnRate/TurnSpeed ×0) ne sont plus répliqués au client (retail : 0/125 effets répliqués Hidden). Côté serveur vérifié (turn rate restauré à 500 ms, 15456 absent des slots) ; insuffisant seul (caméra toujours bloquée en jeu). Cause réelle : OrientationLock 1635109 jamais annulé → ForcedMovementCancelled{1635109} désormais envoyé à la fin de 15253 (comme la capture retail : 1593259 puis 1635109). Vérifié sur le fil ; à confirmer en jeu.
- [x] **Round 22k (validé en jeu 15/10)** : Charge ne bloque plus la caméra. Causes : OrientationLock 1635109 jamais annulé (ForcedMovementCancelled ajouté) et effets d'activation horodatés à l'heure serveur au lieu de l'ActivatedTime client (le client ne reconnaissait pas 15253 → caméra Charge/CustomPlayerCamera restée active). Temps des effets/stats/flags/annulations désormais sur l'horloge client (capture retail). Aussi : MaxTurnRate de base 0, effets Hidden non répliqués, ConfirmedPoseUpdate en Velocity seule (comme retail).
- [x] **Round 22k (suite)** : re-balayages après correctif Charge — capacités, déployables, 3109 PNJ, thumpers, 267 machines : PASS. Les confirmations de mouvement « vitesse seule » ont été annulées (cassaient les téléportations serveur : 90/267 machines KO) ; ConfirmedPoseUpdate revient à PosRotState. À reconfirmer en jeu : Charge (caméra).
- [x] **Round 22l** : missions 836 (Taken) et 838 (Consequence) jouables de bout en bout (contenu dirigé APPROXIMATIF, voir APPROXIMATION_REGISTER) : parcours complet vérifié en jeu (838 : 22 étapes, Ogrix 2272, récompenses ; 836 : 14 étapes, Executioner 2332, mission terminée). Conflits de boss 836/838 tranchés par le nom écrit dans la ligne d'objectif.
- [x] **Round 24b** : parcours automatique des 21 donjons d'histoire (r24_dungeons3) : 16 terminés sans blocage ; corrigés : victoire de boss anticipée (836 bloqué), ancre "Find the Lift" hors carte, harnais 506/502 ; audit des points de spawn des 36 zones (scénario `spawn.audit`) : 1051 dans le ciel, patrouilles 1181/864 sur le spawn — corrigés (BUG-0131). 497 "Advanced Battleframe" = achat d'une frame (non automatisé).
- [x] **Round 24c** : transfert de zone → les entités de l'ancienne zone sont retirées du client (BUG-0132). Erreurs client « outside Broadphase » : 192 par transition quelle que soit la zone = corps locaux du client, sans impact (non corrigeable côté serveur). Harnais donjon : sauts de ≤ 60 m vers le boss + soin (Colossus 864 frappe ~6800).
- [x] **Round 24c** : boucle de keyframes Equipment/Combat vers le propriétaire (toutes les ~7 s) supprimée (BUG-0133). Battleframe « dédoublé » : FERMÉ, pas un bug (silhouette du Mammoth vue de dos, vérifié en jeu en changeant de frame).
- [x] **Round 24d** : boss d'Unearthed (M16) : 35 % des PV max par tir → réduit à ~9 % (BUG-0134, approximation, aucun chiffre retail trouvé). Parcours 491 terminé sans blocage.
- [x] **Round 24e (19/10)** : passe de release complète lancée (`runs/release_20261019_1446`) : build OK, tests .NET 1542/1543 (1 échec = fichier temporaire verrouillé par un autre processus, environnemental), pytest 101 OK / 112 erreurs d'environnement (dossier Temp pytest inaccessible), préflight OK ; scénarios live en cours.
- [x] **Spawn tables (19/10)** : 77 capacités inventoriées ; noms lus côté client ; 12 tables de plus reconstruites (20 au total) là où le texte décrit l’invocation (lairs Aranha/Toxic/Culex, Tortured Soul, Wyrm de Devils Tusk, Reapers, Argonautes, Icy Aranha, Kamikaze Ophanim, leurres Anzu). ~40 restent sans nom/description client → no-op. Vérifié serveur (41473/40862/39352 = 3 adds).
- [x] **Round 24g (19/10)** : mort d'un Aranha → épave de dropship géante (GibVisuals 206) : corrigé, gibs retail uniquement (BUG-0135), vérifié en jeu.
- [x] **Round 24h (19/10)** : passe de release `runs/release_20261019_2240` : build Release+Debug OK, **tests .NET 1543/1543**, **pytest 212 OK / 1 ignoré**, préflight OK (corrigés : dossier Temp pytest → `--basetemp _scratch\pytest_tmp` ; test de propriété qui échouait sur un fichier temporaire verrouillé ; scénarios `dungeon.walkthrough`/`spawn.audit` exclus de la passe par défaut). Scénarios live en cours.
