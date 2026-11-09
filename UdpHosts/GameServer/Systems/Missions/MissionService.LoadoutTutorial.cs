using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using AeroMessages.GSS.Generic;
using GameServer.Data;
using GameServer.StaticDB;

namespace GameServer.Systems.Missions;

/// <summary>
/// Round 31 (mission 635 "Battleframe Loadout"): the retail NPE encounter path, read from the prod-1962 client.
/// <list type="number">
/// <item>The encounter sends <c>EncounterToUIMessage</c> header <c>TUTORIAL_EVENT</c>, JSON
/// <c>{"Event":"NPE_LOADOUT_TUTORIAL","ItemSDBID":id,"Slot":1}</c> (TutorialEventManager.lua OnUIEncounterMessage →
/// ON_NPE_LOADOUT_TUTORIAL_START → Loadout.lua / PaperdollSlotting.lua OnTutorialStart).</item>
/// <item>Opening the loadout tab sends <c>UIToEncounterMessage</c> "OpenedLoadout" (Loadout.lua ChangeMode): row 0.</item>
/// <item>Dropping the highlighted item in the slot sends "ItemEquipped" (PaperdollSlotting.lua ProgressEquipTutorial).
/// Row 1 is closed by the server's own record of the equip (SlotGear accepted, saved in the active loadout), never by
/// the UI message alone.</item>
/// <item>The client gives up after 30 s ("timeout") or when the item is already slotted ("TutorialSkipped"); the
/// encounter then starts the tutorial again later.</item>
/// </list>
/// APPROXIMATION: the retail encounter's choice of item is unknown; the highlighted item is the best primary weapon the
/// player owns of the same weapon family as the equipped one (an upgrade by item level). Nothing is granted.
/// </summary>
public partial class MissionService
{
    public const uint LoadoutTutorialMissionId = 635;

    /// <summary>Encounter id the client echoes back in its "OpenedLoadout"/"ItemEquipped" messages.</summary>
    public const ulong LoadoutTutorialEncounterId = 0x0635_0000_0000_0000UL;

    /// <summary>prod-1962 PaperdollSlotting.lua GEAR_SLOT_PRIMARY_WEAPON.</summary>
    public const int PrimaryWeaponUiSlot = 1;

    private const ulong LoadoutTutorialRetryMs = 60_000;

    private sealed class LoadoutTutorialState
    {
        public object Connection = null!;
        public ulong SentAt;
        public uint ItemSdbId;
        public byte BaselineLevel;
        public uint BaselineSdbId;
    }

    private readonly ConcurrentDictionary<ulong, LoadoutTutorialState> _loadoutTutorials = new();

    /// <summary>Tutorial start messages sent since the service started (diagnostics/tests).</summary>
    internal int LoadoutTutorialStarts { get; private set; }

    /// <summary>Called every second per player: starts (or restarts) the client tutorial while 635 waits on it.</summary>
    private void EvaluateLoadoutTutorial(INetworkPlayer player, System.Collections.Generic.IDictionary<uint, PlayerMissionState> missions, ulong now)
    {
        if (!missions.TryGetValue(LoadoutTutorialMissionId, out var state) || state.Status != 2 || state.CurrentStageOrder > 1)
        {
            _loadoutTutorials.TryRemove(player.PlayerId, out _);
            return;
        }

        if (_loadoutTutorials.TryGetValue(player.PlayerId, out var sent) && ReferenceEquals(sent.Connection, player) &&
            (sent.SentAt == 0 || now - sent.SentAt < LoadoutTutorialRetryMs))
        {
            return;
        }

        var primarySdb = player.CharacterEntity?.CurrentLoadout?.SlottedItems.GetValueOrDefault(LoadoutSlotType.Primary) ?? 0;
        var baseline = SDBInterface.GetRootItem(primarySdb);
        var item = PickPrimaryUpgrade(player, primarySdb);
        var json = item != 0
            ? $"{{\"Event\":\"NPE_LOADOUT_TUTORIAL\",\"ItemSDBID\":{item},\"Slot\":{PrimaryWeaponUiSlot}}}"
            : "{\"Event\":\"NPE_LOADOUT_TUTORIAL\"}";
        if (!SendEncounterToUi(player, LoadoutTutorialEncounterId, "TUTORIAL_EVENT", json))
        {
            return;
        }

        _loadoutTutorials[player.PlayerId] = new LoadoutTutorialState
        {
            Connection = player,
            SentAt = now == 0 ? 1 : now,
            ItemSdbId = item,
            BaselineLevel = baseline?.Level ?? 0,
            BaselineSdbId = primarySdb,
        };
        LoadoutTutorialStarts++;
        Logger.Information("Mission 635: loadout tutorial started for player 0x{PlayerId:X16} (item {Item}, stage {Stage})", player.PlayerId, item, state.CurrentStageOrder);
    }

    /// <summary>
    /// The best primary weapon the player owns that would be an upgrade: same weapon family (item subtype) as the
    /// equipped primary, usable at the player's level, higher item level. 0 when there is none.
    /// </summary>
    internal static uint PickPrimaryUpgrade(INetworkPlayer player, uint equippedSdbId)
    {
        var inventory = player?.Inventory;
        var level = player?.CharacterEntity?.CurrentLevel ?? 0;
        var equipped = SDBInterface.GetRootItem(equippedSdbId);
        if (inventory == null || equipped == null)
        {
            return 0;
        }

        return inventory.Items.Values
            .Select(i => SDBInterface.GetRootItem(i.SdbId))
            .Where(r => r != null && r.SdbId != equippedSdbId && r.ItemSubtype == equipped.ItemSubtype && r.Level > equipped.Level &&
                        r.RequiredLevel <= level && CharacterInventory.SlotAccepts(LoadoutSlotType.Primary, r.SdbId))
            .OrderByDescending(r => r.Level).ThenByDescending(r => r.Quality)
            .Select(r => r.SdbId)
            .FirstOrDefault();
    }

    /// <summary>UIToEncounterMessage from the client for the loadout tutorial. Returns true when it was one.</summary>
    public bool HandleLoadoutTutorialMessage(INetworkPlayer player, string key1, string key2, string json)
    {
        var all = $"{key1} {key2} {json}";
        if (player == null || !_playerMissions.TryGetValue(player.PlayerId, out var missions) ||
            !missions.TryGetValue(LoadoutTutorialMissionId, out var state) || state.Status != 2)
        {
            return false;
        }

        if (all.Contains("OpenedLoadout", StringComparison.OrdinalIgnoreCase))
        {
            if (!_loadoutTutorials.ContainsKey(player.PlayerId))
            {
                return true; // no tutorial was started by this server: not a receipt we asked for
            }

            var row = state.Objectives.Values.FirstOrDefault(o => o.Order == 0 && o.Status == 1 && state.CurrentStageOrder == 0);
            if (row != null)
            {
                Logger.Information("Mission 635: player 0x{PlayerId:X16} opened the loadout (tutorial receipt)", player.PlayerId);
                AdvanceObjective(player, LoadoutTutorialMissionId, row.ObjectiveIdx);
            }

            return true;
        }

        if (all.Contains("timeout", StringComparison.OrdinalIgnoreCase) || all.Contains("TutorialSkipped", StringComparison.OrdinalIgnoreCase))
        {
            return true; // the client dropped the tutorial; EvaluateLoadoutTutorial starts it again after the retry delay
        }

        return all.Contains("ItemEquipped", StringComparison.OrdinalIgnoreCase); // row 1 waits for the server-side equip
    }

    /// <summary>Row 1 "Slot Weapon Upgrade": a primary weapon upgrade really equipped in the active loadout.</summary>
    private void EvaluateLoadoutTutorialEquip(INetworkPlayer player, int loadoutId, LoadoutSlotType slot, ulong itemGuid)
    {
        if (slot != LoadoutSlotType.Primary || itemGuid == 0 || player?.Inventory == null ||
            !_playerMissions.TryGetValue(player.PlayerId, out var missions) ||
            !missions.TryGetValue(LoadoutTutorialMissionId, out var state) || state.Status != 2 || state.CurrentStageOrder != 1 ||
            !_loadoutTutorials.TryGetValue(player.PlayerId, out var tutorial))
        {
            return;
        }

        var loadout = player.CharacterEntity?.CurrentLoadout;
        var reference = player.Inventory.GetLoadoutReferenceData(loadoutId);
        if (loadout?.LoadoutID != loadoutId || !player.Inventory.TryGetItem(itemGuid, out var item) ||
            !loadout.SlottedItems.TryGetValue(LoadoutSlotType.Primary, out var equipped) || equipped != item.SdbId ||
            reference == null || !reference.SlottedItemsPvE.TryGetValue(LoadoutSlotType.Primary, out var saved) || saved != item.SdbId)
        {
            return;
        }

        var root = SDBInterface.GetRootItem(item.SdbId);
        var upgrade = item.SdbId != tutorial.BaselineSdbId &&
                      (item.SdbId == tutorial.ItemSdbId || (root != null && root.Level > tutorial.BaselineLevel));
        if (!upgrade)
        {
            return;
        }

        var row = state.Objectives.Values.FirstOrDefault(o => o.Order == 1 && o.Status == 1);
        if (row != null)
        {
            Logger.Information("Mission 635: player 0x{PlayerId:X16} equipped primary upgrade {Sdb}", player.PlayerId, item.SdbId);
            AdvanceObjective(player, LoadoutTutorialMissionId, row.ObjectiveIdx);
        }
    }

    private static bool SendEncounterToUi(INetworkPlayer player, ulong encounterId, string header, string json)
    {
        if (player?.NetChannels == null || player.CharacterEntity == null || !player.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel))
        {
            return false;
        }

        channel.SendMessage(new EncounterToUIMessage { EncounterId = new AeroMessages.Common.EntityId { Backing = encounterId }, Header = header, JSON = json }, player.CharacterEntity.EntityId);
        return true;
    }
}
