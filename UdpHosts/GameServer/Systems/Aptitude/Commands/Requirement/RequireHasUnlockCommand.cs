using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

/// <summary>
/// AUDIT: implemented. Checks the character's unlock store (UnlocksUpdate groups: "warpaints", "ornaments",
/// "decals", "certificate", ...) filled by the Unlock* commands and restored at login.
/// </summary>
public class RequireHasUnlockCommand : Command, ICommand
{
    private RequireHasUnlockCommandDef Params;

    public RequireHasUnlockCommand(RequireHasUnlockCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var who = UnlockCommandHelperTarget(context);
        bool has = who != null && who.HasUnlock((Params.UnlockType ?? string.Empty).Trim('\0'), Params.UnlockId);
        bool ok = Params.Negate != 0 ? !has : has;
        if (ok)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }
    }

    internal static global::GameServer.Entities.Character.CharacterEntity UnlockCommandHelperTarget(Context context)
    {
        if (context == null)
        {
            return null;
        }

        if (context.Self is global::GameServer.Entities.Character.CharacterEntity { IsPlayerControlled: true } self)
        {
            return self;
        }

        if (context.Initiator is global::GameServer.Entities.Character.CharacterEntity { IsPlayerControlled: true } initChar)
        {
            return initChar;
        }

        if (context.Targets != null)
        {
            foreach (var target in context.Targets)
            {
                if (target is global::GameServer.Entities.Character.CharacterEntity charTarget)
                {
                    return charTarget;
                }
            }
        }

        return context.Initiator as global::GameServer.Entities.Character.CharacterEntity ?? context.Self as global::GameServer.Entities.Character.CharacterEntity;
    }
}
