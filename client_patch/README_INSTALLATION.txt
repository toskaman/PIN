# PATCH CLIENT FIREFALL (prod-1962) — SERVEUR PIN

Ce dossier / archive contient le patch PIN à appliquer à une installation Firefall prod-1962 déjà présente sur le PC. **Il ne contient pas le jeu de base ni toutes ses données** : le testeur doit disposer d'un dossier client Firefall compatible avant l'installation du patch. Le patch configure ensuite le client pour joindre le serveur local ou distant **PIN (Pirate Intelligence Network)**.

---

## 🚀 INSTALLATION RAPIDE (1-CLIC)

### Option 1 : Installation Automatique (Recommandée)
1. Décompressez l'archive du patch et vérifiez qu'une installation Firefall compatible prod-1962 est déjà présente sur le PC.
2. Double-cliquez sur `Install-ClientPatch.bat` (ou faites un clic-droit sur `Install-ClientPatch.ps1` -> *Exécuter avec PowerShell*).
3. Le script :
   - Repère automatiquement votre répertoire Firefall (`E:\SteamLibrary\...`, `D:\...`, `C:\...`).
   - Effectue une sauvegarde de sécurité de vos fichiers d'origine dans `_backups\`.
   - Copie tous les fichiers de jeu patchés.
   - Installe les Addons requis (`CraftPin` et `MPU`) dans votre dossier `Documents\Firefall\Addons\`.
   - Nettoie le cache d'icônes corrompu.
4. Lancez vos serveurs PIN (via `ServerManager.bat` ou `ServerManager.ps1` dans le projet PIN).
5. Lancez le jeu via `LaunchClient.bat` situé à la racine de votre dossier Firefall !

---

### Option 2 : Installation Manuelle (Copier-Coller)
Si vous préférez installer manuellement sans exécuter de script :
1. Ouvrez le dossier `Firefall_Game_Files/`.
2. Copiez l'intégralité de son contenu et collez-le à la racine de votre installation Firefall Steam (ex : `E:\SteamLibrary\steamapps\common\Firefall`), en acceptant d'écraser/remplacer les fichiers existants.
3. Copiez le contenu du dossier `Addons/` (`CraftPin` et `MPU`) et collez-le dans :
   `%USERPROFILE%\Documents\Firefall\Addons\` (créez le dossier s'il n'existe pas).
4. Lancez le jeu via `LaunchClient.bat` !

---

## 📦 INVENTAIRE EXHAUSTIF DES FICHIERS FOURNIS

### 1. Racine du Jeu (`Firefall/`)
| Fichier | Rôle & Nécessité |
|---|---|
| `firefall.ini` | Redirige `OperatorHost`, `AssetStreamPath` et `VTRemotePath` vers les services PIN sur `localhost`; l'installation distante réécrit ces trois adresses. |
| `dxvk.conf` | Configuration DXVK pour la stabilité moderne DirectX 9 -> Vulkan sous Windows 10/11. |
| `steam_appid.txt` | Définit l'identifiant Steam AppID 227700 pour éviter toute erreur de lancement Steam. |
| `LaunchClient.bat` | Lanceur batch rapide exécutant `FirefallClient.exe --host 127.0.0.1` avec nettoyage préventif du cache d'icônes. |
| `LaunchClient.ps1` | Lanceur PowerShell avancé supportant des arguments personnalisés et l'adresse IP du serveur. |

### 2. Exécutables et Runtimes (`system\bin\`)
| Fichier | Rôle & Nécessité |
|---|---|
| `FirefallClient.exe` | **Binaire client patché (40 Mo)** : Contient les 5 correctifs critiques : bypass de l'initialisation SteamAPI, contournement de l'anti-cheat RedHanded, déblocage des adresses de redirection Matrix, et chaîne d'endpoint Operator. |
| `FirefallClient.exe.manifest` | Manifeste Windows 10/11 assurant la compatibilité OS, le support DPI (PerMonitorV2) et les chemins longs (LongPaths). |
| `autoexec.con` | Optimisations moteur : résolution vidéo, sensibilité souris corrigée (`aim.sensitivity_pow 10.0`), filtrage anisotrope 16x et suppression de la limite de FPS hors-focus. |
| `d3d9.dll` | **Proxy DirectX 9 personnalisé** : Gère le basculement dynamique entre DirectX 9 natif et Vulkan (DXVK), et applique le masque d'affinité CPU (P-Cores) pour les processeurs modernes Intel/AMD hybrides. |
| `d3d9_dxvk.dll` | Bibliothèque DXVK 32-bit (Vulkan) pour des performances et une fluidité optimales sans crash D3D9. |
| `dxvk.conf` | Copie de la configuration DXVK chargée directement par le binaire dans `system\bin\`. |
| `firefall.ini` | Configuration locale synchronisée pour le binaire client. |
| `renderer_backend.txt` | Définit le moteur de rendu actif (`vulkan` ou `native`). |
| `Patch-FirefallClientBinary.ps1` | Script autonome permettant de re-patcher le binaire original Steam bit-par-bit si souhaité. |

### 3. Interface Utilisateur & Correctifs Lua/XML (`system\gui\`)
Tous les correctifs d'interface nécessaires pour le fonctionnement avec le serveur PIN :
| Fichier | Correction apportée |
|---|---|
| `components\LoginUI\AccountLogin\AccountLogin.lua` | Gestion du flux d'authentification PIN et pré-remplissage des identifiants. |
| `components\LoginUI\ZoneSelection\ZoneSelection.lua` | Correction critique de la sélection de personnage : placement et centrage des plaques, affichage correct des personnages créés, correction de la création de slot et suppression du hack d'auto-enter direct. |
| `components\MainUI\Backend\UnlocksManager\UnlocksManager.lua` | Correction du catalogage des accessoires de tête et barbes (`head_accessory`). |
| `components\MainUI\Encounters\EncounterManager.lua` | Gestion dynamique des marqueurs de cartes et événements pings. |
| `components\MainUI\HUD\InfoPane\InfoPane.lua` | Rafraîchissement et rendu fiable du panneau d'information HUD. |
| `components\MainUI\HUD\MissionManager\MissionManager.lua` | Synchronisation de la piste SIN (`ShowSINTrail`) et de la progression des objectifs de quête. |
| `components\MainUI\Panels\Dashboard\Activities\Activities.lua` | Gestion des trackers d'activités sur le tableau de bord joueur. |
| `components\MainUI\Panels\EndOfMatch\EOMStats.lua` | Calcul et affichage des statistiques de fin de match. |
| `components\MainUI\Panels\Garage\Garage.lua` | Terminal de garage : identifiant du terminal reconnu, bouton Réparer actif. |
| `components\MainUI\Panels\Garage\PaperdollSlotting.lua` + `.xml` | Écran Character Overview : emplacements rafraîchis à l'ouverture ; aperçu 3D et Power Rating affichés dès la première ouverture, y compris avec un gros inventaire. |
| `components\MainUI\Panels\Garage\RepairShop.lua` | Calcul et regroupement d'articles pour les réparations d'équipement à l'atelier. |
| `components\MainUI\Panels\GroupLoot\GroupLoot.lua` | Correction du dimensionnement des icônes de butin de groupe. |
| `components\MainUI\Panels\Options\OptionSection.lua` | Initialisation robuste des valeurs d'options par défaut. |
| `components\MainUI\Panels\Options\Tabs\Gameplay.lua` | Paramètres et sensibilité de jeu. |
| `components\MainUI\Panels\Options\Tabs\Video.lua` | Intégration du sélecteur de moteur graphique (DirectX 9 / Vulkan) directement dans le menu Options Graphismes du jeu ! |
| `components\MainUI\Panels\RewardScreen\RewardScreen.lua` | Correction de la géométrie de l'en-tête de récompenses et titre par défaut. |
| `components\MainUI\Panels\RewardScreen\RewardScreen.xml` | Correction de la hauteur d'en-tête (`header-height:0;`) évitant le décalage de la fenêtre de récompense. |
| `components\MainUI\Panels\WorldMap\MapMarker_Handler.lua` | Gestion des animations d'impulsion (pings) sur la carte du monde. |
| `components\MainUI\Sinvironment\Hub\Sinvironment.lua` | Câblage direct du terminal de fabrication (Crafting) vers l'interface MPU. |

### 4. Addons Requis (`Documents\Firefall\Addons\`)
| Addon | Description |
|---|---|
| `CraftPin/` | Addon d'assistance pour les recettes et la fabrication PIN. |
| `MPU/` | **Molecular Printing Unit (Nanoprinter)** : Restauration complète de l'interface iconique d'artisanat et de raffinage de l'ère Firefall 2013-2014, intégrée aux terminaux en jeu. |

---

## 🌐 CONNEXION À UN SERVEUR DISTANT (LAN OU INTERNET)

Par défaut, le patch est configuré pour se connecter à un serveur local (`127.0.0.1`).  

**Méthode recommandée** : indiquez l'adresse du serveur à l'installation, elle est écrite dans les deux `firefall.ini` et dans les lanceurs :
```powershell
.\Install-ClientPatch.ps1 -ServerHost "adresse.du.serveur"
```

Méthode manuelle, pour rejoindre un serveur hébergé sur une autre machine :
1. Ouvrez `firefall.ini` (à la racine et dans `system\bin\`) et remplacez `localhost` par l'IP de votre serveur :
   ```ini
   [Config]
   OperatorHost = "http://IP_DE_VOTRE_SERVEUR:4400"
   
   [FilePaths]
   AssetStreamPath = "http://IP_DE_VOTRE_SERVEUR:4401/AssetStream/%ENVMNEMONIC%-%BUILDNUM%/"
   VTRemotePath = "http://IP_DE_VOTRE_SERVEUR:4401/vtex/%ENVMNEMONIC%-%BUILDNUM%/static.vtex"

   [AutoLogin]
   DevMatrixAddress = "IP_DE_VOTRE_SERVEUR:25000"

   [Development]
   MatrixOverride = "IP_DE_VOTRE_SERVEUR:25000"
   ```
2. Lancez le client en spécifiant l'adresse IP :
   - Via console/batch : `LaunchClient.bat IP_DE_VOTRE_SERVEUR`
   - Ou via PowerShell : `.\LaunchClient.ps1 -HostAddress "IP_DE_VOTRE_SERVEUR"`

---

## 🛠️ DÉPANNAGE & QUESTIONS FRÉQUENTES

- **L'écran de connexion indique que le serveur est indisponible** :
  Vérifiez que vos serveurs PIN (`WebHostManager`, `MatrixServer`, `GameServer`) sont bien démarrés avant de lancer le client.
- **Le jeu crash au chargement des icônes d'objets** :
  Le lanceur nettoie automatiquement le cache corrompu. Si besoin, supprimez manuellement le dossier `%LOCALAPPDATA%\Red 5 Studios\Firefall\cache\web-icons`.
- **Je souhaite repasser en DirectX 9 natif sans Vulkan** :
  Dans `system\bin\renderer_backend.txt`, écrivez `native` au lieu de `vulkan`, ou changez l'option directement dans les menus Graphismes du jeu !
