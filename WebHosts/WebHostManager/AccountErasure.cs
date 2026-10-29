#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WebHostManager;

/// <summary>
/// RGPD erasure (release TODO 2026-10-14): <c>WebHostManager --erase-account &lt;email&gt; [--force]</c> removes an account and
/// every character it owns from ServerData, after copying both files to ServerData/erasure-backups/&lt;timestamp&gt;.
/// Run it with the servers stopped. JSON is edited with System.Text.Json nodes so 64-bit ids stay exact.
/// </summary>
internal static class AccountErasure
{
    public static int Run(string[] args)
    {
        var email = args.Length > 1 ? args[1] : null;
        if (string.IsNullOrWhiteSpace(email))
        {
            Console.Error.WriteLine("usage: WebHostManager --erase-account <email> [--force]");
            return 2;
        }

        var force = args.Any(a => string.Equals(a, "--force", StringComparison.OrdinalIgnoreCase));
        var data = WebHost.ClientApi.Services.TransactionBridgeClient.ServerDataDirectory;
        if (data == null || !File.Exists(Path.Combine(data, "accounts.json")))
        {
            Console.Error.WriteLine("ServerData/accounts.json not found (set PIN_ROOT).");
            return 3;
        }

        if (System.Diagnostics.Process.GetProcessesByName("GameServer").Length > 0)
        {
            Console.Error.WriteLine("Stop GameServer first: online characters are owned by the running server.");
            return 4;
        }

        return Erase(data, email, force, Console.In, Console.Out);
    }

    public static int Erase(string data, string email, bool force, TextReader input, TextWriter output)
    {
        var accountsPath = Path.Combine(data, "accounts.json");
        var charactersPath = Path.Combine(data, "characters.json");
        var accountsDoc = JsonNode.Parse(File.ReadAllText(accountsPath))!;
        var list = accountsDoc["Accounts"]!.AsArray();
        var account = list.FirstOrDefault(a => string.Equals((string?)a?["Email"], email, StringComparison.OrdinalIgnoreCase));
        if (account == null)
        {
            output.WriteLine($"No account with e-mail {email}");
            return 1;
        }

        var uid = (string?)account["Uid"];
        var characters = File.Exists(charactersPath) ? JsonNode.Parse(File.ReadAllText(charactersPath))!.AsArray() : null;
        var owned = characters?.Where(c => uid != null && (string?)c?["AccountUid"] == uid).ToList() ?? [];
        output.WriteLine($"Account {email} with {owned.Count} character(s): {string.Join(", ", owned.Select(c => (string?)c?["Name"]))}");
        if (!force)
        {
            output.Write("Type DELETE to erase this account and its characters: ");
            if (input.ReadLine()?.Trim() != "DELETE")
            {
                output.WriteLine("Cancelled.");
                return 1;
            }
        }

        var backup = Path.Combine(data, "erasure-backups", DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"));
        Directory.CreateDirectory(backup);
        File.Copy(accountsPath, Path.Combine(backup, "accounts.json"));
        if (characters != null)
        {
            File.Copy(charactersPath, Path.Combine(backup, "characters.json"));
        }

        var options = new JsonSerializerOptions { WriteIndented = true };
        list.Remove(account);
        WriteAtomic(accountsPath, accountsDoc.ToJsonString(options));
        if (characters != null)
        {
            foreach (var c in owned)
            {
                characters.Remove(c);
            }

            WriteAtomic(charactersPath, characters.ToJsonString(options));
        }

        output.WriteLine($"Erased. Backup (delete after the retention period): {backup}");
        return 0;
    }

    private static void WriteAtomic(string path, string json)
    {
        var temp = path + ".erase.tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, path, true);
    }
}
