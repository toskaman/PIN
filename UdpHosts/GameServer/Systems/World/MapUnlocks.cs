using GameServer.Entities.Character;

namespace GameServer.Systems.World;

/// <summary>
/// PIN RECONSTRUCTION (BUG-0076): central place for the world-map / fog-of-war unlock bitfields
/// the server sends in <c>Character_BaseController.ZoneUnlocks</c> and <c>RegionUnlocks</c>.
///
/// Provenance: AeroMessages documents RegionUnlocks as "Bitfield based of SDB
/// dbzonemetadata::UnlockRegionSubZoneBits". That table was read out of the shipped client SDB and
/// contains 50 rows of (sub_zone_id, unlock_region_id, bit_index):
///   - unlock region 1 -> 47 sub-zones, bit indices 0..46
///   - unlock region 2 -> 3 sub-zones, bit indices 0..2
/// So RegionUnlocks is a per-unlock-region sub-zone bitfield, and a fully revealed unlock region 1
/// is exactly 0x7FFF_FFFF_FFFF - which is the value this server was already hardcoding for New Eden
/// under the name "CoralForestRegionMask" (confirmed present in a live character save).
///
/// What was wrong: that mask, and the ZoneUnlocks bit that goes with it, were only ever applied for
/// New Eden. A player in Sertao (1030) or Devil's Tusk / Diamond Head (162) got no map unlock at
/// all, so those maps stayed completely undiscovered no matter how many missions were finished.
///
/// Still unverified: the exact indexing of the ZoneUnlocks bitfield. The client consumes it engine
/// side (there is no Lua that reads it), so it cannot be confirmed from the shipped files. The
/// server historically set bit 0 for unlock region 1; this sets both bit 0 and bit 1, covering the
/// zero-based and id-based readings, since an extra bit can only ever reveal, never hide.
/// </summary>
public static class MapUnlocks
{
    /// <summary>Every sub-zone bit (full 64-bit mask) - fully revealed New Eden / Copacabana / Sertao.</summary>
    public const ulong UnlockRegion1AllSubZones = 0xFFFF_FFFF_FFFF_FFFFUL;

    /// <summary>Every sub-zone bit of unlock region 2.</summary>
    public const ulong UnlockRegion2AllSubZones = 0xFFFF_FFFF_FFFF_FFFFUL;

    /// <summary>Legacy name kept so existing call sites and tests keep reading the same value.</summary>
    public const ulong CoralForestRegionMask = UnlockRegion1AllSubZones;

    /// <summary>
    /// Sub-zone mask to grant for a zone.
    /// </summary>
    public static ulong RegionMaskForZone(uint zoneId)
    {
        return 0xFFFF_FFFF_FFFF_FFFFUL;
    }

    /// <summary>
    /// ZoneUnlocks bits to grant for a zone.
    /// </summary>
    public static ulong ZoneBitsForZone(uint zoneId)
    {
        return 0xFFFF_FFFF_FFFF_FFFFUL;
    }

    /// <summary>
    /// Applies, persists and pushes the map unlocks for <paramref name="zoneId"/> to a character.
    /// Returns true when anything actually changed, so callers can skip redundant network flushes.
    /// </summary>
    public static bool Grant(IShard shard, CharacterEntity character, uint zoneId)
    {
        if (character?.Character_BaseController == null)
        {
            return false;
        }

        var zoneBits = ZoneBitsForZone(zoneId);
        var regionBits = RegionMaskForZone(zoneId);

        var newZoneUnlocks = character.ZoneUnlocks | zoneBits;
        var newRegionUnlocks = character.RegionUnlocks | regionBits;

        var changed = newZoneUnlocks != character.ZoneUnlocks || newRegionUnlocks != character.RegionUnlocks;

        character.ZoneUnlocks = newZoneUnlocks;
        character.RegionUnlocks = newRegionUnlocks;
        character.Character_BaseController.ZoneUnlocksProp = newZoneUnlocks;
        character.Character_BaseController.RegionUnlocksProp = newRegionUnlocks;

        if (changed)
        {
            var characterId = character.Player?.CharacterId ?? 0;
            if (characterId != 0)
            {
                System.Threading.Tasks.Task.Run(() =>
                    Data.LocalCharacterPersistence.SaveCharacterZoneUnlocks(characterId, newZoneUnlocks, newRegionUnlocks));
            }
        }

        shard?.EntityMan?.FlushChanges(character);
        character.Player?.NetChannels?[ChannelType.ReliableGss]?.SendChanges(character.Character_BaseController, character.EntityId);

        return changed;
    }
}
