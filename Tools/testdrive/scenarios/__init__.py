"""Built-in TestDrive scenarios. Each module registers its scenarios with ``@scenario`` when imported.

Tags used for selection:
  smoke        quick, read-only; safe on any session
  tandem       compares the client's view with the server's authoritative state
  fixture      changes character state through admin fixtures and restores it
  destructive  kills/respawns or otherwise disrupts the character (excluded unless selected)
  slow         reloads the UI or waits a long time (excluded unless selected)
  audit        reports server-side gaps observed on the wire
  exhaustive   every ability, item, vehicle, deployable, NPC, thumper and owned battleframe (hours; opt-in)
  release      gameplay systems end to end (frames, combat, abilities, missions, world events, titan, warfront)
"""
MODULES = (
    "handshake",
    "identity",
    "movement",
    "vitals",
    "chat",
    "progression",
    "protocol",
    "robustness",
    "release",
    "exhaustive",
    "dungeons",
    "dungeon_matrix",
    "dungeon_multi",
    "spawn_full",
    "spawns",
)

DEFAULT_EXCLUDED_TAGS = ("destructive", "slow", "exhaustive")
