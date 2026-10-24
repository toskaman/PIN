using System.Linq;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

public class RequireHasCertificateCommand : Command, ICommand
{
    private RequireHasCertificateCommandDef Params;

    public RequireHasCertificateCommand(RequireHasCertificateCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (Params == null)
        {
            result.SetPass();
            return;
        }

        // AUDIT: certificates granted by UnlockCerts (and 5499 at login) are held in the character's unlock store.
        // If Negate is 0: fails if certificate is missing.
        // If Negate is 1: passes if certificate is missing.
        var who = RequireHasUnlockCommand.UnlockCommandHelperTarget(context);
        bool hasCert = who != null && (who.HasUnlock("certificate", Params.CertificateId)
                                       || global::GameServer.StaticDB.FrameCertificates.For(who.CurrentBattleframeSDBId).Contains(Params.CertificateId));

        bool pass = Params.Negate != 0 ? !hasCert : hasCert;
        if (pass)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail(StatusCode.PINError);
        }
    }

    public override void Reset(Context context)
    {
    }
}