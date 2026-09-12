# Architecture Technique du Serveur Firefall

## 1. Vue d'Ensemble
Le système de serveurs Firefall est conçu selon un modèle distribué séparant l'API Web HTTP/HTTPS, la négociation de connexion UDP (MatrixServer), et les instances de simulation de monde de jeu (GameServer).

```
                      [ Firefall Client ]
                               |
       +-----------------------+-----------------------+
       | HTTPS (4400-4411)     | UDP (25000)           | UDP (25001)
       v                       v                       v
[ WebHostManager ]      [ MatrixServer ]        [ GameServer ]
 (ClientApi, Operator,   (Handshake POKE/HEHE,   (Shard Engine,
  InGame, Chat, Store)    KISS/HUGG redirect)     Entities, Physics,
       |                       |                  Aptitude, Combat)
       +-----------+-----------+                       |
                   |                                   |
                   v                                   v
             [ Base de Données ] <------- gRPC / Service Interne
             (Comptes, Personnages,
              Inventaires, Armées)
```

## 2. Rôles des Composants

### 2.1 WebHosts (`WebHosts/`)
Exécutés au sein d'un hôte unifié (`WebHostManager`) ou séparément :
- **OperatorApi (4400/44300)** : Point d'entrée de configuration du client (`firefall.ini`). Fournit les versions d'environnement, les redirections d'hôtes et la configuration des serveurs.
- **ClientApi (4402/44302)** : API principale gérant l'authentification (`/api/v2/accounts/login`), la liste des personnages (`/api/v2/characters/list`), la création/suppression de personnages, l'émission du ticket Oracle (`/api/v1/oracle/ticket`) et les métadonnées d'armées/clans.
- **InGameApi (4403/44303)** : Données volumineuses en jeu, informations détaillées de châssis, ateliers de fabrication et profils.
- **WebAsset (4401/44301)** : Distribution des textures virtuelles (`.vtex`), flux d'assets audio et données statiques.
- **Chat (4407/44307)**, **Store (4406/44306)**, **Market (4410/44110)** : Services complémentaires d'échanges et de communication.

### 2.2 MatrixServer (`UdpHosts/MatrixServer/`)
- Écoute sur le port UDP 25000.
- Protocole binaire Big Endian à paquets 4-caractères :
  1. `POKE` (Client) : Demande d'allocation de socket, vérification de version de protocole.
  2. `HEHE` (Serveur) : Attribution d'un `SocketID` unique.
  3. `KISS` (Client) : Négociation de version de streaming GSS.
  4. `HUGG` (Serveur) : Envoi du port du GameServer (25001) et du numéro de séquence initial.
  5. `ABRT` : Fermeture ou interruption de connexion.

### 2.3 GameServer (`UdpHosts/GameServer/`)
- Cœur de la simulation de monde et de la réplication temps-réel.
- Structuré autour d'un `Shard` gérant une zone géographique :
  - **Thread réseau** : `ListenThread` (réception UDP), `ServerRunThread` (dépilement BufferBlock), `SendThread` (émission sortante).
  - **Canaux réseau** :
    - Canal 0 : `Control` (Acks, TimeSyncRequest/Response, CloseConnection).
    - Canal 1 : `Matrix` (EnterZone, WelcomeToTheMatrix, MatrixStatus).
    - Canal 2 : `Reliable GSS` (Messages fiables, vues d'entités, commandes, événements).
    - Canal 3 : `Unreliable GSS` (Flux de mouvement, mises à jour de pose, effets visuels).
  - **Gestionnaire d'entités (`EntityManager`)** : Gère le cycle de vie, la visibilité spatiale (scoping) et la réplication des vues (`ObserverView`, `BaseController`, etc.).
  - **Moteur physique (`PhysicsEngine`)** : Intègre `BepuPhysics2` pour charger les collisions statiques (`.gtzone`, mesh terrain, modèles HKX) et simuler les raycasts balistiques.
  - **Moteur d'Aptitudes (`Aptitude/AbilitySystem`)** : Interprète les graphes de compétences et effets de statut définis dans les tables SDB `apt::*`.
  - **Moteur d'IA (`AIEngine`)** : Boucle de décision des créatures à 4Hz, comportements tactiques et calculs de trajectoires de tirs.
  - **Système de Rencontres (`EncounterManager`)** : Gère les événements dynamiques, courses de LGV, extracteurs Thumper et vagues d'assaut.
