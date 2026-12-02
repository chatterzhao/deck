using Deck.Core.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Deck.Services;

public static class ServiceCollectionExtensions
{
    public static void AddDeckServices(this IServiceCollection services)
    {
        // 添加HttpClient服务
        services.AddHttpClient();
        services.AddHttpClient("deck-download", client => client.Timeout = Timeout.InfiniteTimeSpan);
        services.AddSingleton<IHttpDownloader>(provider => new HttpDownloader(
            provider.GetRequiredService<IHttpClientFactory>().CreateClient("deck-download"),
            provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<HttpDownloader>>()));
        services.AddSingleton<IPodmanRootfsService, PodmanRootfsService>();
        
        // 添加核心服务
        services.AddSingleton<IUserInteractionPolicy, UserInteractionPolicy>();
        services.AddSingleton<IRegistryMirrorService>(provider => new RegistryMirrorService(
            new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler { UseProxy = false }),
            provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<RegistryMirrorService>>()));
        services.AddSingleton<IConfigurationService, ConfigurationService>();
        services.AddSingleton<IConfigurationMerger, ConfigurationMerger>();
        services.AddSingleton<IConfigurationValidator, ConfigurationValidator>();
        services.AddSingleton<IConsoleDisplay, ConsoleDisplayService>();
        services.AddSingleton<IConsoleUIService, ConsoleUIService>();
        services.AddSingleton<IFileSystemService, FileSystemService>();
        services.AddSingleton<IEnhancedFileOperationsService, EnhancedFileOperationsService>();
        services.AddSingleton<IEnvironmentConfigurationService, EnvironmentConfigurationService>();
        services.AddSingleton<IRemoteTemplatesService, RemoteTemplatesService>();
        services.AddSingleton<IConfigurationDriftService, ConfigurationDriftService>();
        services.AddSingleton<ICustomLineageService, CustomLineageService>();
        services.AddSingleton<ITemplateRepositoryService, TemplateRepositoryService>();
        services.AddSingleton<IInteractiveSelectionService, InteractiveSelectionService>();
        services.AddSingleton<IAdvancedInteractiveSelectionService, AdvancedInteractiveSelectionService>();
        services.AddSingleton<IStartCommandService, StartCommandServiceSimple>();
        services.AddSingleton<IThreeLayerWorkflowService, ThreeLayerWorkflowService>();
        services.AddSingleton<ITemplateVariableEngine, TemplateVariableEngine>();
        services.AddSingleton<IPortConflictService, PortConflictService>();
        services.AddSingleton<INetworkService, NetworkService>();
        services.AddSingleton<ILoggingService, LoggingService>();
        services.AddSingleton<IImagePermissionService, ImagePermissionService>();
        services.AddSingleton<IImagesUnifiedService, ImagesUnifiedServiceSimple>();
        services.AddSingleton<ICleaningService, CleaningService>();
        services.AddSingleton<IGlobalExceptionHandler, GlobalExceptionHandler>();
        services.AddSingleton<IDirectoryManagementService, DirectoryManagementService>();
        services.AddSingleton<ISystemDetectionService, SystemDetectionService>();
        services.AddSingleton<IContainerService, ContainerService>();
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<IResourceCleanupService, ResourceCleanupService>();
        
        // 添加新的容器引擎管理服务
        services.AddSingleton<IContainerEngineManagementService, ContainerEngineManagementService>();
        
        // 容器引擎实现必须注册到 IEnumerable<IContainerEngine>，否则工厂无法解析
        services.AddSingleton<IContainerEngine, PodmanEngine>();
        services.AddSingleton<IContainerEngine, DockerEngine>();

        // 工厂模式注册
        services.AddSingleton<IContainerEngineFactory, ContainerEngineFactory>();
    }
}