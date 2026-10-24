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
        // AUDIT: the type is server-only data (1 of 575 commands has it in the aptgss dump); the others come from the
        // evidence-based reconstruction (research/audit/TINY_OBJECTS.md).
        uint type = Params.Type != 0 ? Params.Type : TinyObjectCreateParams.TypeFor(Params.Id);
        if (type == 0)
        {
            Logger.Debug("Don't know which TinyObject to spawn in {Command} {CommandId}.", nameof(TinyObjectCreateCommand), Params.Id);
            result.SetPass();
            return;
        }

        if (SDBInterface.GetTinyObject(type) == null)
        {
            Logger.Warning("Invalid TinyObject type {Type} in {Command} {CommandId}.", type, nameof(TinyObjectCreateCommand), Params.Id);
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
        var tinyObjectEntity = context.Shard.EntityMan.SpawnTinyObject(type, position, characterEntity);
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