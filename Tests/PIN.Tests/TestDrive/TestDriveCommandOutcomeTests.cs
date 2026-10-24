using System;
using System.Collections.Generic;
using System.Reflection;
using Aero.Protocol;
using GameServer.Controllers;
using GameServer.Systems.Admin;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.TestDrive;

public sealed class TestDriveCommandOutcomeTests
{
    public sealed class CountCommand : ServerCommand
    {
        public static int Calls;
        public override void Execute(string[] parameters, ServerCommandContext context) => Calls++;
    }

    public sealed class ThrowCommand : ServerCommand
    {
        public override void Execute(string[] parameters, ServerCommandContext context) => throw new InvalidOperationException("fixture failed");
    }

    private static AdminService Service()
    {
        var service = new AdminService(null!);
        var commands = (Dictionary<string, Type>)typeof(AdminService).GetField("_commandDictionary", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(service)!;
        commands["test_count"] = typeof(CountCommand);
        commands["test_throw"] = typeof(ThrowCommand);
        return service;
    }

    [Theory]
    [InlineData("testdrive_nonexistent")]
    [InlineData("")]
    [InlineData("   ")]
    public void UnknownOrEmptyCommand_ReturnsFalse(string command)
    {
        Assert.False(Service().TryExecuteCommand(command, new TestPlayer()));
    }

    [Fact]
    public void KnownCommand_ExecutesOnce_AndVoidWrapperPreservesBehavior()
    {
        CountCommand.Calls = 0;
        var service = Service();
        var player = new TestPlayer();
        Assert.True(service.TryExecuteCommand("TEST_COUNT value", player));
        Assert.Equal(1, CountCommand.Calls);
        service.ExecuteCommand("test_count value", player);
        Assert.Equal(2, CountCommand.Calls);
    }

    [Fact]
    public void HandlerException_IsNotReportedAsSuccess()
    {
        Assert.Throws<InvalidOperationException>(() => Service().TryExecuteCommand("test_throw", new TestPlayer()));
    }

    [Fact]
    public void InstrumentationRoutes_DistinguishNamespace_WithoutChangingDispatchNames()
    {
        var character = new TypecodeAttribute(GssCharacterView.BaseController);
        var vehicle = new TypecodeAttribute(GssVehicleView.BaseController);
        var turret = new TypecodeAttribute(GssTurretView.BaseController);
        Assert.Equal("BaseController", character.TypecodeName);
        Assert.Equal(character.TypecodeName, vehicle.TypecodeName);
        Assert.Equal(character.TypecodeName, turret.TypecodeName);
        Assert.Equal("Character.BaseController", character.TestDriveRouteName);
        Assert.Equal("Vehicle.BaseController", vehicle.TestDriveRouteName);
        Assert.Equal("Turret.BaseController", turret.TestDriveRouteName);
        Assert.Equal("Root", new TypecodeAttribute(GssTables.Ns.Root).TestDriveRouteName);
        Assert.Equal("Character", new TypecodeAttribute(GssTables.Ns.Character).TestDriveRouteName);
    }
}
