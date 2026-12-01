using Deck.Core.Interfaces;
using Deck.Core.Models;
using Microsoft.Extensions.Logging;

namespace Deck.Services;

/// <summary>
/// Podman 容器引擎实现。
/// 命令契约与 Docker 一致，仅可执行文件名与引擎类型不同。
/// </summary>
public class PodmanEngine : ContainerCliEngine
{
    public PodmanEngine(
        ILogger<PodmanEngine> logger,
        IPortConflictService portConflictService,
        INetworkService networkService)
        : base(logger, portConflictService, networkService, ContainerEngineType.Podman)
    {
    }

    protected override string ExecutableName => "podman";
}
