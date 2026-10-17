# PIN — Patchlog Round 23 (16–17 octobre 2026)

Branche `release/2026-10-14` — tests automatiques : **1542/1542** à chaque commit.

## Portes, glider et NPE (chaîne Copacabana / Mountain Base)
- **Portes "shutter" comme le jeu original** (reverse du protocole retail 2016) : effet local 11488 sur la porte (animation 5 s), effets joueur 11487/9385, verrouillage des contrôles puis passage forcé à travers la porte. Terminaux de porte reconnus via les données SDB.
- **Glider pad retail** : lancement ForcedMovement type 5 (vélocité verticale), HUD/permissions glider (3417/3418), suppression de l'auto-lancement serveur.
- **471** (anneaux jusqu'à la Mountain Base) jouable de bout en bout.
- **Tir, compétences et rechargement physiques** validés au clavier/souris.
- **Spawn tables** (ActivateSpawnTable) : 8 invocations reconstruites (Hisser, Brontodon, Hyènes, Skivers, Acolytes, Wyrm…), sans cascade, 1 invocation / 20 s.
- Missions **469, 470, 472, 473, 474, 475, 508, 633, 636** : étapes dirigées (Reach/Fight), défense de site avec vagues à niveau du joueur, explosifs Strifebringer, contrôles de porte, Executioner.
- **851** : le dropship ramène à Copacabana. **849** : récompense LGV (Cobra XLR) + clôture.
- Une action joueur ne fait plus avancer qu'une étape à la fois (fin des cascades de terminaux).

## Instances d'histoire (nouveau système)
- **Transport serveur vers les instances sans file d'attente** : compte à rebours 10 s puis entrée dans la zone ; ré-entrée automatique après une déconnexion en cours d'instance ; jamais pendant les étapes "Reach Level".
- **Proximité monde ouvert** ne saute plus les lignes d'entrée d'instance.
- **Entrées doubles** (747, 1010) complétées à l'arrivée.
- **Retour en Sertão** : plus de renvoi vers New Eden (arrivée à l'avant-poste et non sur le portail).
- Étapes dirigées **réarmées après reconnexion** en monde ouvert.

## Campagne Accord — désormais complétable de bout en bout
815 WARCOM · 867 réparation · 866 perks · 869 salvage/augmentation · 817 Bathsheba · 495 Crash Down · 743 Razorwind · 1025 boutique Red Bean · 751 No Exit · 837 Safehouse · 810 infiltration WARCOM · 850 module · 868 thumper · 747 Catch of the Day · 742 Off the Grid · 497 Prison Break · 861 Faulkner · 506 Icebreaker · 862 Agrievan · 491 Unearthed · 863 · 502 · 1010 · 507 Razor's Edge · 536 Saddle Up · 1045 Homecoming.
- Contenu d'instance manquant (scripts retail jamais publiés) **reconstruit** : timers, vagues de Chosen, boss de zone liés aux lignes finales. Tout est listé dans `research/APPROXIMATION_REGISTER.md`.
- PNJ sans placement (Hammer, Mullen, balise Devil's Tusk…) : l'étape de dialogue avance seule ; PNJ placés (Ratchet, Crank, Cato, Harrelson, Prince, Finch, LeRoy, Bruce, Oilspill, Dunai, Rasheed, Cortese, Song) : il suffit de les rejoindre.

## Garage, boutique, économie
- Réparation, verrouillage des perks (pont web et GSS), salvage, augmentation (tinkering), slot de module, achat de battleframe → déclenchent les objectifs correspondants.
- **Boutique Red Bean** : signale son ouverture au serveur ; vente du **Cherub Glider Pad** (5 RB, prix reconstruit).
- "Return To Copacabana" se valide dans le hub.

## Divers
- Suppression des messages de chat non retail ("Directive Completed", "Reached waypoint").
- Documentation à jour : `RELEASE_TODO.md`, `VALIDATION_REGISTRY.md`, `research/BUG_DATABASE.md` (BUG-0101 → BUG-0124), `research/APPROXIMATION_REGISTER.md`.

## Limites connues
- Contenu des instances approximé (pas de scripts retail). UI boutique/garage à confirmer manuellement (raccourci boutique non lié dans le client de test).
- Collisions serveur hors hubs, erreurs Broadphase client en transition 803/1114 : toujours ouverts.
