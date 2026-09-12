using System.Linq;
using System.Numerics;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.TinyObject;

public class TinyObjectCreateCommand : Command, ICommand
{
    private TinyObjectCreateCommandDef Params;

    public TinyObjectCreateCommand(TinyObjectCreateCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (Params.Type == 0)
        {
            Logger.Warning("Don't know which TinyObject to spawn in {Command} {CommandId}.", nameof(TinyObjectCreateCommand), Params.Id);
            result.SetPass();
            return;
        }

        if (SDBInterface.GetTinyObject(Params.Type) == null)
        {
            Logger.Warning("Invalid TinyObject type {Type} in {Command} {CommandId}.", Params.Type, nameof(TinyObjectCreateCommand), Params.Id);
            result.SetPass();
            return;
        }

        var characterEntity = context.Self as CharacterEntity ?? context.Initiator as CharacterEntity ?? context.Self?.Owner as CharacterEntity;
        if (characterEntity == null)
        {
            Logger.Warning("{Command} {CommandId} was called but character could not be resolved.", nameof(TinyObjectCreateCommand), Params.Id);
            result.SetPass();
            return;
        }

        var position = context.Targets.Count > 0 ? context.Targets.First().Position : characterEntity.Position;
        var tinyObjectEntity = context.Shard.EntityMan.SpawnTinyObject(Params.Type, position, characterEntity);
        if (tinyObjectEntity != null)
        {
            context.Targets.Push(tinyObjectEntity);
        }

        result.SetPass();
    }

    public override void Reset(Context context)
    {
        return;
    }
}