using System;
using System.IO;
using Microsoft.AspNetCore.Mvc;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Characters.Models;
using Xunit;

namespace PIN.Tests.Accounts;

/// <summary>Web session metadata must not overwrite game-server authoritative state.</summary>
public sealed class SessionAuthorityTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "pin-session-authority-" + Guid.NewGuid().ToString("N") + ".json");

    public SessionAuthorityTests() => File.WriteAllText(_path, "[]");

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void PublicSessionCannotSetGameplayState()
    {
        var repository = new CharactersRepository(_path);
        var character = repository.CreateCharacter(new CharacterCreate { Name = "SessionPilot", Gender = "male", StartClassId = 76331 });
        var controller = new CharactersController(repository);

        var result = controller.UpdateCharacterSession(character.CharacterGuid, new CharacterSessionUpdate
        {
            Experience = 250000,
            Health = 500000,
            ZoneId = 1099,
            PosX = 12345,
            PosY = 23456,
            PosZ = 34567,
        });

        Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
        var reloaded = new CharactersRepository(_path).GetCharacter(character.CharacterGuid);
        Assert.Equal(0u, reloaded.Experience);
        Assert.Equal(448u, reloaded.LastZoneId);
        Assert.Equal(-380f, reloaded.LastPosX);
        Assert.Equal(-428f, reloaded.LastPosY);
        Assert.Equal(428.5f, reloaded.LastPosZ);
        Assert.NotEqual(500000u, reloaded.CurrentHealth);
    }

    [Fact]
    public void MetadataOnlySessionDoesNotResetWorldCoordinates()
    {
        var repository = new CharactersRepository(_path);
        var character = repository.CreateCharacter(new CharacterCreate { Name = "MetadataPilot", Gender = "male", StartClassId = 76331 });
        var controller = new CharactersController(repository);

        controller.UpdateCharacterSession(character.CharacterGuid, new CharacterSessionUpdate { AdditionalTimePlayedSecs = 15 });

        var reloaded = new CharactersRepository(_path).GetCharacter(character.CharacterGuid);
        Assert.Equal(-380f, reloaded.LastPosX);
        Assert.Equal(-428f, reloaded.LastPosY);
        Assert.Equal(428.5f, reloaded.LastPosZ);
        Assert.Equal(448u, reloaded.LastZoneId);
        Assert.Equal(0u, reloaded.Experience);
    }
}
