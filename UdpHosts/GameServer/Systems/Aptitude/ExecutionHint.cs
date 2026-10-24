namespace GameServer.Systems.Aptitude;

/// <summary>
/// Describe how a chain/command is executing for debug purposes.
/// </summary>
public enum ExecutionHint
{
    /// <summary>
    /// From an Ability reference
    /// </summary>
    Ability,

    /// <summary>
    /// Through a triggered LocalProximityCommandDef / RemoteProximityCommandDef
    /// </summary>
    Proximity,

    /// <summary>
    /// AUDIT: ammo impact / touch / airburst / periodic ability of a projectile.
    /// </summary>
    Projectile,

    /// <summary>
    /// AUDIT: passive ability (frame core group, gear/frame modules, perks, PassiveInitiation abilities).
    /// </summary>
    Passive,

    /// <summary>
    /// AUDIT: ability fired by a (reconstructed) ability trigger.
    /// </summary>
    Trigger,

    /// <summary>
    /// As the apply chain of an effect
    /// </summary>
    ApplyEffect,

    /// <summary>
    /// As the remove chain of an effect
    /// </summary>
    RemoveEffect,

    /// <summary>
    /// As the duration chain of an effect
    /// </summary>
    DurationEffect,

    /// <summary>
    /// As the update chain of an effect
    /// </summary>
    UpdateEffect,

    /// <summary>
    /// Through a logic related command
    /// </summary>
    Logic,

    /// <summary>
    /// ???
    /// </summary>
    Unspecified,
}