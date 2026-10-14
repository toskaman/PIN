# Spécification des Systèmes de Gameplay

## 1. Moteur d'Aptitudes (Aptitude Ability System)
Aptitude est le moteur central régissant toutes les compétences actives, passives, interactions et effets de statut dans Firefall.

### Architecture des Graphes Aptitude
- **SDB Tables** :
  - `apt::AbilityData` : Lie un identifiant d'aptitude à son premier nœud de commande (`chain_id`).
  - `apt::StatusEffectData` : Définit les chaînes exécutées à l'application (`apply_chain`), mise à jour (`update_chain`), suppression (`remove_chain`) et sur la durée (`duration_chain`).
  - `apt::BaseCommandDef` : Chaîne les commandes séquentiellement (`next`) et définit leur sous-type (`subtype`).
  - `apt::CommandType` : Registre des commandes (client, serveur, ou partagé).
- **Contexte d'Exécution (`Context`)** :
  - Porteur de pile de cibles (`Targets Stack`).
  - Registres numériques et d'état.
  - Initiateur, cible principale, temps shard.
- **Familles de Commandes** :
  - *Targeting* : `TargetSelf`, `TargetInitiator`, `TargetPBAE`, `TargetConeAE`, `TargetByHostility`, `TargetClear`.
  - *Logic* : `ConditionalBranch`, `LogicAndChain`, `LogicOrChain`, `WhileLoop`.
  - *Duration* : `TimeDuration`, `AirborneDuration`, `HasTargetsDuration`.
  - *Damage & Impact* : `InflictDamage`, `ModifyDamageByTarget`, `ImpactApplyEffect`, `ImpactRemoveEffect`.
  - *Cooldown & Resources* : `InflictCooldown`, `ReduceCooldowns`, `ConsumeAmmo`, `ConsumeEnergy`.

---

## 2. Simulation de Combat (`WeaponSim` & `CombatSim`)
- **Tir d'armes** :
  - Détection de type de munition (`SDBInterface.GetAmmo`).
  - Calcul de vélocité, dispersion et gravité.
  - Raycast dynamique dans `PhysicsEngine` (BepuPhysics2) avec calcul d'impact sur la géométrie de zone ou les capsules des entités.
- **Dégâts & Santé (`DamageSystem`)** :
  - Prise en compte prioritaire de la jauge de bouclier (`CurrentShields`), puis de la santé (`CurrentHealth`).
  - Envoi des feedbacks client : `TookHit` (à l'entité touchée et ses observateurs scopés) et `DealtHit` (au tireur avec flag de coup critique/tête).
  - Événements de mort lorsque PV <= 0 (`Killed` packet, déclenchement de ragdoll/gibset).

---

## 3. Intelligence Artificielle & Cerveaux des PNJ (`AIEngine`)
- **Boucle de Réflexion (Think Loop à 4 Hz / 250ms)** :
  - Gestion du leash (distance maximale du point d'attache).
  - Sélection de cible prioritaire basée sur la mémoire temporelle (5000ms), la faction et l'agressivité.
  - Système d'ordres (`AiOrder`) : `AttackEntityOrder`, `DefendPointOrder`, `MoveToOrder`, `FollowEntityOrder`.
- **Styles de Combat** :
  - Mêlée (distance d'engagement 2.5m).
  - À distance (hold range 18m).
  - Sniper (hold range 38m).
  - Artillerie : calcul de double arc balistique (arc tendu à 45° ou tir en cloche au-dessus des obstacles).
- **Comportements d'Espèces Spécifiques** :
  - *Aranhas* : Escalade de terrain et coques de Thumpers, dispersion de meute, saut prédateur (pounce leap).

---

## 4. Rencontres & Encounters (`EncounterManager`)
- **Extraction par Thumper** :
  - Balise de largage (`ResourceNodeBeaconCalldown`).
  - Atterrissage du Thumper, forage et accumulation de ressources.
  - Vagues d'assaut progressives d'aranhas et créatures locales (`Thumper.cs`).
  - Intégrité structurelle du Thumper : destruction en cas d'attaque prolongée, extraction réussie si défendu jusqu'à 100%.
- **Courses de LGV & Défis en Planneur (Glider Challenges)** :
  - Courses de LGV : terminaux de course (déployable 820), Terromoto Cobra, détection de ligne d'arrivée par proximité, temps bonus, médailles et soumission de scores.
  - Défis en Planneur (Glider Challenges, Missions 673–681) : bornes d'enregistrement (déployables 2525–2533), anneaux de passage et balise d'arrivée `AreaVisualData`, chronomètre HUD (`HudTimerView`), médailles Or/Argent/Bronze, récompenses en Crystite et Doublons Mustang.
