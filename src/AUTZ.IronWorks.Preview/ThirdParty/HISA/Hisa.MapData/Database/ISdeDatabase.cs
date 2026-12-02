// EVE-IW-Preview
// Vendored from HISA (https://github.com/Crytopox/HISA), commit 84a99dcc8d575498129a07d53be23d442e559d24.
// MIT licence, Copyright (c) 2026 Crytopox. See THIRD-PARTY-NOTICES.md.
// Extracted from Hisa.Data/Database/SqliteDatabaseInitializer.cs: this app only needs read-only access to the SDE.
using Microsoft.Data.Sqlite;

namespace Hisa.Data.Database;

public interface ISdeDatabase
{
    SqliteConnection CreateConnection();
}

public sealed class SdeSqliteDatabase : ISdeDatabase
{
    private readonly string _connectionString;

    public SdeSqliteDatabase(string connectionString)
    {
        _connectionString = connectionString;
    }

    public SqliteConnection CreateConnection() => new(_connectionString);
}
