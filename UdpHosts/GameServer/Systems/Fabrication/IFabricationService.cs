#nullable enable
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Character.Event;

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
}
