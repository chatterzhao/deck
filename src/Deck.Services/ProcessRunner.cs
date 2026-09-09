using System.Diagnostics;
using Deck.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace Deck.Services;

/// <summary>
/// 外部命令行进程执行器实现
/// </summary>
public class ProcessRunner : IProcessRunner
{
    private readonly ILogger<ProcessRunner> _logger;

    public ProcessRunner(ILogger<ProcessRunner> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<ProcessExecutionResult> RunAsync(
        string fileName,
        string arguments,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            process.Start();

            // 并行读取输出，避免管道缓冲区写满导致死锁
            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);

            await process.WaitForExitAsync(cancellationToken);

            return new ProcessExecutionResult
            {
                ExitCode = process.ExitCode,
                StandardOutput = await outputTask,
                StandardError = await errorTask
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "执行外部命令失败: {FileName} {Arguments}", fileName, arguments);
            return new ProcessExecutionResult
            {
                ExitCode = -1,
                StandardError = ex.Message
            };
        }
    }
}
