using LockVault.Contracts;

namespace LockVault.Contracts.Crypto;

/// <summary>
/// 解密后的 LVF 载荷（类型 + 明文）。对应设计文档 V2 §4.2。
/// </summary>
/// <param name="Type">LVF 内容类型。</param>
/// <param name="Plaintext">解密后的明文字节。</param>
public sealed record LvPayload(LvContentType Type, byte[] Plaintext);
