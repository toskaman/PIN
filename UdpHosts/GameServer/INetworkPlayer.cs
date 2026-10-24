namespace GameServer;

public interface INetworkPlayer : INetworkClient, IPlayer
{
    void ReloadVisualsFromPersistence();
}