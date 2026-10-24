#nullable enable
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Character.Event;
using Shared.Common.ClassicCrafting;

namespace GameServer.Systems.Fabrication;

public interface IFabricationService
{
    TinkeringPlanResponse HandleExecuteTinkeringPlan(INetworkPlayer player, ExecuteTinkeringPlan req);
    void HandleFabricationStart(INetworkPlayer player, FabricationStart req);
    void HandleFabricationClaim(INetworkPlayer player, FabricationClaim req);
    void HandleFabricationFetchAllRecipes(INetworkPlayer player);
    void HandleFabricationFetchAllInstances(INetworkPlayer player);
    void HandleFabricationFetchInstance(INetworkPlayer player, uint instanceId);
    void HandleFabricationApplyAction(INetworkPlayer player, FabricationApplyAction req);
    void HandleFabricationFinalize(INetworkPlayer player, FabricationFinalize req);
    void HandleFabricationGenerateResult(INetworkPlayer player, FabricationGenerateResult req);

    // PIN RECONSTRUCTION (nanoprinter bridge): entry points used by FabricationBridge on behalf
    // of the nanoprinter panel (WebHost.InGameApi), which cannot reach the game server's own
    // network protocol. See FabricationService for the implementation and FabricationBridge for
    // the file-based IPC that calls these.
    BridgeJobInfo[] GetBridgeJobs(ulong playerId);
    (bool Success, string Message, BridgeJobInfo? Job) StartNanoprintJob(INetworkPlayer player, uint nanoprintId);
    (bool Success, string Message, CraftedItemInstance? Item) ClaimNanoprintJob(INetworkPlayer player, uint instanceId);
    void Tick(double deltaTime, ulong currentTime, System.Threading.CancellationToken ct);
}

