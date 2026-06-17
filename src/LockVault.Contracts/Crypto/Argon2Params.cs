namespace LockVault.Contracts.Crypto;

/// <summary>
/// Argon2id 参数。对应设计文档 V2 §4.4 与 V1 vault.config.json crypto.argon2。
/// </summary>
public sealed class Argon2Params
{
    /// <summary>内存开销（KB）。默认 65536 = 64 MB。</summary>
    public int MemoryKB { get; set; } = 65536;

    /// <summary>迭代次数。默认 3。</summary>
    public int Iterations { get; set; } = 3;

    /// <summary>并行度。默认 2。</summary>
    public int Parallelism { get; set; } = 2;
}
