#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using WebHost.ClientApi.Mail.Models;

namespace WebHost.ClientApi.Mail;

/// <summary>
/// PIN RELEASE GATE (2026-09-28): durable mailboxes. They were a static in-memory dictionary re-seeded on every
/// web host start, so seeded rewards (e.g. "You're level 10": 60 Crystite + a Jump Pad) could be claimed again after
/// each restart, and deleted/read state was lost. Stored as <c>ServerData/mailboxes.json</c> (atomic replace).
/// </summary>
public static class MailStore
{
    private static readonly object Lock = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static Dictionary<string, List<StoredMail>>? _boxes;
    private static readonly Dictionary<string, List<MailMessage>> _live = new();

    /// <summary>Overridable file location (tests). Null = ServerData next to PIN.sln, or the working directory.</summary>
    public static string? PathOverride { get; set; }

    public static void ResetForTests()
    {
        lock (Lock)
        {
            _boxes = null;
            _live.Clear();
        }
    }

    public static List<MailMessage> GetOrCreate(string characterId, Func<List<MailMessage>> seed)
    {
        lock (Lock)
        {
            if (_live.TryGetValue(characterId, out var live))
            {
                return live;
            }

            EnsureLoaded();
            if (_boxes!.TryGetValue(characterId, out var stored))
            {
                live = stored.Select(ToMessage).ToList();
            }
            else
            {
                live = seed();
                _boxes[characterId] = live.Select(ToStored).ToList();
                Persist();
            }

            _live[characterId] = live;
            return live;
        }
    }

    /// <summary>Serializes reward claims with persistence using the store-before-mailbox lock order.</summary>
    public static T WithMailboxLock<T>(string characterId, Func<List<MailMessage>> seed, Func<List<MailMessage>, T> operation)
    {
        lock (Lock)
        {
            var messages = GetOrCreate(characterId, seed);
            lock (messages)
            {
                return operation(messages);
            }
        }
    }

    /// <summary>Writes the current state of a mailbox after any change (claim, read, delete).</summary>
    public static void Save(string characterId)
    {
        lock (Lock)
        {
            EnsureLoaded();
            if (_live.TryGetValue(characterId, out var live))
            {
                lock (live)
                {
                    _boxes![characterId] = live.Select(ToStored).ToList();
                }

                Persist();
            }
        }
    }

    private static void EnsureLoaded()
    {
        if (_boxes != null)
        {
            return;
        }

        _boxes = new();
        var path = FilePath();
        try
        {
            if (path != null && File.Exists(path))
            {
                _boxes = JsonSerializer.Deserialize<Dictionary<string, List<StoredMail>>>(File.ReadAllText(path)) ?? new();
            }
        }
        catch (Exception)
        {
            // A damaged file must not wipe mail silently: keep it aside and start empty.
            try
            {
                File.Copy(path!, path + ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"), overwrite: false);
            }
            catch
            {
            }

            _boxes = new();
        }
    }

    private static void Persist()
    {
        var path = FilePath();
        if (path == null)
        {
            return;
        }

        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_boxes, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }

    private static string? FilePath()
    {
        if (PathOverride != null)
        {
            return PathOverride;
        }

        // PIN_ROOT wins like for characters.json / accounts.json (test sandboxes, alternate installs).
        var envRoot = Environment.GetEnvironmentVariable("PIN_ROOT");
        if (!string.IsNullOrEmpty(envRoot) && Directory.Exists(System.IO.Path.Combine(envRoot, "ServerData")))
        {
            return System.IO.Path.Combine(envRoot, "ServerData", "mailboxes.json");
        }

        foreach (var start in new[] { AppDomain.CurrentDomain.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            for (var i = 0; i < 8 && dir != null; i++)
            {
                if (File.Exists(System.IO.Path.Combine(dir.FullName, "PIN.sln")))
                {
                    var serverData = System.IO.Path.Combine(dir.FullName, "ServerData");
                    Directory.CreateDirectory(serverData);
                    return System.IO.Path.Combine(serverData, "mailboxes.json");
                }

                dir = dir.Parent;
            }
        }

        return System.IO.Path.Combine(Directory.GetCurrentDirectory(), "mailboxes.json");
    }

    private static StoredMail ToStored(MailMessage m) => new()
    {
        Id = m.Id,
        Subject = m.Subject,
        SenderGuid = m.SenderGuid,
        SenderName = m.SenderName,
        Body = m.Body,
        Unread = m.Unread,
        MailType = m.MailType,
        CreatedAt = m.CreatedAt,
        AttachmentCount = m.AttachmentCount,
        Attachments = (m.Attachments as MailAttachments[])?.ToList() ?? [],
    };

    private static MailMessage ToMessage(StoredMail m) => new()
    {
        Id = m.Id,
        Subject = m.Subject ?? string.Empty,
        SenderGuid = m.SenderGuid,
        SenderName = m.SenderName ?? string.Empty,
        Body = m.Body ?? string.Empty,
        Unread = m.Unread,
        MailType = m.MailType ?? "mail",
        CreatedAt = m.CreatedAt,
        AttachmentCount = m.AttachmentCount,
        Attachments = (m.Attachments ?? []).ToArray(),
    };

    public sealed class StoredMail
    {
        public uint Id { get; set; }
        public string? Subject { get; set; }
        public ulong SenderGuid { get; set; }
        public string? SenderName { get; set; }
        public string? Body { get; set; }
        public bool Unread { get; set; }
        public string? MailType { get; set; }
        public uint CreatedAt { get; set; }
        public uint AttachmentCount { get; set; }
        public List<MailAttachments>? Attachments { get; set; }
    }
}
