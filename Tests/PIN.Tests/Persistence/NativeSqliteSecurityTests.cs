using System;
using Microsoft.Data.Sqlite;
using Xunit;

namespace PIN.Tests.Persistence;

public class NativeSqliteSecurityTests
{
    [Fact]
    public void BundledEngine_IsPatchedAndRollsBackTransactions()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT sqlite_version()";
        var version = Version.Parse(Assert.IsType<string>(command.ExecuteScalar()));
        Assert.True(version >= new Version(3, 50, 2), $"CVE-2025-6965 requires SQLite >= 3.50.2; loaded {version}");

        command.CommandText = "CREATE TABLE audit_balance (id INTEGER PRIMARY KEY, value INTEGER NOT NULL); INSERT INTO audit_balance VALUES (1, 100);";
        command.ExecuteNonQuery();
        using (var transaction = connection.BeginTransaction())
        {
            command.Transaction = transaction;
            command.CommandText = "UPDATE audit_balance SET value = 10 WHERE id = 1";
            command.ExecuteNonQuery();
            transaction.Rollback();
        }

        command.Transaction = null;
        command.CommandText = "SELECT value FROM audit_balance WHERE id = 1";
        Assert.Equal(100L, command.ExecuteScalar());
    }
}
