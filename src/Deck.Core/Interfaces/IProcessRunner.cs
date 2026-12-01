namespace Deck.Core.Interfaces;

/// <summary>
/// 外部命令行进程执行器 - 用于调用 podman/docker 等命令行工具
/// </summary>
public interface IProcessRunner
{
    /// <summary>
    /// 执行外部命令并返回结果（命令不存在或执行失败时不会抛出异常）
    /// </summary>
    /// <param name="fileName">可执行文件名，如 podman</param>
    /// <param name="arguments">命令行参数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>命令执行结果</returns>
    Task<ProcessExecutionResult> RunAsync(
        string fileName,
        string arguments,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// 外部命令执行结果
/// </summary>
public class ProcessExecutionResult
{
    /// <summary>
    /// 退出码，-1 表示命令未能执行（如可执行文件不存在）
    /// </summary>
    public int ExitCode { get; set; }

    /// <summary>
    /// 标准输出
    /// </summary>
    public string StandardOutput { get; set; } = string.Empty;

    /// <summary>
    /// 标准错误
    /// </summary>
    public string StandardError { get; set; } = string.Empty;

    /// <summary>
    /// 是否执行成功
    /// </summary>
    public bool IsSuccess => ExitCode == 0;
}
