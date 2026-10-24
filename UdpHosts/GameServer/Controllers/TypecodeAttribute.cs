using System;
using Aero.Protocol;

namespace GameServer.Controllers;

/// <summary>
///     Marks a controller with the universal (version agnostic) GSS route it handles:
///     either a namespace route or the route of a view within a namespace.
///     Wire typecodes are resolved against the configured protocol version at dispatch time.
/// </summary>
public class TypecodeAttribute : Attribute
{
    /// <summary>
    ///     Namespace route: the typecode of the namespace itself (view ordinal -1).
    /// </summary>
    public TypecodeAttribute(int ns)
    {
        Namespace = ns;
        ViewOrdinal = -1;
        TypecodeName = ns switch
        {
            GssTables.Ns.Root => "Root",
            GssTables.Ns.Character => "Character",
            _ => "Namespace" + ns
        };
    }

    public TypecodeAttribute(GssCharacterView view)
    {
        Namespace = GssTables.Ns.Character;
        ViewOrdinal = (int)view;
        TypecodeName = view.ToString();
    }

    public TypecodeAttribute(GssVehicleView view)
    {
        Namespace = GssTables.Ns.Vehicle;
        ViewOrdinal = (int)view;
        TypecodeName = view.ToString();
    }

    public TypecodeAttribute(GssTurretView view)
    {
        Namespace = GssTables.Ns.Turret;
        ViewOrdinal = (int)view;
        TypecodeName = view.ToString();
    }

    public int Namespace { get; }
    public int ViewOrdinal { get; }
    public string TypecodeName { get; }

    /// <summary>Namespace-qualified instrumentation label; does not change wire dispatch routes.</summary>
    public string TestDriveRouteName => ViewOrdinal < 0 ? TypecodeName : (Namespace switch
    {
        GssTables.Ns.Character => "Character",
        GssTables.Ns.Vehicle => "Vehicle",
        GssTables.Ns.Turret => "Turret",
        _ => "Namespace" + Namespace
    }) + "." + TypecodeName;
}
