# Original User Request

## 2026-09-20T21:11:48Z

# Teamwork Project Prompt — Final

> Status: Launched
> Goal: Craft prompt → get user approval → delegate to teamwork_preview
> Requested team: Full multi-agent research & reverse-engineering team

Rechercher, télécharger et extraire l'installation complète ou les paquets d'assets de Firefall v0.8 (builds de transition ~1580 / 1725 à 1750, fin 2013 - début 2014) en s'appuyant sur les empreintes et hashes de l'investigation ChatGPT. Extraire la base statique clientdb.sd2 ainsi que les scripts d'interface natifs Lua/XML du Nanoprinter / MPU pour reconstituer l'interface visuelle et le catalogue authentique de la 0.8.

Working directory: `c:\Users\user\Desktop\PIN`
Integrity mode: development

Référence initiale de recherche :
- ChatGPT Share: https://chatgpt.com/share/6ab04b3e-0334-83eb-b141-18312658a021
- Empreintes clés identifiées :
  * Installateurs Red 5 signés 2013 (~17,830,040 - 17,830,424 octets) : SHA-1 `ce5a2c54fdb091ecd8d1ea13a87031c89d168780`, `d977638620a1a0bcf5be03eeccd1de6c167c6871`, SHA-256 `4aa91add9728464ea88ebc2b8f1163669ace7e1954d2d18389201c1f6f82da96` (fiche Uptodown juillet 2013).
  * Exécutables clients identifiés sur herdProtect : 0.7.1694 (`db26834647d3bccc3926fb1a706919fe02ff6c71`), 0.7.1724 (`ea3fce69a14a61188bc6dd45457d5c856e335700`), 0.7.1725 (`b0f766adee51f575089268119ba2cfb401eef5ee`).
  * Miroir vietnamien `download.com.vn/firefall-beta-55921` (16/10/2013, installateur 12.7 Mo).
  * Build cible Davelantor vidéo : `firefall public beta (beta) 1580r58507 - firefall pre-release beta` (bannière `Work In Progress. All nanoprints available for testing.`).
- Document de référence local : `research/CLASSIC_NANOPRINTER_UI_REFERENCE.md`.

## Requirements

### R1. Traçage exhaustif et localisation des sources 0.8
Explorer activement toutes les pistes archivistiques et miroirs historiques pour obtenir un installateur, binaire ou archive de la branche 0.8 (builds 1580 / 1725–1750) :
- Scraper et sonder les miroirs identifiés (Uptodown, download.com.vn, GameFront, GamersHell, Softonic, AusGamers).
- Interroger les snapshots Wayback Machine des CDN historiques de Red 5 (`dl.firefall.com`, `dl.firefallthegame.com`, `dl-production.firefallthegame.com`, `assets.firefallthegame.com`).
- Rechercher sur les index de torrents historiques (Wayback sur ThePirateBay, Kickass, Rutracker, NNM-Club) et moteurs chinois/russes (Baidu, Yandex) pour des dumps ou repacks de fin 2013 / début 2014.

### R2. Téléchargement et validation d'intégrité
Télécharger les archives ou installateurs localisés. Valider leur authenticité en inspectant les métadonnées PE (version de build, timestamp de compilation, signatures de certificat Red 5) et en comparant les sommes de contrôle. Sauvegarder les artefacts bruts dans `research/firefall/0.8/`.

### R3. Extraction de la base statique clientdb.sd2
Dépaqueter l'installation ou les archives de patchs trouvées. Extraire le fichier `system/db/clientdb.sd2` du build 0.8 et en tirer les tables complètes relatives à la fabrication :
- `dbitems::Blueprints`, `dbitems::Blueprint_Items`, `dbitems::Blueprint_Resources`.
- `dbfabrication::Recipe`, `dbfabrication::Ingredient`.
- Les chaînes localisées de `dblocalization::LocalizedText` pour résoudre tous les noms, descriptions et contraintes d'équipement de la 0.8.

### R4. Extraction et reconstitution de l'interface visuelle du Nanoprinter
Extraire depuis les assets du client (ou des manifests de patch) l'arborescence UI native de l'époque 0.8 :
- Dossiers `system/gui/`, `components/MainUI/Sinvironment/Hub/`, composants `MPU`, `FabTest` ou `Nanoprinter`.
- Extraire les scripts Lua originaux, les définitions XML de widgets/blueprints, et les textures associées.
- Intégrer les données et spécifications d'interface exactes dans `research/CLASSIC_NANOPRINTER_UI_REFERENCE.md` et dans le composant client `Documents\Firefall\Addons\MPU\` / `client/Addons/PIN_Nanoprinter/`.

## Acceptance Criteria

### Traçage et provenance
- [ ] Une cartographie complète des URLs, miroirs, magnets/torrents et hashes vérifiés pour la tranche 0.7.1725 à 0.8.1750 est consignée dans `research/firefall/0.8/SOURCES.md`.
- [ ] Tout fichier téléchargé est audité avec horodatage PE et hash SHA-256 documenté.

### Décompression et données
- [ ] Les fichiers extraits sont organisés sous `research/firefall/0.8/extracted/`.
- [ ] La base `clientdb.sd2` (ou son contenu extrait) de la version 0.8 est inspectable et les blueprints réels 0.8 sont identifiés.
- [ ] Les scripts Lua / XML natifs de l'interface du Nanoprinter (MPU) sont extraits et documentés.
- [ ] Le document `research/CLASSIC_NANOPRINTER_UI_REFERENCE.md` est mis à jour avec les découvertes exactes (layouts, variables, textures et scripts authentiques).
