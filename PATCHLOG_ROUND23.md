# PIN — Patchlog Round 23 (16–17 October 2026)

Branch `release/2026-10-14` — automated tests: **1542/1542** on every commit.

## Doors, glider and NPE (Copacabana / Mountain Base chain)
- **"Shutter" doors like the original game** (reversed from the 2016 retail protocol): local effect 11488 on the door (5 s animation), player effects 11487/9385, controls locked, then a forced pass through the door. Door terminals recognised from the SDB data.
- **Retail glider pad**: ForcedMovement type 5 launch (vertical velocity), glider HUD/permissions (3417/3418), server-side auto-launch removed.
- **471** (rings up to the Mountain Base) playable end to end.
- **Physical fire, abilities and reload** validated with keyboard and mouse.
- **Spawn tables** (ActivateSpawnTable): 8 summons rebuilt (Hisser, Brontodon, Hyenas, Skivers, Acolytes, Wyrm…), no cascade, 1 summon per 20 s.
- Missions **469, 470, 472, 473, 474, 475, 508, 633, 636**: directed stages (Reach/Fight), site defence with waves at the player's level, Strifebringer explosives, door controls, Executioner.
- **851**: the dropship flies back to Copacabana. **849**: LGV reward (Cobra XLR) and closing rows.
- One player action now advances only one stage (no more terminal cascades).

## Story instances (new system)
- **Server transport into queue-less instances**: 10 s countdown, then zone entry; automatic re-entry after a disconnect inside an instance; never during "Reach Level" stages.
- **Open-world proximity** no longer skips instance entry rows.
- **Double entries** (747, 1010) completed on arrival.
- **Back to Sertão**: no more bounce to New Eden (arrival at the outpost, not at the gateway).
- Directed stages **re-armed after a reconnect** in the open world.

## Accord campaign — now completable end to end
815 WARCOM · 867 repair · 866 perks · 869 salvage/augmentation · 817 Bathsheba · 495 Crash Down · 743 Razorwind · 1025 Red Bean store · 751 No Exit · 837 Safehouse · 810 WARCOM infiltration · 850 module · 868 thumper · 747 Catch of the Day · 742 Off the Grid · 497 Prison Break · 861 Faulkner · 506 Icebreaker · 862 Agrievan · 491 Unearthed · 863 · 502 · 1010 · 507 Razor's Edge · 536 Saddle Up · 1045 Homecoming.
- Missing instance content (retail scripts never released) **rebuilt**: timers, Chosen waves, zone bosses tied to the final rows. Everything is listed in `research/APPROXIMATION_REGISTER.md`.
- NPCs without a placement (Hammer, Mullen, Devil's Tusk beacon…): the dialogue stage advances on its own; placed NPCs (Ratchet, Crank, Cato, Harrelson, Prince, Finch, LeRoy, Bruce, Oilspill, Dunai, Rasheed, Cortese, Song): just walk up to them.

## Garage, store, economy
- Repair, perk lock-in (web bridge and GSS), salvage, augmentation (tinkering), module slot and battleframe purchase now trigger the matching objectives.
- **Red Bean store**: tells the server when it opens; sells the **Cherub Glider Pad** (5 RB, reconstructed price).
- "Return To Copacabana" completes in the hub.

## Other
- Non-retail chat messages removed ("Directive Completed", "Reached waypoint").
- Documentation updated: `RELEASE_TODO.md`, `VALIDATION_REGISTRY.md`, `research/BUG_DATABASE.md` (BUG-0101 → BUG-0124), `research/APPROXIMATION_REGISTER.md`.

## Known limits
- Instance content is approximated (no retail scripts). Store/garage UI to confirm by hand (store shortcut not bound in the test client).
- Server collision outside the hubs, client Broadphase errors during the 803/1114 transition: still open.
