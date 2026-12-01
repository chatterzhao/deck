using Deck.Core.Interfaces;
using Deck.Core.Models;
using Microsoft.Extensions.Logging;

namespace Deck.Services;

/// <summary>
/// Docker 容器引擎实现。
/// 命令契约与 Podman 一致，仅可执行文件名与引擎类型不同。
/// </summary>
public class DockerEngine : ContainerCliEngine
{
    public DockerEngine(
        ILogger<DockerEngine> logger,
        IPortConflictService portConflictService,
        INetworkService networkService)
        : base(logger, portConflictService, networkService, ContainerEngineType.Docker)
    {
    }

    protected override string ExecutableName => "docker";
}
