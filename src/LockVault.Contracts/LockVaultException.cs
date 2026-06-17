namespace LockVault.Contracts;

/// <summary>
/// 自定义异常基类。对应设计文档 V2 §13.2。
/// 仅用于不可恢复/编程错误；业务可预期错误一律走 <see cref="Result"/>.Fail。
/// </summary>
public class LockVaultException : Exception
{
    /// <summary>关联的错误码。</summary>
    public ErrorCode ErrorCode { get; }

    public LockVaultException(ErrorCode errorCode, string? message = null)
        : base(message ?? errorCode.ToString())
    {
        ErrorCode = errorCode;
    }

    public LockVaultException(ErrorCode errorCode, string? message, Exception innerException)
        : base(message ?? errorCode.ToString(), innerException)
    {
        ErrorCode = errorCode;
    }
}
