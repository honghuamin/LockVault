namespace LockVault.Contracts;

/// <summary>
/// 统一结果类型。对应设计文档 V2 §3.2（决策 D6）。
/// 业务可预期错误用 <see cref="Fail"/> 返回，不抛异常；不可恢复错误才抛。
/// </summary>
public sealed class Result
{
    /// <summary>是否成功。</summary>
    public bool IsSuccess { get; }

    /// <summary>错误码，成功时为 <see cref="ErrorCode.None"/>。</summary>
    public ErrorCode ErrorCode { get; }

    /// <summary>可选的人类可读消息（便于 UI 展示/日志）。</summary>
    public string? Message { get; }

    private Result(bool isSuccess, ErrorCode errorCode, string? message)
    {
        IsSuccess = isSuccess;
        ErrorCode = errorCode;
        Message = message;
    }

    /// <summary>构造成功结果。</summary>
    public static Result Ok() => new(true, ErrorCode.None, null);

    /// <summary>构造失败结果。</summary>
    public static Result Fail(ErrorCode code, string? message = null)
    {
        if (code == ErrorCode.None)
        {
            throw new ArgumentException("失败结果必须携带非 None 的错误码。", nameof(code));
        }

        return new(false, code, message);
    }

    /// <summary>成功时返回自身，失败时抛 <see cref="LockVaultException"/>（便于 using 语义）。</summary>
    public Result EnsureSuccess() => IsSuccess
        ? this
        : throw new LockVaultException(ErrorCode, Message ?? ErrorCode.ToString());
}

/// <summary>
/// 带值的结果类型。对应设计文档 V2 §3.2（决策 D6）。
/// </summary>
public sealed class Result<T>
{
    /// <summary>是否成功。</summary>
    public bool IsSuccess { get; }

    /// <summary>成功时为值，失败时为 <c>default</c>。</summary>
    public T? Value { get; }

    /// <summary>错误码，成功时为 <see cref="ErrorCode.None"/>。</summary>
    public ErrorCode ErrorCode { get; }

    /// <summary>可选的人类可读消息。</summary>
    public string? Message { get; }

    private Result(bool isSuccess, T? value, ErrorCode errorCode, string? message)
    {
        IsSuccess = isSuccess;
        Value = value;
        ErrorCode = errorCode;
        Message = message;
    }

    /// <summary>构造成功结果。</summary>
    public static Result<T> Ok(T value) => new(true, value, ErrorCode.None, null);

    /// <summary>构造失败结果。</summary>
    public static Result<T> Fail(ErrorCode code, string? message = null)
    {
        if (code == ErrorCode.None)
        {
            throw new ArgumentException("失败结果必须携带非 None 的错误码。", nameof(code));
        }

        return new(false, default, code, message);
    }

    /// <summary>成功时返回值，失败时抛 <see cref="LockVaultException"/>。</summary>
    public T EnsureSuccess() => IsSuccess
        ? Value!
        : throw new LockVaultException(ErrorCode, Message ?? ErrorCode.ToString());
}
