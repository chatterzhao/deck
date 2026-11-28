namespace Deck.Core.Models;

/// <summary>
/// Deck配置对象，对应.deck/config.json文件结构
/// 参考deck-shell的配置设计，改为JSON格式以支持AOT编译
/// </summary>
public class DeckConfig
{
    /// <summary>
    /// 远程模板仓库配置
    /// </summary>
    public RemoteTemplatesConfig RemoteTemplates { get; set; } = new();

    /// <summary>
    /// 容器镜像源配置
    /// </summary>
    public RegistryConfig Registry { get; set; } = new();
}

/// <summary>
/// 容器镜像源配置
/// </summary>
public class RegistryConfig
{
    /// <summary>
    /// 模板构建使用的基础镜像前缀
    /// </summary>
    public string PreferredMirror { get; set; } = "docker.m.daocloud.io";

    /// <summary>
    /// 候选镜像源，按优先级排序
    /// </summary>
    public List<string> Mirrors { get; set; } = new()
    {
        "docker.m.daocloud.io",
        "docker.xuanyuan.me",
        "docker.1ms.run"
    };

    /// <summary>
    /// 是否允许在网络异常时自动选择可用镜像源
    /// </summary>
    public bool AutoOptimize { get; set; } = true;
}

/// <summary>
/// 远程模板仓库配置
/// 对应deck-shell中的remote_templates配置
/// </summary>
public class RemoteTemplatesConfig
{
    /// <summary>
    /// 模板仓库URL
    /// </summary>
    public string Repository { get; set; } = "https://gitee.com/zhaoquan/deck.git";

    /// <summary>
    /// 模板仓库分支
    /// </summary>
    public string Branch { get; set; } = "main";

    /// <summary>
    /// 缓存TTL，默认24小时
    /// </summary>
    public string CacheTtl { get; set; } = "24h";

    /// <summary>
    /// 是否启用自动更新
    /// </summary>
    public bool AutoUpdate { get; set; } = true;
}