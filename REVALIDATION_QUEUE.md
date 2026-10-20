> **[OBSOLÈTE — audit du 20/10/2026]** Ce fichier date de septembre et ses statuts « CERTIFIED / VALIDATED / PASS » ont été contredits par les audits d'octobre. **Ne pas s'y fier.** État courant : `RELEASE_TODO.md` (section « Audit de cohérence du 20 octobre »), `VALIDATION_REGISTRY.md`, `research/BUG_DATABASE.md`, `research/APPROXIMATION_REGISTER.md`.

# FIREFALL PROD-1962 — REVALIDATION QUEUE

**Foundational Invalidation Law**: Any foundational change invalidates dependent certifications across all tiers.
- Inventory change -> Item use -> Vendors -> Rewards -> Lockboxes -> Tinkering -> Crafting
- Mission framework change -> NPE -> Campaign -> ARES Jobs -> Achievements
- Movement/nav change -> Mobs -> Guards -> Gliders -> Vehicles -> Revive
- Map-state change -> Missions -> SIN -> Travel -> Group markers -> Encounters

---

## Dependency Invalidation Cascade Register

| Invalidation ID | Primary Subsystem Changed | Invalidation Cascade Trigger | Dependent Subsystems Invalidated | Revalidation Action Required | Current Revalidation Status |
|---|---|---|---|---|:---:|
| **REV-DEP-01** | Inventory Core | Dynamic Bag Inventory clamping / Guid allocation | Vendors, Rewards, Lockboxes, Tinkering, 2013 Crafting | Full inventory transaction & item claim verification pass | `VALIDATED` (513/513 tests pass) |
| **REV-DEP-02** | Mission Framework | SDB `clientmissions` objective tracking | NPE Copacabana, Campaign 1-21, ARES Jobs, Achievements | Full mission progression & objective filter sweep | `VALIDATED` (MissionService tests pass) |
| **REV-DEP-03** | Movement / Physics | BepuPhysics2 terrain raycasting & anti-cheat clamping | Monster pathing, Glider flight, LGV/MGV physics, Revive | Multi-terrain navigation & vehicle collision test pass | `VALIDATED` (PhysicsSim & Vehicle tests pass) |
| **REV-DEP-04** | Map & Marker System | Marker slot pool recycling (64 slots) | Dynamic ARES icons, SIN reveal, Squad map visibility | Zone transfer & marker lifecycle regression test | `VALIDATED` (MissionAndMarker tests pass) |
| **REV-DEP-05** | Crafting Override | Classic 2013 5-Family Molecular Printer integration | SDB item progression, module stats, inventory storage | End-to-end craft, refine, research, and loadout test | `VALIDATED` (Classic crafting dossier & bridge pass) |
