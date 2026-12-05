using System.CommandLine;
using System.Text;
using Deck.Console.Commands;
using Deck.Core.Interfaces;
using Deck.Core.Models;
using Deck.Core.Serialization;
using Deck.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

if (Console.IsOutputRedirected)
{
    Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
}

if (Console.IsInputRedirected)
{
    Console.InputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
}

// 创建主机并配置服务
var host = Host.CreateDefaultBuilder(args)
    .ConfigureServices((context, services) =>
    {
        services.AddDeckServices();
        
        // 注册命令类
        services.AddTransient<StartCommand>();
    })
    .Build();

try
{
    // 创建根命令
    var rootCommand = CreateRootCommand(host.Services);

    // 执行命令
    var result = await rootCommand.InvokeAsync(args);

    // 清理资源
    await host.StopAsync();
    host.Dispose();

    return result;
}
catch (Exception ex)
{
    // 全局异常处理
    var exceptionHandler = host.Services.GetRequiredService<IGlobalExceptionHandler>();
    var consoleDisplay = host.Services.GetRequiredService<IConsoleDisplay>();
    
    var context = new ExceptionContext
    {
        CommandName = "未知命令",
        Operation = "程序执行"
    };
    
    await exceptionHandler.HandleExceptionAsync(ex, context);
    
    // 清理资源
    await host.StopAsync();
    host.Dispose();
    
    return 1; // 返回错误码
}

static RootCommand CreateRootCommand(IServiceProvider services)
{
    const string ProgramName = "deck";
    // 从程序集获取版本号
    var assemblyVersion = typeof(Program).Assembly.GetName().Version;
    var Version = assemblyVersion != null ? $"{assemblyVersion.Major}.{assemblyVersion.Minor}.{assemblyVersion.Build}" : "1.0.0";
    const string Description = "搭建容器化开发环境的命令行工具 - .NET 版本";
    
    var rootCommand = new RootCommand(Description)
    {
        Name = ProgramName
    };
    
    // 添加自定义版本选项 (避免与System.CommandLine内置版本冲突)
    var versionOption = new Option<bool>(
        aliases: ["-V"],
        description: "显示版本信息")
    {
        Arity = ArgumentArity.ZeroOrOne
    };
    rootCommand.AddGlobalOption(versionOption);
    
    // 设置根命令处理器 - 显示帮助信息
    rootCommand.SetHandler((bool showVersion) =>
    {
        if (showVersion)
        {
            Console.WriteLine($"{ProgramName} {Version}");
            return;
        }
        
        // 显示主帮助信息
        ShowMainHelp(ProgramName, Description, Version);
    }, versionOption);
    
    // 添加所有子命令
    AddSubCommands(rootCommand, services);
    
    return rootCommand;
}

static void AddSubCommands(RootCommand rootCommand, IServiceProvider services)
{
    // 添加 start 命令
    var startEnvTypeArg = new Argument<string?>("env-type") { Description = "环境类型前缀 (可选)", Arity = ArgumentArity.ZeroOrOne };
    var startEnvTypeOpt = new Option<string?>("--env-type") { Description = "环境类型前缀 (可选)", Arity = ArgumentArity.ZeroOrOne };
    var startEngineOption = new Option<string?>("--engine") { Description = "容器引擎: auto、kiri、podman、docker", Arity = ArgumentArity.ZeroOrOne };
    var startTargetOption = new Option<string?>("--target") { Description = "直接目标: image:名称、config:名称、template:名称", Arity = ArgumentArity.ZeroOrOne };
    var startWorkflowOption = new Option<string?>("--workflow") { Description = "模板流程: editable 或 build", Arity = ArgumentArity.ZeroOrOne };
    var startEnvironmentOption = new Option<string?>("--environment") { Description = "部署环境: dev、test 或 prod", Arity = ArgumentArity.ZeroOrOne };
    var startYesOption = new Option<bool>("--yes") { Description = "跳过安装确认，适用于 AI/CI" };
    var startNonInteractiveOption = new Option<bool>("--no-interactive") { Description = "禁止交互，不满足条件时立即失败" };
    var startCommand = new Command("start", "智能启动开发环境")
    {
        startEnvTypeArg,
        startEnvTypeOpt,
        startEngineOption,
        startTargetOption,
        startWorkflowOption,
        startEnvironmentOption,
        startYesOption,
        startNonInteractiveOption
    };
    startCommand.SetHandler(async (
        string? positionalEnvType,
        string? optionEnvType,
        string? engine,
        string? target,
        string? workflow,
        string? environment,
        bool yes,
        bool noInteractive) =>
    {
        if (!await TryConfigureEngine(services, engine))
        {
            Environment.Exit(1);
            return;
        }

        var interactionPolicy = services.GetRequiredService<IUserInteractionPolicy>();
        interactionPolicy.AssumeYes = yes;
        interactionPolicy.NonInteractive = noInteractive;
        interactionPolicy.TargetType = null;
        interactionPolicy.TargetName = null;
        interactionPolicy.TemplateWorkflow = null;
        interactionPolicy.PreferredEnvironment = null;

        if (!string.IsNullOrWhiteSpace(target))
        {
            var targetParts = target.Split(':', 2);
            if (targetParts.Length != 2 || string.IsNullOrWhiteSpace(targetParts[1]))
            {
                services.GetRequiredService<IConsoleDisplay>().ShowError("--target 格式应为 image:名称、config:名称 或 template:名称");
                Environment.Exit(1);
                return;
            }

            interactionPolicy.TargetType = targetParts[0].ToLowerInvariant() switch
            {
                "image" => OptionType.Image,
                "config" => OptionType.Config,
                "template" => OptionType.Template,
                _ => null
            };

            if (interactionPolicy.TargetType == null)
            {
                services.GetRequiredService<IConsoleDisplay>().ShowError("--target 类型仅支持 image、config、template");
                Environment.Exit(1);
                return;
            }

            interactionPolicy.TargetName = targetParts[1].Trim();
        }

        if (!string.IsNullOrWhiteSpace(workflow))
        {
            interactionPolicy.TemplateWorkflow = workflow.ToLowerInvariant() switch
            {
                "editable" => TemplateWorkflowType.CreateEditableConfig,
                "build" => TemplateWorkflowType.DirectBuildAndStart,
                _ => null
            };

            if (interactionPolicy.TemplateWorkflow == null)
            {
                services.GetRequiredService<IConsoleDisplay>().ShowError("--workflow 仅支持 editable 或 build");
                Environment.Exit(1);
                return;
            }
        }

        if (!string.IsNullOrWhiteSpace(environment))
        {
            interactionPolicy.PreferredEnvironment = environment.ToLowerInvariant() switch
            {
                "dev" or "development" => EnvironmentType.Development,
                "test" => EnvironmentType.Test,
                "prod" or "production" => EnvironmentType.Production,
                _ => null
            };

            if (interactionPolicy.PreferredEnvironment == null)
            {
                services.GetRequiredService<IConsoleDisplay>().ShowError("--environment 仅支持 dev、test、prod");
                Environment.Exit(1);
                return;
            }
        }

        var envType = optionEnvType ?? positionalEnvType;
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Start");
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        var directoryManagement = services.GetRequiredService<IDirectoryManagementService>();
        var startCommandService = services.GetRequiredService<IStartCommandService>();
        var interactiveSelectionService = services.GetRequiredService<IInteractiveSelectionService>();
        var globalExceptionHandler = services.GetRequiredService<IGlobalExceptionHandler>();
        
        var command = new StartCommand(
            consoleDisplay, 
            interactiveSelectionService,
            loggingService, 
            directoryManagement,
            startCommandService,
            globalExceptionHandler);
        
        var success = await command.ExecuteAsync(envType);
        
        if (!success)
        {
            Environment.Exit(1);
        }
    }, startEnvTypeArg, startEnvTypeOpt, startEngineOption, startTargetOption, startWorkflowOption, startEnvironmentOption, startYesOption, startNonInteractiveOption);
    rootCommand.AddCommand(startCommand);
    
    // 添加 stop 命令
    var stopImageNameArg = new Argument<string?>("image-name") { Description = "镜像名称 (可选)", Arity = ArgumentArity.ZeroOrOne };
    var stopEngineOption = new Option<string?>("--engine", "容器引擎: auto、kiri、podman、docker") { Arity = ArgumentArity.ZeroOrOne };
    var stopCommand = new Command("stop", "停止开发环境")
    {
        stopImageNameArg,
        stopEngineOption
    };
    stopCommand.SetHandler(async (string? imageName, string? engine) =>
    {
        if (!await TryConfigureEngine(services, engine))
        {
            Environment.Exit(1);
            return;
        }
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Stop");
        logger.LogInformation("Stop command called with image-name: {ImageName}", imageName ?? "interactive-select");
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        var directoryManagement = services.GetRequiredService<IDirectoryManagementService>();
        var globalExceptionHandler = services.GetRequiredService<IGlobalExceptionHandler>();
        var containerService = services.GetRequiredService<IContainerService>(); // 添加容器服务依赖
        
        var command = new StopCommand(consoleDisplay, interactiveSelection, loggingService, directoryManagement, globalExceptionHandler, containerService);
        var success = await command.ExecuteAsync(imageName);
        
        if (!success)
        {
            Environment.Exit(1);
        }
    }, stopImageNameArg, stopEngineOption);
    rootCommand.AddCommand(stopCommand);
    
    // 添加 restart 命令
    var restartImageNameArg = new Argument<string?>("image-name") { Description = "镜像名称 (可选)", Arity = ArgumentArity.ZeroOrOne };
    var restartEngineOption = new Option<string?>("--engine", "容器引擎: auto、kiri、podman、docker") { Arity = ArgumentArity.ZeroOrOne };
    var restartCommand = new Command("restart", "重启开发环境")
    {
        restartImageNameArg,
        restartEngineOption
    };
    restartCommand.SetHandler(async (string? imageName, string? engine) =>
    {
        if (!await TryConfigureEngine(services, engine))
        {
            Environment.Exit(1);
            return;
        }
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Restart");
        logger.LogInformation("Restart command called with image-name: {ImageName}", imageName ?? "interactive-select");
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        var directoryManagement = services.GetRequiredService<IDirectoryManagementService>();
        var globalExceptionHandler = services.GetRequiredService<IGlobalExceptionHandler>();
        var containerService = services.GetRequiredService<IContainerService>(); // 添加容器服务依赖
        
        var command = new RestartCommand(consoleDisplay, interactiveSelection, loggingService, directoryManagement, globalExceptionHandler, containerService);
        var success = await command.ExecuteAsync(imageName);
        
        if (!success)
        {
            Environment.Exit(1);
        }
    }, restartImageNameArg, restartEngineOption);
    rootCommand.AddCommand(restartCommand);
    
    // 添加 logs 命令
    var logsImageNameArg = new Argument<string?>("image-name") { Description = "镜像名称 (可选)", Arity = ArgumentArity.ZeroOrOne };
    var logsFollowOption = new Option<bool>(["--follow", "-f"], "实时跟踪日志");
    var logsEngineOption = new Option<string?>("--engine", "容器引擎: auto、kiri、podman、docker") { Arity = ArgumentArity.ZeroOrOne };
    var logsCommand = new Command("logs", "查看容器日志")
    {
        logsImageNameArg,
        logsFollowOption,
        logsEngineOption
    };
    logsCommand.SetHandler(async (string? imageName, bool follow, string? engine) =>
    {
        if (!await TryConfigureEngine(services, engine))
        {
            Environment.Exit(1);
            return;
        }
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Logs");
        logger.LogInformation("Logs command called with image-name: {ImageName}, follow: {Follow}", imageName ?? "interactive-select", follow);
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        var directoryManagement = services.GetRequiredService<IDirectoryManagementService>();
        var containerService = services.GetRequiredService<IContainerService>(); // 添加容器服务依赖
        
        var command = new LogsCommand(consoleDisplay, interactiveSelection, loggingService, directoryManagement, containerService);
        var success = await command.ExecuteAsync(imageName, follow);
        
        if (!success)
        {
            Environment.Exit(1);
        }
    }, logsImageNameArg, logsFollowOption, logsEngineOption);
    rootCommand.AddCommand(logsCommand);
    
    // 添加 shell 命令
    var shellImageNameArg = new Argument<string?>("image-name") { Description = "镜像名称 (可选)", Arity = ArgumentArity.ZeroOrOne };
    var shellEngineOption = new Option<string?>("--engine", "容器引擎: auto、kiri、podman、docker") { Arity = ArgumentArity.ZeroOrOne };
    var shellCommand = new Command("shell", "进入容器 shell")
    {
        shellImageNameArg,
        shellEngineOption
    };
    shellCommand.SetHandler(async (string? imageName, string? engine) =>
    {
        if (!await TryConfigureEngine(services, engine))
        {
            Environment.Exit(1);
            return;
        }
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Shell");
        logger.LogInformation("Shell command called with image-name: {ImageName}", imageName ?? "interactive-select");
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        var directoryManagement = services.GetRequiredService<IDirectoryManagementService>();
        var containerService = services.GetRequiredService<IContainerService>(); // 添加容器服务依赖
        var containerEngineFactory = services.GetRequiredService<IContainerEngineFactory>();
        
        var command = new ShellCommand(consoleDisplay, interactiveSelection, loggingService, directoryManagement, containerService, containerEngineFactory);
        var success = await command.ExecuteAsync(imageName);
        
        if (!success)
        {
            Environment.Exit(1);
        }
    }, shellImageNameArg, shellEngineOption);
    rootCommand.AddCommand(shellCommand);
    
    // 添加 images 命令
    AddImagesCommand(rootCommand, services);
    
    // 添加 custom 命令 (替换原有 config 命令)
    AddCustomCommand(rootCommand, services);
    
    // 添加 templates 命令
    AddTemplatesCommand(rootCommand, services);

    // 添加 discover 命令（已有项目容器配置发现）
    AddDiscoverCommand(rootCommand, services);

    // 添加 doctor 命令
    var doctorEngineOption = new Option<string?>("--engine", "容器引擎: auto、kiri、podman、docker") { Arity = ArgumentArity.ZeroOrOne };
    var doctorCommand = new Command("doctor", "系统诊断检查")
    {
        doctorEngineOption
    };
    doctorCommand.SetHandler(async (string? engine) =>
    {
        if (!await TryConfigureEngine(services, engine))
        {
            Environment.Exit(1);
            return;
        }
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Doctor");
        logger.LogInformation("Doctor command called");
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var systemDetectionService = services.GetRequiredService<ISystemDetectionService>();
        var networkService = services.GetRequiredService<INetworkService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        var directoryManagementService = services.GetRequiredService<IDirectoryManagementService>();
        
        var command = new DoctorCommand(consoleDisplay, systemDetectionService, networkService, loggingService, directoryManagementService);
        var success = await command.ExecuteAsync();
        
        if (!success)
        {
            Environment.Exit(1);
        }
    }, doctorEngineOption);
    rootCommand.AddCommand(doctorCommand);
    
    // 添加 clean 命令
    var cleanEngineOption = new Option<string?>("--engine", "容器引擎: auto、kiri、podman、docker") { Arity = ArgumentArity.ZeroOrOne };
    var cleanDryRunOption = new Option<bool>("--dry-run", "仅显示将要清理的资源，不执行删除");
    var cleanConfigOnlyOption = new Option<bool>("--config-only", "仅删除配置目录，不查询或删除容器和镜像");
    var cleanCommand = new Command("clean", "选择清理 Images 或 Custom 配置")
    {
        cleanEngineOption,
        cleanDryRunOption,
        cleanConfigOnlyOption
    };
    cleanCommand.SetHandler(async (string? engine, bool dryRun, bool configOnly) =>
    {
        if (!await TryConfigureEngine(services, engine))
        {
            Environment.Exit(1);
            return;
        }
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Clean");
        logger.LogInformation("Clean command called");
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var cleaningService = services.GetRequiredService<ICleaningService>();
        var directoryManagement = services.GetRequiredService<IDirectoryManagementService>();
        var resourceCleanupService = services.GetRequiredService<IResourceCleanupService>();
        var loggingService = services.GetRequiredService<ILoggingService>();

        var command = new CleanCommand(consoleDisplay, interactiveSelection, cleaningService, directoryManagement, resourceCleanupService, loggingService);
        var success = await command.ExecuteAsync(dryRun, configOnly);
        
        if (!success)
        {
            Environment.Exit(1);
        }
    }, cleanEngineOption, cleanDryRunOption, cleanConfigOnlyOption);
    rootCommand.AddCommand(cleanCommand);
    
    // 添加 install 命令
    var installComponentArg = new Argument<string>("component") { Description = "要安装的组件: kiri、podman、docker 或 auto" };
    var installYesOption = new Option<bool>("--yes") { Description = "跳过安装确认，适用于 AI/CI" };
    var installNonInteractiveOption = new Option<bool>("--no-interactive") { Description = "禁止交互，不满足条件时立即失败" };
    var installCommand = new Command("install", "安装系统组件")
    {
        installComponentArg,
        installYesOption,
        installNonInteractiveOption
    };
    installCommand.SetHandler(async (string component, bool yes, bool noInteractive) =>
    {
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Install");
        logger.LogInformation("Install command called with component: {Component}", component);
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var containerEngineManagement = services.GetRequiredService<IContainerEngineManagementService>();
        var interactionPolicy = services.GetRequiredService<IUserInteractionPolicy>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        
        var command = new InstallCommand(consoleDisplay, containerEngineManagement, interactionPolicy, loggingService);
        var success = await command.ExecuteAsync(component, yes, noInteractive);
        
        if (!success)
        {
            Environment.Exit(1);
        }
    }, installComponentArg, installYesOption, installNonInteractiveOption);
    rootCommand.AddCommand(installCommand);

    // 添加 registry 命令
    var registryCommand = new Command("registry", "测试和配置国内容器镜像源");

    var registryTestCommand = new Command("test", "测试国内镜像源");
    registryTestCommand.SetHandler(async () =>
    {
        var command = new RegistryCommand(
            services.GetRequiredService<IConsoleDisplay>(),
            services.GetRequiredService<IRegistryMirrorService>(),
            services.GetRequiredService<IConfigurationService>(),
            services.GetRequiredService<IInteractiveSelectionService>(),
            services.GetRequiredService<IUserInteractionPolicy>(),
            services.GetRequiredService<ILoggingService>());
        if (!await command.ExecuteTestAsync())
        {
            Environment.Exit(1);
        }
    });
    registryCommand.AddCommand(registryTestCommand);

    var registryStatusCommand = new Command("status", "显示当前镜像源配置");
    registryStatusCommand.SetHandler(async () =>
    {
        var command = new RegistryCommand(
            services.GetRequiredService<IConsoleDisplay>(),
            services.GetRequiredService<IRegistryMirrorService>(),
            services.GetRequiredService<IConfigurationService>(),
            services.GetRequiredService<IInteractiveSelectionService>(),
            services.GetRequiredService<IUserInteractionPolicy>(),
            services.GetRequiredService<ILoggingService>());
        if (!await command.ExecuteStatusAsync())
        {
            Environment.Exit(1);
        }
    });
    registryCommand.AddCommand(registryStatusCommand);

    var registryMirrorArg = new Argument<string?>("mirror") { Description = "首选镜像源 (可选)", Arity = ArgumentArity.ZeroOrOne };
    var registryYesOption = new Option<bool>("--yes") { Description = "自动选择最快可用源并跳过确认" };
    var registryNonInteractiveOption = new Option<bool>("--no-interactive") { Description = "禁止交互" };
    var registryConfigureCommand = new Command("configure", "配置项目镜像源")
    {
        registryMirrorArg,
        registryYesOption,
        registryNonInteractiveOption
    };
    registryConfigureCommand.SetHandler(async (string? mirror, bool yes, bool noInteractive) =>
    {
        var command = new RegistryCommand(
            services.GetRequiredService<IConsoleDisplay>(),
            services.GetRequiredService<IRegistryMirrorService>(),
            services.GetRequiredService<IConfigurationService>(),
            services.GetRequiredService<IInteractiveSelectionService>(),
            services.GetRequiredService<IUserInteractionPolicy>(),
            services.GetRequiredService<ILoggingService>());
        if (!await command.ExecuteConfigureAsync(mirror, yes, noInteractive))
        {
            Environment.Exit(1);
        }
    }, registryMirrorArg, registryYesOption, registryNonInteractiveOption);
    registryCommand.AddCommand(registryConfigureCommand);
    rootCommand.AddCommand(registryCommand);
    
    // 添加 ps 命令
    var psAllOption = new Option<bool>(["-a", "--all"], "显示所有容器状态（包括未创建）");
    var psEnvOption = new Option<string?>(["--env"], "按环境类型过滤") { Arity = ArgumentArity.ZeroOrOne };
    var psEngineOption = new Option<string?>("--engine", "容器引擎: auto、kiri、podman、docker") { Arity = ArgumentArity.ZeroOrOne };
    var psCommand = new Command("ps", "列出容器状态")
    {
        psAllOption,
        psEnvOption,
        psEngineOption
    };
    psCommand.SetHandler(async (bool showAll, string? envFilter, string? engine) =>
    {
        if (!await TryConfigureEngine(services, engine))
        {
            Environment.Exit(1);
            return;
        }
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Ps");
        logger.LogInformation("Ps command called with showAll: {ShowAll}, envFilter: {EnvFilter}", 
            showAll, envFilter ?? "none");
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var directoryManagement = services.GetRequiredService<IDirectoryManagementService>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        
        var containerEngineFactory = services.GetRequiredService<IContainerEngineFactory>();
        var command = new PsCommand(consoleDisplay, directoryManagement, interactiveSelection, loggingService, containerEngineFactory);
        var success = await command.ExecuteAsync(showAll, envFilter);
        
        if (!success)
        {
            Environment.Exit(1);
        }
    }, psAllOption, psEnvOption, psEngineOption);
    rootCommand.AddCommand(psCommand);
    
    // 添加 rm 命令
    var rmContainerNameArg = new Argument<string?>("container-name") { Description = "容器名称 (可选)", Arity = ArgumentArity.ZeroOrOne };
    var rmForceOption = new Option<bool>(["-f", "--force"], "强制删除（无需确认）");
    var rmRemoveImageOption = new Option<bool>("--remove-image", "容器删除成功后同时删除关联镜像");
    var rmAllOption = new Option<bool>(["--all"], "删除所有已停止的 Deck 容器");
    var rmEngineOption = new Option<string?>("--engine", "容器引擎: auto、kiri、podman、docker") { Arity = ArgumentArity.ZeroOrOne };
    var rmCommand = new Command("rm", "删除容器")
    {
        rmContainerNameArg,
        rmForceOption,
        rmRemoveImageOption,
        rmAllOption,
        rmEngineOption
    };
    rmCommand.SetHandler(async (string? containerName, bool force, bool removeImage, bool all, string? engine) =>
    {
        if (!await TryConfigureEngine(services, engine))
        {
            Environment.Exit(1);
            return;
        }
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Rm");
        logger.LogInformation("Rm command called with container: {Container}, force: {Force}, removeImage: {RemoveImage}, all: {All}",
            containerName ?? "interactive", force, removeImage, all);
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var directoryManagement = services.GetRequiredService<IDirectoryManagementService>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        
        var containerEngineFactory = services.GetRequiredService<IContainerEngineFactory>();
        var processRunner = services.GetRequiredService<IProcessRunner>();
        var command = new RmCommand(consoleDisplay, directoryManagement, interactiveSelection, loggingService, containerEngineFactory, processRunner);
        var success = await command.ExecuteAsync(containerName, force, all, removeImage);
        
        if (!success)
        {
            Environment.Exit(1);
        }
    }, rmContainerNameArg, rmForceOption, rmRemoveImageOption, rmAllOption, rmEngineOption);
    rootCommand.AddCommand(rmCommand);
}

static void AddImagesCommand(RootCommand rootCommand, IServiceProvider services)
{
    var imagesCommand = new Command("images", "镜像管理命令");

    // images create 子命令：只从 Custom 生成锁定快照，不构建、不启动。
    // 桌面画布由此实现「先生成快照，再决定何时构建启动」的分步流程。
    var imagesCreateNameArg = new Argument<string>("custom-name") { Description = "Custom 配置名称" };
    var imagesCreateEngineOption = new Option<string?>("--engine", "记录到快照的容器引擎") { Arity = ArgumentArity.ZeroOrOne };
    var imagesCreateJsonOption = new Option<bool>("--json", "以 JSON 输出结果");
    var createImageCommand = new Command("create", "从 Custom 生成 images 配置快照（不构建不启动）")
    {
        imagesCreateNameArg, imagesCreateEngineOption, imagesCreateJsonOption
    };
    createImageCommand.SetHandler(async (string customName, string? engine, bool json) =>
    {
        var display = services.GetRequiredService<IConsoleDisplay>();
        var directory = services.GetRequiredService<IDirectoryManagementService>();
        var customDir = directory.GetCustomConfigPath(customName);
        if (!Directory.Exists(customDir))
        {
            display.ShowError($"Custom 配置不存在: {customDir}");
            Environment.Exit(1);
            return;
        }
        var imageName = directory.GenerateImageName(customName);
        var imageDir = directory.GetImageDirectory(imageName);
        if (Directory.Exists(imageDir))
        {
            display.ShowInfo($"images 快照已存在: {imageName}（复用，不覆盖）");
            var existing = await directory.GetImageMetadataAsync(imageName);
            if (json && existing != null)
                PrintJson(existing, DeckJsonSerializerContext.Default.ImageMetadata);
            else if (!json)
                display.ShowInfo($"路径: {imageDir}");
            return;
        }

        var createdDir = await directory.CreateImageFromCustomAsync(imageName, customDir);
        var metadata = await directory.GetImageMetadataAsync(imageName) ?? new ImageMetadata();
        metadata.ImageName = imageName;
        metadata.CreatedAt = DateTime.UtcNow;
        metadata.CreatedBy = "deck";
        metadata.SourceConfig = customDir;
        metadata.ProjectRoot = Path.GetFullPath(Directory.GetCurrentDirectory());
        metadata.BuildStatus = BuildStatus.Prepared;
        if (!string.IsNullOrWhiteSpace(engine)) metadata.Engine = engine.Trim().ToLowerInvariant();
        await directory.SaveImageMetadataAsync(metadata);

        if (json) PrintJson(metadata, DeckJsonSerializerContext.Default.ImageMetadata);
        else
        {
            display.ShowSuccess($"已生成 images 配置快照: {imageName}");
            display.ShowInfo($"路径: {createdDir}");
            display.ShowInfo("💡 使用 'deck start --target image:" + imageName + "' 构建并启动容器");
        }
    }, imagesCreateNameArg, imagesCreateEngineOption, imagesCreateJsonOption);
    imagesCommand.AddCommand(createImageCommand);

    // images import 子命令：把项目根目录已有的 Dockerfile/compose/.env 导入为 images 快照。
    // 面向「已有容器配置、想直接用 Deck」的用户，无需先从模板派生 Custom。
    var imagesImportNameArg = new Argument<string>("image-name") { Description = "导入后的快照名称" };
    var imagesImportFromOption = new Option<string?>(["--from", "-f"], "源目录，缺省为当前项目根目录") { Arity = ArgumentArity.ZeroOrOne };
    var imagesImportEngineOption = new Option<string?>("--engine", "记录到快照的容器引擎") { Arity = ArgumentArity.ZeroOrOne };
    var imagesImportJsonOption = new Option<bool>("--json", "以 JSON 输出结果");
    var importImageCommand = new Command("import", "从已有 Dockerfile/compose 导入 images 快照")
    {
        imagesImportNameArg, imagesImportFromOption, imagesImportEngineOption, imagesImportJsonOption
    };
    importImageCommand.SetHandler(async (string imageName, string? from, string? engine, bool json) =>
    {
        var display = services.GetRequiredService<IConsoleDisplay>();
        var directory = services.GetRequiredService<IDirectoryManagementService>();
        var source = Path.GetFullPath(from ?? Directory.GetCurrentDirectory());
        var required = new[] { "Dockerfile", "compose.yaml", ".env" };
        var missing = required.Where(file => !File.Exists(Path.Combine(source, file))).ToList();
        if (missing.Count > 0)
        {
            var message = $"源目录缺少必需文件: {string.Join(", ", missing)}（位于 {source}）";
            display.ShowError(message);
            if (json) Console.WriteLine("{\"success\":false,\"error\":" + System.Text.Json.JsonSerializer.Serialize(message) + "}");
            Environment.Exit(1);
            return;
        }
        var imageDir = directory.GetImageDirectory(imageName);
        if (Directory.Exists(imageDir))
        {
            var message = $"images 快照已存在: {imageName}（未覆盖，请先清理）";
            display.ShowError(message);
            if (json) Console.WriteLine("{\"success\":false,\"error\":" + System.Text.Json.JsonSerializer.Serialize(message) + "}");
            Environment.Exit(1);
            return;
        }
        Directory.CreateDirectory(imageDir);
        foreach (var file in required)
            File.Copy(Path.Combine(source, file), Path.Combine(imageDir, file), overwrite: false);

        var metadata = new ImageMetadata
        {
            ImageName = imageName,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "deck",
            SourceConfig = source,
            ProjectRoot = Path.GetFullPath(Directory.GetCurrentDirectory()),
            BuildStatus = BuildStatus.Prepared,
            Engine = string.IsNullOrWhiteSpace(engine) ? null : engine.Trim().ToLowerInvariant(),
        };
        await directory.SaveImageMetadataAsync(metadata);
        if (json) PrintJson(metadata, DeckJsonSerializerContext.Default.ImageMetadata);
        else
        {
            display.ShowSuccess($"已导入 images 快照: {imageName}");
            display.ShowInfo($"来源: {source}");
            display.ShowInfo($"💡 使用 'deck start --target image:{imageName}' 构建并启动容器");
        }
    }, imagesImportNameArg, imagesImportFromOption, imagesImportEngineOption, imagesImportJsonOption);
    imagesCommand.AddCommand(importImageCommand);

    // images migrate 子命令：把历史 .deck-metadata（旧 JSON / KEY=VALUE）就地升级为规范格式。
    // 只动元数据文件，不触碰配置快照内容；失败项逐个列出，不静默跳过。
    var imagesMigrateDryRunOption = new Option<bool>("--dry-run", "仅报告需要迁移的快照，不写文件");
    var imagesMigrateJsonOption = new Option<bool>("--json", "以 JSON 输出结果");
    var migrateMetadataCommand = new Command("migrate", "将 images 元数据升级为规范格式")
    {
        imagesMigrateDryRunOption, imagesMigrateJsonOption
    };
    migrateMetadataCommand.SetHandler(async (bool dryRun, bool json) =>
    {
        var display = services.GetRequiredService<IConsoleDisplay>();
        var directory = services.GetRequiredService<IDirectoryManagementService>();
        var imagesRoot = directory.GetImagesRootDirectory();
        var result = new MetadataMigrationResult { DryRun = dryRun };

        if (Directory.Exists(imagesRoot))
        {
            foreach (var imageDir in Directory.EnumerateDirectories(imagesRoot).OrderBy(path => path))
            {
                var metadataPath = Path.Combine(imageDir, ".deck-metadata");
                if (!File.Exists(metadataPath)) continue;

                var text = await File.ReadAllTextAsync(metadataPath);
                var metadata = ImageMetadataFile.Deserialize(text);
                var name = Path.GetFileName(imageDir);

                // 先判解析失败：无法解析的元数据必须计入 Failed 并逐个报错，
                // 不能被 NeedsMigration 的 null 分支静默归入 Skipped。
                if (metadata is null)
                {
                    result.Failed++;
                    result.Names.Add($"{name}:无法解析");
                    continue;
                }

                if (!ImageMetadataFile.NeedsMigration(metadata))
                {
                    result.Skipped++;
                    continue;
                }

                if (!dryRun)
                    await File.WriteAllTextAsync(metadataPath, ImageMetadataFile.Serialize(metadata));

                result.Migrated++;
                result.Names.Add(name);
            }
        }

        if (json)
        {
            PrintJson(result, DeckJsonSerializerContext.Default.MetadataMigrationResult);
            return;
        }

        var verb = dryRun ? "将迁移" : "已迁移";
        if (result.Migrated > 0)
            display.ShowSuccess($"{verb} {result.Migrated} 个快照: {string.Join(", ", result.Names.Where(n => !n.Contains(':')))}");
        else
            display.ShowInfo("没有需要迁移的 images 元数据");
        display.ShowInfo($"已是规范格式: {result.Skipped}，失败: {result.Failed}");
        foreach (var failure in result.Names.Where(n => n.Contains(':')))
            display.ShowError(failure);
    }, imagesMigrateDryRunOption, imagesMigrateJsonOption);
    imagesCommand.AddCommand(migrateMetadataCommand);

    // images list 子命令
    var listCommand = new Command("list", "列出已构建镜像");
    listCommand.SetHandler(async () =>
    {
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Images.List");
        logger.LogInformation("Images list command called");
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var imagesUnifiedService = services.GetRequiredService<IImagesUnifiedService>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        
        var command = new ImagesCommand(consoleDisplay, imagesUnifiedService, interactiveSelection, loggingService);
        var success = await command.ExecuteListAsync();
        
        if (!success)
        {
            Environment.Exit(1);
        }
    });
    imagesCommand.AddCommand(listCommand);
    
    // images clean 子命令
    var imagesCleanKeepOption = new Option<int>(["--keep", "-k"], () => 5, "保留最新镜像数量（必须大于等于 0）");
    var imagesCleanEngineOption = new Option<string?>("--engine", "容器引擎: auto、kiri、podman、docker") { Arity = ArgumentArity.ZeroOrOne };
    var imagesCleanDryRunOption = new Option<bool>("--dry-run", "仅显示将要清理的资源，不执行删除");
    var imagesCleanConfigOnlyOption = new Option<bool>("--config-only", "仅删除配置目录，不查询或删除容器和镜像");
    var imagesCleanNameOption = new Option<string?>("--name", "直接清理指定 Images 配置，无需交互选择");
    var imagesCleanYesOption = new Option<bool>(["--yes", "-y"], "跳过删除确认（必须指定 --name）");
    var cleanCommand = new Command("clean", "清理旧镜像")
    {
        imagesCleanKeepOption,
        imagesCleanEngineOption,
        imagesCleanDryRunOption,
        imagesCleanConfigOnlyOption,
        imagesCleanNameOption,
        imagesCleanYesOption
    };
    cleanCommand.SetHandler(async (int keepCount, string? engine, bool dryRun, bool configOnly, string? resourceName, bool assumeYes) =>
    {
        if (keepCount < 0)
        {
            services.GetRequiredService<IConsoleDisplay>().ShowError("--keep 必须大于等于 0");
            Environment.Exit(1);
            return;
        }

        if (assumeYes && string.IsNullOrWhiteSpace(resourceName))
        {
            services.GetRequiredService<IConsoleDisplay>().ShowError("--yes 必须与 --name 同时使用");
            Environment.Exit(1);
            return;
        }

        if (!await TryConfigureEngine(services, engine))
        {
            Environment.Exit(1);
            return;
        }
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Images.Clean");
        logger.LogInformation("Images clean command called with keep-count: {KeepCount}", keepCount);
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var imagesUnifiedService = services.GetRequiredService<IImagesUnifiedService>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        
        var command = new ImagesCommand(consoleDisplay, imagesUnifiedService, interactiveSelection, loggingService);
        var success = await command.ExecuteCleanAsync(keepCount, dryRun, configOnly, resourceName, assumeYes);
        
        if (!success)
        {
            Environment.Exit(1);
        }
    }, imagesCleanKeepOption, imagesCleanEngineOption, imagesCleanDryRunOption, imagesCleanConfigOnlyOption, imagesCleanNameOption, imagesCleanYesOption);
    imagesCommand.AddCommand(cleanCommand);
    
    // images info 子命令
    var imagesInfoImageNameArg = new Argument<string?>("image-name") { Description = "镜像名称 (可选)", Arity = ArgumentArity.ZeroOrOne };
    var infoCommand = new Command("info", "显示镜像详细信息")
    {
        imagesInfoImageNameArg
    };
    infoCommand.SetHandler(async (string? imageName) =>
    {
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Images.Info");
        logger.LogInformation("Images info command called with image-name: {ImageName}", imageName ?? "interactive-select");
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var imagesUnifiedService = services.GetRequiredService<IImagesUnifiedService>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        
        var command = new ImagesCommand(consoleDisplay, imagesUnifiedService, interactiveSelection, loggingService);
        var success = await command.ExecuteInfoAsync(imageName);
        
        if (!success)
        {
            Environment.Exit(1);
        }
    }, imagesInfoImageNameArg);
    imagesCommand.AddCommand(infoCommand);
    
    // images help 子命令
    var helpCommand = new Command("help", "显示镜像权限帮助");
    helpCommand.SetHandler(async () =>
    {
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Images.Help");
        logger.LogInformation("Images help command called");
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var imagesUnifiedService = services.GetRequiredService<IImagesUnifiedService>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        
        var command = new ImagesCommand(consoleDisplay, imagesUnifiedService, interactiveSelection, loggingService);
        var success = await command.ExecuteHelpAsync();
        
        if (!success)
        {
            Environment.Exit(1);
        }
    });
    imagesCommand.AddCommand(helpCommand);
    
    rootCommand.AddCommand(imagesCommand);
}

static void AddCustomCommand(RootCommand rootCommand, IServiceProvider services)
{
    var customCommand = new Command("custom", "自定义配置管理命令");
    
    // custom list 子命令
    var listCommand = new Command("list", "列出用户自定义配置");
    listCommand.SetHandler(async () =>
    {
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Custom.List");
        logger.LogInformation("Custom list command called");
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var directoryManagement = services.GetRequiredService<IDirectoryManagementService>();
        var fileSystem = services.GetRequiredService<IFileSystemService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        
        var command = new CustomCommand(consoleDisplay, interactiveSelection, directoryManagement, fileSystem, loggingService);
        var success = await command.ExecuteListAsync();
        
        if (!success)
        {
            Environment.Exit(1);
        }
    });
    customCommand.AddCommand(listCommand);
    
    // custom create 子命令
    var customCreateConfigNameArg = new Argument<string?>("config-name") { Description = "配置名称 (可选)", Arity = ArgumentArity.ZeroOrOne };
    var customCreateEnvTypeArg = new Argument<string?>("env-type") { Description = "环境类型 (可选)", Arity = ArgumentArity.ZeroOrOne };
    var createCommand = new Command("create", "创建新的自定义配置")
    {
        customCreateConfigNameArg,
        customCreateEnvTypeArg
    };
    createCommand.SetHandler(async (string? configName, string? envType) =>
    {
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Custom.Create");
        logger.LogInformation("Custom create command called with config-name: {ConfigName}, env-type: {EnvType}", 
            configName ?? "interactive-input", envType ?? "interactive-select");
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var directoryManagement = services.GetRequiredService<IDirectoryManagementService>();
        var fileSystem = services.GetRequiredService<IFileSystemService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        
        var command = new CustomCommand(consoleDisplay, interactiveSelection, directoryManagement, fileSystem, loggingService);
        var success = await command.ExecuteCreateAsync(configName, envType);
        
        if (!success)
        {
            Environment.Exit(1);
        }
    }, customCreateConfigNameArg, customCreateEnvTypeArg);
    customCommand.AddCommand(createCommand);

    // custom init 子命令 - 不依赖模板直接创建配置
    var customInitNameArg = new Argument<string?>("config-name") { Description = "配置名称 (可选)", Arity = ArgumentArity.ZeroOrOne };
    var initCommand = new Command("init", "不使用模板，直接创建自定义配置")
    {
        customInitNameArg
    };
    initCommand.SetHandler(async (string? configName) =>
    {
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Custom.Init");
        logger.LogInformation("Custom init command called with config-name: {ConfigName}", configName ?? "interactive-input");

        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var directoryManagement = services.GetRequiredService<IDirectoryManagementService>();
        var fileSystem = services.GetRequiredService<IFileSystemService>();
        var loggingService = services.GetRequiredService<ILoggingService>();

        var command = new CustomCommand(consoleDisplay, interactiveSelection, directoryManagement, fileSystem, loggingService);
        var success = await command.ExecuteInitAsync(configName);

        if (!success)
        {
            Environment.Exit(1);
        }
    }, customInitNameArg);
    customCommand.AddCommand(initCommand);

    // custom lineage 子命令 - 只读展示 custom 与上游的一致性（内容哈希）
    var lineageJsonOption = new Option<bool>("--json", "以 JSON 输出，供桌面端消费");
    var lineageProjectOption = new Option<string?>("--project", "项目根目录，缺省为当前目录");
    var lineageNameArg = new Argument<string?>("config-name") { Description = "配置名称（可选，缺省全部）", Arity = ArgumentArity.ZeroOrOne };
    var lineageCommand = new Command("lineage", "查看 custom 与上游模板的一致性")
    {
        lineageJsonOption, lineageProjectOption, lineageNameArg,
    };
    lineageCommand.SetHandler(async (bool json, string? project, string? name) =>
    {
        var service = services.GetRequiredService<ICustomLineageService>();
        var root = Path.GetFullPath(project ?? Directory.GetCurrentDirectory());
        if (!string.IsNullOrWhiteSpace(name))
        {
            var status = await service.GetStatusAsync(root, name.Trim(), CancellationToken.None);
            if (json) PrintJson(status, DeckJsonSerializerContext.Default.CustomLineageStatus);
            else
            {
                var display = services.GetRequiredService<IConsoleDisplay>();
                display.ShowInfo($"{status.CustomName}: {status.Label}");
                if (!string.IsNullOrEmpty(status.Source?.Template))
                    display.ShowInfo($"  来源模板: {status.Source.Template} · 仓库: {status.Source.Repository}");
            }
            return;
        }

        var report = await service.GetReportAsync(root, CancellationToken.None);
        if (json) PrintJson(report, DeckJsonSerializerContext.Default.CustomLineageReport);
        else
        {
            var display = services.GetRequiredService<IConsoleDisplay>();
            display.ShowInfo($"项目: {report.ProjectRoot} · custom 数: {report.Customs.Count}");
            foreach (var item in report.Customs)
            {
                display.ShowInfo($"  {item.CustomName}: {item.Label}");
                if (!string.IsNullOrEmpty(item.Source?.Template))
                    display.ShowInfo($"    来源 {item.Source.Template} · {item.Source.SourceHash[..Math.Min(12, item.Source.SourceHash.Length)]}");
            }
        }
    }, lineageJsonOption, lineageProjectOption, lineageNameArg);
    customCommand.AddCommand(lineageCommand);

    // custom edit 子命令
    var customEditConfigNameArg = new Argument<string?>("config-name") { Description = "配置名称 (可选)", Arity = ArgumentArity.ZeroOrOne };
    var customEditOpenOption = new Option<bool>(["--open"], "使用系统默认程序打开配置文件");
    var editCommand = new Command("edit", "显示或打开自定义配置")
    {
        customEditConfigNameArg,
        customEditOpenOption
    };
    editCommand.SetHandler(async (string? configName, bool open) =>
    {
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Custom.Edit");
        logger.LogInformation("Custom edit command called with config-name: {ConfigName}", configName ?? "interactive-select");
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var directoryManagement = services.GetRequiredService<IDirectoryManagementService>();
        var fileSystem = services.GetRequiredService<IFileSystemService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        
        var command = new CustomCommand(consoleDisplay, interactiveSelection, directoryManagement, fileSystem, loggingService);
        var success = await command.ExecuteEditAsync(configName, open);
        
        if (!success)
        {
            Environment.Exit(1);
        }
    }, customEditConfigNameArg, customEditOpenOption);
    customCommand.AddCommand(editCommand);
    
    // custom clean 子命令
    var customCleanConfigNameArg = new Argument<string?>("config-name") { Description = "配置名称 (可选)", Arity = ArgumentArity.ZeroOrOne };
    // custom import：把项目根目录已有的 Dockerfile/compose/.env 导入为可编辑 Custom。
    // 用于「用户已有容器配置，想用 Deck 管理」的接管流程：根目录配置 → custom → images → 容器。
    var customImportNameArg = new Argument<string>("config-name") { Description = "导入后的 Custom 名称" };
    var customImportFromOption = new Option<string?>(["--from", "-f"], "源目录，缺省为当前项目根目录") { Arity = ArgumentArity.ZeroOrOne };
    var customImportJsonOption = new Option<bool>("--json", "以 JSON 输出结果");
    var customImportCommand = new Command("import", "从项目根目录已有配置导入为 Custom")
    {
        customImportNameArg, customImportFromOption, customImportJsonOption
    };
    customImportCommand.SetHandler(async (string configName, string? from, bool json) =>
    {
        var display = services.GetRequiredService<IConsoleDisplay>();
        var directory = services.GetRequiredService<IDirectoryManagementService>();
        var lineage = services.GetRequiredService<ICustomLineageService>();
        var source = Path.GetFullPath(from ?? Directory.GetCurrentDirectory());
        var groups = Deck.Core.Models.ConfigDiscovery.Discover(source);
        if (groups.Count == 0)
        {
            display.ShowError($"源目录未发现 compose 配置（支持 {string.Join(", ", Deck.Core.Models.ConfigDiscovery.ComposeFileNames)}），位于 {source}");
            if (json) Console.WriteLine("{\"success\":false}");
            Environment.Exit(1);
            return;
        }
        var customDir = directory.GetCustomConfigPath(configName);
        if (Directory.Exists(customDir))
        {
            display.ShowError($"Custom 已存在: {customDir}");
            if (json) Console.WriteLine("{\"success\":false}");
            Environment.Exit(1);
            return;
        }
        // 标准化复制：compose/Dockerfile 变体统一命名为 Deck 下游依赖的标准名。
        var copied = Deck.Core.Models.ConfigDiscovery.CopyStandardized(source, customDir);
        await lineage.WriteSourceAsync(customDir, new CustomSourceInfo
        {
            Template = string.Empty,
            Repository = string.Empty,
            // 来源哈希取外部源目录（标准化前），副本基线单独记录——
            // 否则 docker-compose.yml → compose.yaml 的改名会被误判为"外部已更新"。
            SourceHash = lineage.ComputeDirectoryHash(source),
            LocalBaselineHash = lineage.ComputeDirectoryHash(customDir),
            CreatedAt = DateTimeOffset.UtcNow.ToString("o"),
            // 锚定来源：此后 custom lineage 会持续比对原目录与副本的差异。
            OriginPath = source,
            OriginKind = "external",
        });
        display.ShowSuccess($"已导入 Custom: {configName}");
        display.ShowInfo($"来源: {source}");
        display.ShowInfo($"已复制并标准化: {string.Join(", ", copied)}");
        display.ShowInfo($"💡 使用 'deck custom lineage' 跟踪与外部来源的差异；'deck custom sync' 处理差异");
        if (json) Console.WriteLine("{\"success\":true}");
    }, customImportNameArg, customImportFromOption, customImportJsonOption);
    customCommand.AddCommand(customImportCommand);

    var customCleanYesOption = new Option<bool>(["--yes", "-y"], "跳过删除确认");
    var cleanCommand = new Command("clean", "清理自定义配置")
    {
        customCleanConfigNameArg,
        customCleanYesOption
    };
    cleanCommand.SetHandler(async (string? configName, bool assumeYes) =>
    {
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Custom.Clean");
        logger.LogInformation("Custom clean command called with config-name: {ConfigName}", configName ?? "interactive-select");
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var directoryManagement = services.GetRequiredService<IDirectoryManagementService>();
        var fileSystem = services.GetRequiredService<IFileSystemService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        
        var command = new CustomCommand(consoleDisplay, interactiveSelection, directoryManagement, fileSystem, loggingService);
        var success = await command.ExecuteCleanAsync(configName, assumeYes);
        
        if (!success)
        {
            Environment.Exit(1);
        }
    }, customCleanConfigNameArg, customCleanYesOption);
    customCommand.AddCommand(cleanCommand);

    // custom sync：处理外部来源与 Deck 副本的差异（显式决策，带备份）。
    var syncNameArg = new Argument<string>("config-name") { Description = "配置名称" };
    var syncStrategyOption = new Option<string>("--strategy")
    {
        Description = "差异处理策略：from-origin（用外部源更新副本）/ to-origin（把副本回写外部源）/ keep-local（仅记录当前副本为新基线）",
        IsRequired = true,
    };
    var syncProjectOption = new Option<string?>("--project", "项目根目录，缺省为当前目录");
    var syncJsonOption = new Option<bool>("--json", "以 JSON 输出");
    var syncCommand = new Command("sync", "处理外部来源与 Deck 副本的差异")
    {
        syncNameArg, syncStrategyOption, syncProjectOption, syncJsonOption,
    };
    syncCommand.SetHandler(async (string configName, string strategy, string? project, bool json) =>
    {
        var display = services.GetRequiredService<IConsoleDisplay>();
        var lineage = services.GetRequiredService<ICustomLineageService>();
        var root = Path.GetFullPath(project ?? Directory.GetCurrentDirectory());
        var customDir = Path.Combine(root, ".deck", "custom", configName.Trim());
        if (!Directory.Exists(customDir))
        {
            display.ShowError($"Custom 不存在: {configName}");
            if (json) Console.WriteLine("{\"success\":false,\"error\":\"custom-not-found\"}");
            Environment.Exit(1);
            return;
        }
        var info = await lineage.ReadSourceAsync(customDir);
        if (info == null || string.IsNullOrEmpty(info.OriginPath))
        {
            display.ShowError("该 Custom 没有外部来源，无需同步。");
            if (json) Console.WriteLine("{\"success\":false,\"error\":\"no-origin\"}");
            Environment.Exit(1);
            return;
        }
        if (strategy is not ("from-origin" or "to-origin" or "keep-local"))
        {
            display.ShowError("无效策略，仅支持 from-origin / to-origin / keep-local");
            if (json) Console.WriteLine("{\"success\":false,\"error\":\"invalid-strategy\"}");
            Environment.Exit(1);
            return;
        }

        var backup = Path.Combine(customDir, $".backup-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}");
        try
        {
            switch (strategy)
            {
                case "from-origin":
                    if (!Directory.Exists(info.OriginPath)) throw new DirectoryNotFoundException($"外部来源不存在: {info.OriginPath}");
                    Directory.CreateDirectory(backup);
                    foreach (var file in Directory.GetFiles(customDir)) File.Copy(file, Path.Combine(backup, Path.GetFileName(file)), true);
                    Deck.Core.Models.ConfigDiscovery.CopyStandardized(info.OriginPath, customDir);
                    info.SourceHash = lineage.ComputeDirectoryHash(info.OriginPath);
                    info.LocalBaselineHash = lineage.ComputeDirectoryHash(customDir);
                    info.CreatedAt = DateTimeOffset.UtcNow.ToString("o");
                    await lineage.WriteSourceAsync(customDir, info);
                    break;
                case "to-origin":
                    if (!Directory.Exists(info.OriginPath)) throw new DirectoryNotFoundException($"外部来源不存在: {info.OriginPath}");
                    Directory.CreateDirectory(backup);
                    foreach (var file in Directory.GetFiles(info.OriginPath)) File.Copy(file, Path.Combine(backup, Path.GetFileName(file)), true);
                    Deck.Core.Models.ConfigDiscovery.CopyStandardized(customDir, info.OriginPath);
                    info.SourceHash = lineage.ComputeDirectoryHash(info.OriginPath);
                    info.LocalBaselineHash = lineage.ComputeDirectoryHash(customDir);
                    info.CreatedAt = DateTimeOffset.UtcNow.ToString("o");
                    await lineage.WriteSourceAsync(customDir, info);
                    break;
                case "keep-local":
                    // 接受当前副本为新基线，同时把外部源当前状态记为新来源基线（不修改任何文件）。
                    if (Directory.Exists(info.OriginPath)) info.SourceHash = lineage.ComputeDirectoryHash(info.OriginPath);
                    info.LocalBaselineHash = lineage.ComputeDirectoryHash(customDir);
                    info.CreatedAt = DateTimeOffset.UtcNow.ToString("o");
                    await lineage.WriteSourceAsync(customDir, info);
                    break;
            }
            display.ShowSuccess($"已按策略 {strategy} 处理差异；备份位于 {backup}");
            if (json) Console.WriteLine($"{{\"success\":true,\"strategy\":\"{strategy}\",\"backup\":\"{backup.Replace("\\", "\\\\")}\"}}");
        }
        catch (Exception ex)
        {
            display.ShowError($"同步失败：{ex.Message}");
            if (json) Console.WriteLine("{\"success\":false,\"error\":\"sync-failed\"}");
            Environment.Exit(1);
        }
    }, syncNameArg, syncStrategyOption, syncProjectOption, syncJsonOption);
    customCommand.AddCommand(syncCommand);

    rootCommand.AddCommand(customCommand);
}

/// <summary>deck discover：只读扫描目录下的已有容器配置，供桌面端"发现并纳入"使用。</summary>
static void AddDiscoverCommand(RootCommand rootCommand, IServiceProvider services)
{
    var discoverRootOption = new Option<string>(["--root", "-r"], "要扫描的根目录，缺省为当前目录") { IsRequired = true };
    var discoverDeepOption = new Option<bool>("--deep", "同时扫描常见配置子目录（docker/deploy/dev 等）");
    var discoverJsonOption = new Option<bool>("--json", "以 JSON 输出");
    var discoverCommand = new Command("discover", "发现目录下已有的容器配置（只读）")
    {
        discoverRootOption, discoverDeepOption, discoverJsonOption,
    };
    discoverCommand.SetHandler((string root, bool deep, bool json) =>
    {
        var groups = Deck.Core.Models.ConfigDiscovery.Discover(root, deep);
        if (json)
        {
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(groups, DeckJsonSerializerContext.Default.ListDiscoveredConfig));
        }
        else
        {
            var display = services.GetRequiredService<IConsoleDisplay>();
            if (groups.Count == 0) display.ShowInfo($"未在 {root} 发现容器配置。");
            foreach (var g in groups)
                display.ShowInfo($"[{g.Completeness}] {g.Directory} · {string.Join(", ", g.Files)}");
        }
    }, discoverRootOption, discoverDeepOption, discoverJsonOption);
    rootCommand.AddCommand(discoverCommand);
}

static void AddTemplatesCommand(RootCommand rootCommand, IServiceProvider services)
{
    var templatesCommand = new Command("templates", "模板管理命令");
    
    // templates list 子命令
    var listCommand = new Command("list", "列出可用模板");
    listCommand.SetHandler(async () =>
    {
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Templates.List");
        logger.LogInformation("Templates list command called");
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var directoryManagement = services.GetRequiredService<IDirectoryManagementService>();
        var configurationService = services.GetRequiredService<IConfigurationService>();
        var networkService = services.GetRequiredService<INetworkService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        var remoteTemplatesService = services.GetRequiredService<IRemoteTemplatesService>();
        
        var command = new TemplatesCommand(consoleDisplay, interactiveSelection, directoryManagement, configurationService, networkService, loggingService, remoteTemplatesService);
        var success = await command.ExecuteListAsync();
        
        if (!success)
        {
            Environment.Exit(1);
        }
    });
    templatesCommand.AddCommand(listCommand);
    
    // templates update 子命令
    var updateCommand = new Command("update", "更新远程模板");
    updateCommand.SetHandler(async () =>
    {
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Templates.Update");
        logger.LogInformation("Templates update command called");
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var directoryManagement = services.GetRequiredService<IDirectoryManagementService>();
        var configurationService = services.GetRequiredService<IConfigurationService>();
        var networkService = services.GetRequiredService<INetworkService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        var remoteTemplatesService = services.GetRequiredService<IRemoteTemplatesService>();
        
        var command = new TemplatesCommand(consoleDisplay, interactiveSelection, directoryManagement, configurationService, networkService, loggingService, remoteTemplatesService);
        var success = await command.ExecuteUpdateAsync();
        
        if (!success)
        {
            Environment.Exit(1);
        }
    });
    templatesCommand.AddCommand(updateCommand);
    
    // templates config 子命令
    var configCommand = new Command("config", "显示模板配置");
    configCommand.SetHandler(async () =>
    {
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Templates.Config");
        logger.LogInformation("Templates config command called");
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var directoryManagement = services.GetRequiredService<IDirectoryManagementService>();
        var configurationService = services.GetRequiredService<IConfigurationService>();
        var networkService = services.GetRequiredService<INetworkService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        var remoteTemplatesService = services.GetRequiredService<IRemoteTemplatesService>();
        
        var command = new TemplatesCommand(consoleDisplay, interactiveSelection, directoryManagement, configurationService, networkService, loggingService, remoteTemplatesService);
        var success = await command.ExecuteConfigAsync();
        
        if (!success)
        {
            Environment.Exit(1);
        }
    });
    templatesCommand.AddCommand(configCommand);
    
    // templates sync 子命令
    var syncCommand = new Command("sync", "手动同步模板到项目");
    syncCommand.SetHandler(async () =>
    {
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Templates.Sync");
        logger.LogInformation("Templates sync command called");
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var directoryManagement = services.GetRequiredService<IDirectoryManagementService>();
        var configurationService = services.GetRequiredService<IConfigurationService>();
        var networkService = services.GetRequiredService<INetworkService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        var remoteTemplatesService = services.GetRequiredService<IRemoteTemplatesService>();
        
        var command = new TemplatesCommand(consoleDisplay, interactiveSelection, directoryManagement, configurationService, networkService, loggingService, remoteTemplatesService);
        var success = await command.ExecuteSyncAsync();
        
        if (!success)
        {
            Environment.Exit(1);
        }
    });
    templatesCommand.AddCommand(syncCommand);
    
    // templates clean 子命令
    var templatesCleanYesOption = new Option<bool>(["--yes", "-y"], "跳过清理确认");
    var cleanCommand = new Command("clean", "清理本地模板缓存")
    {
        templatesCleanYesOption
    };
    cleanCommand.SetHandler(async (bool assumeYes) =>
    {
        var logger = services.GetRequiredService<ILoggingService>().GetLogger("Deck.Console.Templates.Clean");
        logger.LogInformation("Templates clean command called");
        
        var consoleDisplay = services.GetRequiredService<IConsoleDisplay>();
        var interactiveSelection = services.GetRequiredService<IInteractiveSelectionService>();
        var directoryManagement = services.GetRequiredService<IDirectoryManagementService>();
        var configurationService = services.GetRequiredService<IConfigurationService>();
        var networkService = services.GetRequiredService<INetworkService>();
        var loggingService = services.GetRequiredService<ILoggingService>();
        var remoteTemplatesService = services.GetRequiredService<IRemoteTemplatesService>();
        
        var command = new TemplatesCommand(consoleDisplay, interactiveSelection, directoryManagement, configurationService, networkService, loggingService, remoteTemplatesService);
        var success = await command.ExecuteCleanAsync(assumeYes);
        
        if (!success)
        {
            Environment.Exit(1);
        }
    }, templatesCleanYesOption);
    templatesCommand.AddCommand(cleanCommand);

    // templates adopt：把项目根目录已有的容器配置接管为项目内模板（template 层）。
    // 用于「已有非 Deck 管理的容器配置，想用 Deck 管理」：
    // 根目录配置 → .deck/templates/<name>（managed:false）→ 派生 custom → images → 容器。
    var adoptNameArg = new Argument<string>("template-name") { Description = "接管后的模板名称" };
    var adoptFromOption = new Option<string?>(["--from", "-f"], "源目录，缺省为当前项目根目录") { Arity = ArgumentArity.ZeroOrOne };
    var adoptJsonOption = new Option<bool>("--json", "以 JSON 输出结果");
    var adoptCommand = new Command("adopt", "把项目根目录已有容器配置接管为模板")
    {
        adoptNameArg, adoptFromOption, adoptJsonOption
    };
    adoptCommand.SetHandler(async (string templateName, string? from, bool json) =>
    {
        var display = services.GetRequiredService<IConsoleDisplay>();
        var directory = services.GetRequiredService<IDirectoryManagementService>();
        if (string.IsNullOrWhiteSpace(templateName) || templateName is "." or ".." ||
            templateName.Any(c => !char.IsLetterOrDigit(c) && c is not ('.' or '_' or '-')))
        {
            display.ShowError("模板名称只能包含字母、数字、点、下划线和连字符");
            Environment.Exit(1); return;
        }
        var source = Path.GetFullPath(from ?? Directory.GetCurrentDirectory());
        var required = new[] { ".env", "compose.yaml", "Dockerfile" };
        var missing = required.Where(file => !File.Exists(Path.Combine(source, file))).ToList();
        if (missing.Count > 0)
        {
            display.ShowError($"源目录缺少必需文件: {string.Join(", ", missing)}（位于 {source}）");
            Environment.Exit(1); return;
        }
        var templateDir = directory.GetTemplateDirectory(templateName);
        if (Directory.Exists(templateDir))
        {
            display.ShowError($"模板已存在: {templateDir}");
            Environment.Exit(1); return;
        }
        Directory.CreateDirectory(templateDir);
        foreach (var file in required) File.Copy(Path.Combine(source, file), Path.Combine(templateDir, file), false);
        // managed:false 表示这是项目内本地模板，尚未推送到任何模板仓库。
        var sidecar = Path.Combine(templateDir, "deck-template.json");
        await File.WriteAllTextAsync(sidecar,
            "{\n  \"tags\": [\"adopted\"],\n  \"managed\": false\n}\n");
        display.ShowSuccess($"已接管模板: {templateName}");
        display.ShowInfo($"模板目录: {templateDir}");
        display.ShowInfo("💡 使用 'deck start --target template:" + templateName + " --workflow editable' 派生 Custom");
        if (json) Console.WriteLine("{\"success\":true}");
    }, adoptNameArg, adoptFromOption, adoptJsonOption);
    templatesCommand.AddCommand(adoptCommand);

    // templates drift 子命令 - 检测 custom 与 images 快照的配置漂移（只读）
    var driftJsonOption = new Option<bool>("--json", "以 JSON 输出，供桌面端消费");
    var driftProjectOption = new Option<string?>("--project", "项目根目录，缺省为当前目录");
    var driftCommand = new Command("drift", "检测配置漂移：custom 与 images 快照是否一致")
    {
        driftJsonOption,
        driftProjectOption
    };
    driftCommand.SetHandler(async (bool json, string? project) =>
    {
        var loggingService = services.GetRequiredService<ILoggingService>();
        var logger = loggingService.GetLogger("Deck.Console.Templates.Drift");
        logger.LogInformation("Templates drift command called");
        var driftService = services.GetRequiredService<IConfigurationDriftService>();
        var root = Path.GetFullPath(project ?? Directory.GetCurrentDirectory());
        var report = await driftService.DetectAsync(root);
        var serializer = new System.Text.Json.JsonSerializerOptions
        {
            TypeInfoResolver = Deck.Core.Serialization.DeckJsonSerializerContext.Default,
            WriteIndented = true,
            PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
        };
        var output = System.Text.Json.JsonSerializer.Serialize(report, serializer);
        if (json)
        {
            Console.WriteLine(output);
        }
        else
        {
            var display = services.GetRequiredService<IConsoleDisplay>();
            display.ShowInfo($"项目: {report.ProjectRoot}");
            display.ShowInfo($"快照数: {report.Snapshots.Count} · 漂移: {report.DriftCount}");
            foreach (var snapshot in report.Snapshots)
            {
                if (!snapshot.HasDrift && snapshot.Error == null) continue;
                display.ShowWarning($"  {snapshot.ImageName}: {snapshot.Error ?? $"{snapshot.Files.Count(item => item.Kind != DriftKind.Same)} 个文件不同"}");
                display.ShowInfo("  💡 在 custom 改完后重新构建生成新快照；不要覆盖快照。");
            }
            if (report.DriftCount == 0) display.ShowSuccess("✅ 所有快照与当前 custom 一致");
        }
    }, driftJsonOption, driftProjectOption);
    templatesCommand.AddCommand(driftCommand);

    // templates repo 子命令组：管理 ~/.deck/repos 下的持久工作副本
    var repoCommand = new Command("repo", "模板仓库工作副本管理");
    var repoJsonOption = new Option<bool>("--json", "以 JSON 输出，供桌面端消费");
    var repoBranchOption = new Option<string>("--branch", () => "main", "仓库分支");
    var repoPathOption = new Option<string?>("--path", "本地工作副本目录（缺省 ~/.deck/repos/<id>）");
    var repoForceOption = new Option<bool>("--force", "强制检查远端更新");

    var repoAddCommand = new Command("add", "克隆并登记模板仓库")
    {
        repoJsonOption, repoBranchOption, repoPathOption, repoForceOption,
        new Argument<string>("repository", "git 仓库地址"),
    };
    repoAddCommand.SetHandler(async (bool json, string branch, string? path, bool force, string repository) =>
    {
        var service = services.GetRequiredService<ITemplateRepositoryService>();
        var result = await service.AddAsync(repository, branch, path, force, CancellationToken.None);
        PrintRepoResult(result, json);
    }, repoJsonOption, repoBranchOption, repoPathOption, repoForceOption,
       (Argument<string>)repoAddCommand.Arguments.Single());
    repoCommand.AddCommand(repoAddCommand);

    var repoListCommand = new Command("list", "列出所有工作副本") { repoJsonOption };
    repoListCommand.SetHandler(async (bool json) =>
    {
        var service = services.GetRequiredService<ITemplateRepositoryService>();
        var items = await service.ListAsync(CancellationToken.None);
        if (json) PrintJson(items, DeckJsonSerializerContext.Default.ListTemplateRepository);
        else
        {
            var display = services.GetRequiredService<IConsoleDisplay>();
            display.ShowInfo($"模板仓库工作副本 ({items.Count} 个):");
            foreach (var item in items)
                display.ShowInfo($"  {item.Id}  {(item.Official ? "[官方]" : "[自有]")}  {item.Repository}  {item.TemplateCount} 个模板");
        }
    }, repoJsonOption);
    repoCommand.AddCommand(repoListCommand);

    var repoStatusCommand = new Command("status", "查看工作副本 git 状态")
    {
        repoJsonOption, new Argument<string>("id", "仓库 id"),
    };
    repoStatusCommand.SetHandler(async (bool json, string id) =>
    {
        var service = services.GetRequiredService<ITemplateRepositoryService>();
        var status = await service.StatusAsync(id, CancellationToken.None);
        if (json) PrintJson(status, DeckJsonSerializerContext.Default.TemplateRepositoryStatus);
        else
        {
            var display = services.GetRequiredService<IConsoleDisplay>();
            display.ShowInfo($"{status.RepositoryId}: {status.Branch}@{status.Head} · {(status.Dirty ? "有未提交变更" : "干净")}");
            foreach (var change in status.Changes) display.ShowInfo($"    {change}");
        }
    }, repoJsonOption, (Argument<string>)repoStatusCommand.Arguments.Single());
    repoCommand.AddCommand(repoStatusCommand);

    var repoTemplatesCommand = new Command("templates", "列出仓库内模板及文件")
    {
        repoJsonOption, new Argument<string>("id", "仓库 id"),
    };
    repoTemplatesCommand.SetHandler(async (bool json, string id) =>
    {
        var service = services.GetRequiredService<ITemplateRepositoryService>();
        var templates = await service.TemplatesAsync(id, CancellationToken.None);
        if (json) PrintJson(templates, DeckJsonSerializerContext.Default.ListRepositoryTemplate);
        else
        {
            var display = services.GetRequiredService<IConsoleDisplay>();
            foreach (var template in templates)
                display.ShowInfo($"  {template.Name}  ({template.Files.Count} 文件)");
        }
    }, repoJsonOption, (Argument<string>)repoTemplatesCommand.Arguments.Single());
    repoCommand.AddCommand(repoTemplatesCommand);

    var repoPullCommand = new Command("pull", "拉取仓库最新模板")
    {
        repoJsonOption, new Argument<string>("id", "仓库 id"),
    };
    repoPullCommand.SetHandler(async (bool json, string id) =>
    {
        var service = services.GetRequiredService<ITemplateRepositoryService>();
        var result = await service.PullAsync(id, CancellationToken.None);
        if (json) PrintJson(result, DeckJsonSerializerContext.Default.TemplateRepositoryPullResult);
        else
        {
            var display = services.GetRequiredService<IConsoleDisplay>();
            foreach (var line in result.Logs) display.ShowInfo($"  {line}");
        }
    }, repoJsonOption, (Argument<string>)repoPullCommand.Arguments.Single());
    repoCommand.AddCommand(repoPullCommand);

    var repoCommitCommand = new Command("commit", "提交模板变更（仅自有仓库）")
    {
        repoJsonOption, new Argument<string>("id", "仓库 id"),
        new Option<string>("--template", "模板名") { IsRequired = true },
        new Option<string>("--message", "提交信息") { IsRequired = true },
        new Option<bool>("--push", "提交后推送"),
    };
    var repoCommitTemplateOption = (Option<string>)repoCommitCommand.Options.Single(o => o.Name == "template");
    var repoCommitMessageOption = (Option<string>)repoCommitCommand.Options.Single(o => o.Name == "message");
    var repoCommitPushOption = (Option<bool>)repoCommitCommand.Options.Single(o => o.Name == "push");
    repoCommitCommand.SetHandler(async (bool json, string id, string template, string message, bool push) =>
    {
        var service = services.GetRequiredService<ITemplateRepositoryService>();
        var result = await service.CommitAsync(id, template, message, push, CancellationToken.None);
        if (json) PrintJson(result, DeckJsonSerializerContext.Default.TemplateRepositoryCommitResult);
        else
        {
            var display = services.GetRequiredService<IConsoleDisplay>();
            foreach (var line in result.Logs) display.ShowInfo($"  {line}");
        }
    }, repoJsonOption, (Argument<string>)repoCommitCommand.Arguments.Single(),
       repoCommitTemplateOption, repoCommitMessageOption, repoCommitPushOption);
    repoCommand.AddCommand(repoCommitCommand);

    // templates publish：把项目 Custom 发布为自有仓库的模板（反向血缘：custom → template）。
    // 官方仓库只读，明确拒绝；用户自有仓库可复制后由用户决定是否 add/commit/push。
    var publishCustomArg = new Argument<string>("custom-name") { Description = "要发布的 Custom 名称" };
    var publishRepoOption = new Option<string>("--repo", "目标自有仓库 id") { IsRequired = true };
    var publishNameOption = new Option<string?>("--name", "发布后的模板名，缺省与 Custom 同名") { Arity = ArgumentArity.ZeroOrOne };
    var publishCommitOption = new Option<string?>("--message", "提供则自动 add+commit（否则仅复制文件）") { Arity = ArgumentArity.ZeroOrOne };
    var publishPushOption = new Option<bool>("--push", "提交后推送");
    var publishJsonOption = new Option<bool>("--json", "以 JSON 输出结果");
    var publishCommand = new Command("publish", "把 Custom 发布为自有仓库模板")
    {
        publishCustomArg, publishRepoOption, publishNameOption, publishCommitOption, publishPushOption, publishJsonOption
    };
    publishCommand.SetHandler(async (string customName, string repoId, string? templateName, string? message, bool push, bool json) =>
    {
        var display = services.GetRequiredService<IConsoleDisplay>();
        var repoService = services.GetRequiredService<ITemplateRepositoryService>();
        var directory = services.GetRequiredService<IDirectoryManagementService>();
        var index = await repoService.LoadIndexAsync();
        var repo = index.Repositories.FirstOrDefault(item => item.Id == repoId);
        if (repo == null) { display.ShowError($"仓库不存在: {repoId}"); Environment.Exit(1); return; }
        if (repo.Official)
        {
            display.ShowError("官方模板仓库只读，不能发布用户的 Custom。请配置自己的仓库后重试。");
            Environment.Exit(1);
            return;
        }
        var customDir = directory.GetCustomConfigPath(customName);
        if (!Directory.Exists(customDir)) { display.ShowError($"Custom 不存在: {customDir}"); Environment.Exit(1); return; }
        var name = string.IsNullOrWhiteSpace(templateName) ? customName : templateName.Trim();
        var templateDir = Path.Combine(repo.Path ?? string.Empty, "templates", name);
        if (Directory.Exists(templateDir)) { display.ShowError($"模板已存在: {templateDir}"); Environment.Exit(1); return; }
        Directory.CreateDirectory(templateDir);
        foreach (var file in Directory.EnumerateFiles(customDir, "*", SearchOption.AllDirectories))
        {
            var fileName = Path.GetFileName(file);
            if (fileName == ".deck-source.json" || fileName == ".deck-metadata") continue;
            var relative = Path.GetRelativePath(customDir, file);
            var target = Path.Combine(templateDir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: false);
        }
        display.ShowSuccess($"已把 Custom '{customName}' 发布为模板 '{name}'（仓库 {repo.Id}）");
        display.ShowInfo($"模板目录: {templateDir}");
        if (!string.IsNullOrWhiteSpace(message))
        {
            var result = await repoService.CommitAsync(repoId, name, message, push, CancellationToken.None);
            foreach (var line in result.Logs) display.ShowInfo($"  {line}");
        }
        else display.ShowInfo("💡 如需提交，使用 'deck templates repo commit <id> --template <name> --message <msg> [--push]'");
        if (json) Console.WriteLine("{\"success\":true}");
    }, publishCustomArg, publishRepoOption, publishNameOption, publishCommitOption, publishPushOption, publishJsonOption);
    repoCommand.AddCommand(publishCommand);

    var repoReadCommand = new Command("read", "读取模板文件")
    {
        repoJsonOption,
        new Argument<string>("id", "仓库 id"),
        new Option<string>("--template", "模板名") { IsRequired = true },
        new Option<string>("--file", "文件名") { IsRequired = true },
    };
    var repoReadTemplateOption = (Option<string>)repoReadCommand.Options.Single(o => o.Name == "template");
    var repoReadFileOption = (Option<string>)repoReadCommand.Options.Single(o => o.Name == "file");
    repoReadCommand.SetHandler(async (bool json, string id, string template, string file) =>
    {
        var service = services.GetRequiredService<ITemplateRepositoryService>();
        var content = await service.ReadFileAsync(id, template, file, CancellationToken.None);
        if (json) PrintJson(new TemplateFileContent { Content = content }, DeckJsonSerializerContext.Default.TemplateFileContent);
        else Console.WriteLine(content);
    }, repoJsonOption, (Argument<string>)repoReadCommand.Arguments.Single(), repoReadTemplateOption, repoReadFileOption);
    repoCommand.AddCommand(repoReadCommand);

    templatesCommand.AddCommand(repoCommand);
    
    rootCommand.AddCommand(templatesCommand);
}

static void PrintJson<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo)
{
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(value, typeInfo));
}

static void PrintRepoResult(TemplateRepositoryAddResult result, bool json)
{
    if (json) PrintJson(result, DeckJsonSerializerContext.Default.TemplateRepositoryAddResult);
    else
    {
        foreach (var line in result.Logs) Console.WriteLine(line);
    }
}

static async Task<bool> TryConfigureEngine(IServiceProvider services, string? engine)
{
    var normalizedEngine = engine?.Trim().ToLowerInvariant();
    if (normalizedEngine is not (null or "auto" or "kiri" or "podman" or "docker"))
    {
        services.GetRequiredService<IConsoleDisplay>().ShowError("--engine 仅支持 auto、kiri、podman、docker");
        return false;
    }

    var interactionPolicy = services.GetRequiredService<IUserInteractionPolicy>();
    interactionPolicy.PreferredEngine = normalizedEngine == "auto" ? null : normalizedEngine;

    if (normalizedEngine == "docker")
    {
        Environment.SetEnvironmentVariable("DOCKER_CONTEXT", null);
    }
    else if (normalizedEngine == "kiri")
    {
        Environment.SetEnvironmentVariable("DOCKER_CONTEXT", "kiri");
    }

    if (normalizedEngine is not ("kiri" or "podman" or "docker"))
    {
        return true;
    }

    var selectedEngine = await services.GetRequiredService<IContainerEngineFactory>().GetPreferredEngineAsync();
    if (selectedEngine == null)
    {
        services.GetRequiredService<IConsoleDisplay>().ShowError(
            $"指定的容器引擎 '{normalizedEngine}' 不可用，未回退到其他引擎");
        return false;
    }

    return true;
}

static void ShowMainHelp(string programName, string description, string version)
{
    Console.WriteLine($"{programName} - {description}");
    Console.WriteLine();
    Console.WriteLine($"用法: {programName} <command> [options]");
    Console.WriteLine();
    Console.WriteLine("命令:");
    Console.WriteLine("  start [env-type]      智能启动开发环境");
    Console.WriteLine("  stop [image-name]     停止环境");
    Console.WriteLine("  restart [image-name]  重启环境");
    Console.WriteLine("  logs [image-name]     查看日志");
    Console.WriteLine("  shell [image-name]    进入容器");
    Console.WriteLine();
    Console.WriteLine("  custom list           列出用户自定义配置");
    Console.WriteLine("  custom create         从模板创建新的自定义配置");
    Console.WriteLine("  custom init           不依赖模板直接创建自定义配置");
    Console.WriteLine("  custom edit [name]    显示配置路径（--open 打开文件）");
    Console.WriteLine("  custom clean          清理自定义配置");
    Console.WriteLine();
    Console.WriteLine("  images list           列出已构建镜像");
    Console.WriteLine("  images create         从 Custom 生成快照（不构建不启动）");
    Console.WriteLine("  images import         从已有 Dockerfile/compose 导入快照");
    Console.WriteLine("  images migrate        将 .deck-metadata 升级为规范格式 (--dry-run, --json)");
    Console.WriteLine("  images clean          清理旧镜像 (--keep >= 0, --dry-run, --config-only)");
    Console.WriteLine("  images info           显示镜像信息");
    Console.WriteLine("  images help           显示镜像目录权限说明");
    Console.WriteLine();
    Console.WriteLine("  templates list        列出可用模板");
    Console.WriteLine("  templates update      更新远程模板");
    Console.WriteLine("  templates config      显示模板配置");
    Console.WriteLine("  templates sync        从远程仓库同步模板");
    Console.WriteLine("  templates clean       清理本地模板缓存 (--yes)");
    Console.WriteLine();
    Console.WriteLine("  doctor                系统诊断");
    Console.WriteLine("  clean                 选择清理 Images 或 Custom 配置 (--dry-run, --config-only)");
    Console.WriteLine("  install podman        安装 Podman");
    Console.WriteLine("  ps                    列出容器状态");
    Console.WriteLine("  rm [container]        删除容器 (--force, --remove-image)");
    Console.WriteLine();
    Console.WriteLine("卸载方法:");
    Console.WriteLine("  macOS:    在终端执行 deck-uninstall");
    Console.WriteLine("  Linux:    sudo dpkg -r deck     # Debian/Ubuntu");
    Console.WriteLine("            sudo rpm -e deck       # CentOS/RHEL");
    Console.WriteLine("  Windows:  控制面板卸载程序        # 图形界面卸载");
    Console.WriteLine();
    Console.WriteLine("示例:");
    Console.WriteLine($"  {programName} start                    # 自动检测并启动");
    Console.WriteLine($"  {programName} start tauri              # 启动 Tauri 环境");
    Console.WriteLine($"  {programName} stop my-app-20241215     # 停止指定镜像");
    Console.WriteLine($"  {programName} logs my-app -f           # 实时查看指定环境日志");
    Console.WriteLine($"  {programName} custom create tauri  # 创建自定义配置");
    Console.WriteLine($"  {programName} ps --all                 # 显示所有容器状态");
    Console.WriteLine($"  {programName} rm my-container          # 删除指定容器");
    Console.WriteLine($"  {programName} install podman           # 安装 Podman");
    Console.WriteLine();
    Console.WriteLine("更多信息请访问: https://gitee.com/zhaoquan/deck");
    Console.WriteLine();
    Console.WriteLine($"版本: {version}");
}
