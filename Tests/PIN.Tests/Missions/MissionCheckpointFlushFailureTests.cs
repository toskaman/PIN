using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using GameServer.Data;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.Missions;

[Collection("StaticDB")]
public sealed class MissionCheckpointFlushFailureTests : IDisposable
{
    private const ulong CharacterGuid = 2002;
    private readonly string _path = Path.Combine(Path.GetTempPath(), "mission-flush-failure-" + Guid.NewGuid().ToString("N") + ".json");
    private readonly string? _previousPath = LocalCharacterPersistence.CustomStoragePath;
    private readonly bool _globalFlushBefore;
    private readonly (string Path, ulong Guid)[] _failedQueuesBefore;

    public MissionCheckpointFlushFailureTests(ITestOutputHelper output)
    {
        // Other legacy mission fixtures can leave failed dummy-character writes. Global flush
        // must still report those failures; recovering this fixture must only clear its own queue.
        _globalFlushBefore = LocalCharacterPersistence.FlushAllMissionWritesAsync().GetAwaiter().GetResult();
        _failedQueuesBefore = FailedQueueKeys();
        foreach (var key in _failedQueuesBefore)
            output.WriteLine($"Pre-existing failed checkpoint queue: {key.Path}, masked GUID {key.Guid}");
        LocalCharacterPersistence.CustomStoragePath = _path;
        WriteValidCharacter();
    }

    private static (string Path, ulong Guid)[] FailedQueueKeys()
    {
        var holder = typeof(LocalCharacterPersistence);
        var queueLock = holder.GetField("MissionQueueLock", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        lock (queueLock)
        {
            var queues = (IDictionary)holder.GetField("MissionQueues", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            return queues.Keys.Cast<(string Path, ulong Guid)>().OrderBy(k => k.Path, StringComparer.Ordinal)
                .ThenBy(k => k.Guid).ToArray();
        }
    }

    private void WriteValidCharacter() => File.WriteAllText(_path, "[{\"CharacterGuid\":2002,\"Name\":\"Flush QA\"}]");

    private Task<bool> Queue(uint missionId = 90001) => LocalCharacterPersistence.QueueMissionCheckpoint(
        CharacterGuid, missionId, [new MissionCheckpointRecord { MissionId = missionId }], []);

    [Theory]
    [InlineData("malformed_json")]
    [InlineData("missing_character")]
    [InlineData("missing_file")]
    public async Task FailedWrite_AfterWorkerFinished_RemainsVisibleToBothFlushes(string failure)
    {
        switch (failure)
        {
            case "malformed_json": File.WriteAllText(_path, "{broken"); break;
            case "missing_character": File.WriteAllText(_path, "[]"); break;
            case "missing_file": File.Delete(_path); break;
        }
        Assert.False(await Queue());
        Assert.False(await LocalCharacterPersistence.FlushMissionWritesAsync(CharacterGuid));
        Assert.False(await LocalCharacterPersistence.FlushAllMissionWritesAsync());
        // A flush is an observation, not a claim that a failed checkpoint was durably saved.
        Assert.False(await LocalCharacterPersistence.FlushMissionWritesAsync(CharacterGuid));
    }

    [Fact]
    public async Task SuccessfulSubsequentWrite_ClearsEarlierFailureAndPersistsLatestSnapshot()
    {
        File.WriteAllText(_path, "[]");
        Assert.False(await Queue());
        Assert.False(await LocalCharacterPersistence.FlushMissionWritesAsync(CharacterGuid));
        WriteValidCharacter();
        Assert.True(await Queue(90002));
        Assert.True(await LocalCharacterPersistence.FlushMissionWritesAsync(CharacterGuid));
        Assert.Equal(_globalFlushBefore, await LocalCharacterPersistence.FlushAllMissionWritesAsync());
        Assert.Equal(_failedQueuesBefore, FailedQueueKeys());
        Assert.DoesNotContain(FailedQueueKeys(), k => k.Path == Path.GetFullPath(_path).ToUpperInvariant());
        Assert.Equal(90002u, LocalCharacterPersistence.LoadCharacter(CharacterGuid)!.ActiveMissionId);
    }

    [Fact]
    public async Task RepeatedFailures_ForSameCharacter_RetainOneQueueAndRecoveryRemovesIt()
    {
        File.WriteAllText(_path, "[]");
        for (var i = 0; i < 40; i++) Assert.False(await Queue());
        var queues = (IDictionary)typeof(LocalCharacterPersistence).GetField("MissionQueues",
            BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var matching = 0;
        foreach (var key in queues.Keys)
            if (key is ValueTuple<string, ulong> value && value.Item1 == Path.GetFullPath(_path).ToUpperInvariant()) matching++;
        Assert.Equal(1, matching);
        WriteValidCharacter();
        Assert.True(await Queue(90002));
        foreach (var key in queues.Keys)
            Assert.False(key is ValueTuple<string, ulong> value && value.Item1 == Path.GetFullPath(_path).ToUpperInvariant());
    }

    public void Dispose()
    {
        // Also clean up failed queue state when a RED assertion throws.
        WriteValidCharacter();
        Queue().GetAwaiter().GetResult();
        LocalCharacterPersistence.FlushMissionWritesAsync(CharacterGuid).GetAwaiter().GetResult();
        LocalCharacterPersistence.CustomStoragePath = _previousPath;
        File.Delete(_path);
        File.Delete(_path + ".tmp");
    }
}
