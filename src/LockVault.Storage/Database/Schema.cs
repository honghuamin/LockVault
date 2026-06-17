namespace LockVault.Storage.Database;

/// <summary>
/// SQLite 建表语句。对应设计文档 V2 §5.5。
/// </summary>
public static class Schema
{
    public const string CreateVaultNote = """
        CREATE TABLE IF NOT EXISTS VaultNote (
            Id                 TEXT PRIMARY KEY,
            Name               TEXT NOT NULL,
            Type               INTEGER NOT NULL DEFAULT 1,
            EncryptedContent   BLOB NOT NULL,
            CreatedAt          TEXT NOT NULL,
            UpdatedAt          TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_VaultNote_Name ON VaultNote(Name);
        """;

    public const string CreateVaultFile = """
        CREATE TABLE IF NOT EXISTS VaultFile (
            Id                 TEXT PRIMARY KEY,
            Name               TEXT NOT NULL,
            OriginalPath       TEXT,
            EncryptedFilePath  TEXT NOT NULL,
            WorkspacePath      TEXT,
            Size               INTEGER NOT NULL DEFAULT 0,
            Hash               TEXT,
            Status             TEXT NOT NULL DEFAULT 'Locked',
            UpdatedAt          TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_VaultFile_Status ON VaultFile(Status);
        """;

    /// <summary>所有建表语句合集（一次性执行）。</summary>
    public static readonly string All = $"""
        PRAGMA journal_mode=WAL;

        {CreateVaultNote}

        {CreateVaultFile}
        """;
}
