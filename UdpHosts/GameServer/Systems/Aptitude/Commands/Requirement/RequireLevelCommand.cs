using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

public class RequireLevelCommand : Command, ICommand
{
    private RequireLevelCommandDef Params;

    public RequireLevelCommand(RequireLevelCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        bool cmdResult = false;
        var target = context.Self;

        if (target is CharacterEntity character)
        {
            uint frameLevel = character.Character_BaseController?.LevelProp is > 0
                ? character.Character_BaseController.LevelProp
                : character.CurrentLevel;

            uint sessionLevel = character.Character_BaseController?.EffectiveLevelProp is > 0
                ? character.Character_BaseController.EffectiveLevelProp
                : frameLevel;

            if (Params.FrameLevel == 1)
            {
                cmdResult = frameLevel >= Params.Level;
            }
            else if (Params.SessionLevel == 1)
            {
                cmdResult = sessionLevel >= Params.Level;
            }
            else
            {
                cmdResult = frameLevel >= Params.Level;
            }
        }
        else
        {
            Logger.Debug("{Command} {CommandId} fails because target is not a Character - expected for non-Character entities sharing this ability/effect chain (e.g. turrets, deployables).", nameof(RequireLevelCommand), Params.Id);
        }

        if (cmdResult)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }
    }

    public override void Reset(Context context)
    {
    }
}