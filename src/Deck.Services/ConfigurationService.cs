using Deck.Core.Interfaces;
using Deck.Core.Models;
using Deck.Core.Serialization;
using Microsoft.Extensions.Logging;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace Deck.Services;

/// <summary>
/// 配置管理服务实现
/// </summary>
public class ConfigurationService : IConfigurationService
{
    private readonly ILogger<ConfigurationService> _logger;
    private readonly IConfigurationMerger _configMerger;
    private readonly JsonSerializerOptions _jsonOptions;

    public ConfigurationService(ILogger<ConfigurationService> logger, IConfigurationMerger configMerger)
    {
        _logger = logger;
        _configMerger = configMerger;
        
        // 配置JSON序列化选项，使用camelCase命名约定（与AOT兼容）
        _jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
            AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip
        };
    }

    public Task<DeckConfig> GetConfigAsync() => LoadConfigAsync(createIfMissing: true);

    public Task<DeckConfig> GetConfigForQueryAsync() => LoadConfigAsync(createIfMissing: false);

    private async Task<DeckConfig> LoadConfigAsync(bool createIfMissing)
    {
        // 三级合并: 代码默认值 → 用户级配置(~/.deck/config.json) → 项目级配置(./.deck/config.json)
        var defaultConfig = await CreateDefaultConfigAsync();
        var mergedConfig = defaultConfig;

        // 第一级: 加载用户级配置（可选，不存在则跳过）
        var userConfigPath = GetUserConfigFilePath();
        if (File.Exists(userConfigPath))
        {
            try
            {
                var userConfig = await LoadConfigFromFileAsync(userConfigPath);
                if (userConfig != null)
                {
                    mergedConfig = _configMerger.Merge(mergedConfig, userConfig);
                    _logger.LogDebug("已合并用户级配置: {UserConfigPath}", userConfigPath);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "加载用户级配置失败，跳过用户级配置: {UserConfigPath}", userConfigPath);
            }
        }

        // 第二级: 加载项目级配置（不存在则自动创建默认值）
        var configPath = GetConfigFilePath();
        
        if (!File.Exists(configPath))
        {
            if (createIfMissing)
            {
                await SaveConfigAsync(mergedConfig);
            }
            return mergedConfig;
        }

        try
        {
            var projectConfig = await LoadConfigFromFileAsync(configPath);
            if (projectConfig != null)
            {
                mergedConfig = _configMerger.Merge(mergedConfig, projectConfig);
                _logger.LogDebug("已合并项目级配置: {ProjectConfigPath}", configPath);
            }
            
            return mergedConfig;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "加载项目级配置文件失败: {ConfigPath}", configPath);
            
            // 如果项目级配置文件损坏，备份原文件
            var backupPath = $"{configPath}.backup.{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Copy(configPath, backupPath);
            _logger.LogWarning("已备份损坏的配置文件到: {BackupPath}", backupPath);
            
            return mergedConfig;
        }
    }

    public async Task SaveConfigAsync(DeckConfig config)
    {
        var configPath = GetConfigFilePath();
        var configDir = Path.GetDirectoryName(configPath);
        
        // 确保.deck目录存在 - 使用重试机制处理并发竞争
        if (!string.IsNullOrEmpty(configDir))
        {
            await EnsureDirectoryExistsAsync(configDir);
        }

        try
        {
            // 验证配置
            var validation = await ValidateConfigAsync(config);
            if (!validation.IsValid)
            {
                throw new InvalidOperationException($"配置验证失败: {string.Join(", ", validation.Errors)}");
            }

            var jsonContent = JsonSerializer.Serialize(config, DeckJsonSerializerContext.Default.DeckConfig);
            
            // 添加配置文件头部注释
            var configWithComments = GenerateConfigWithComments(jsonContent);
            
            // 使用重试机制写入文件，处理并发竞争条件
            await WriteFileWithRetryAsync(configPath, configWithComments);
            _logger.LogDebug("成功保存配置文件: {ConfigPath}", configPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存配置文件失败: {ConfigPath}", configPath);
            throw;
        }
    }

    /// <summary>
    /// 确保目录存在的健壮方法，处理并发竞争条件
    /// </summary>
    private async Task EnsureDirectoryExistsAsync(string directoryPath)
    {
        const int maxRetries = 3;
        const int delayMs = 50;

        for (int i = 0; i < maxRetries; i++)
        {
            try
            {
                if (!Directory.Exists(directoryPath))
                {
                    Directory.CreateDirectory(directoryPath);
                    _logger.LogDebug("创建配置目录: {ConfigDir}", directoryPath);
                }
                
                // 验证目录创建成功
                if (Directory.Exists(directoryPath))
                {
                    return;
                }
            }
            catch (DirectoryNotFoundException) when (i < maxRetries - 1)
            {
                _logger.LogWarning("目录创建失败，重试中... 尝试 {Attempt}/{MaxRetries}", i + 1, maxRetries);
                await Task.Delay(delayMs);
                continue;
            }
            catch (IOException) when (i < maxRetries - 1)
            {
                _logger.LogWarning("目录创建遇到IO异常，重试中... 尝试 {Attempt}/{MaxRetries}", i + 1, maxRetries);
                await Task.Delay(delayMs);
                continue;
            }
        }

        throw new InvalidOperationException($"无法创建配置目录: {directoryPath}");
    }

    /// <summary>
    /// 带重试机制的文件写入方法
    /// </summary>
    private async Task WriteFileWithRetryAsync(string filePath, string content)
    {
        const int maxRetries = 3;
        const int delayMs = 50;

        for (int i = 0; i < maxRetries; i++)
        {
            try
            {
                await File.WriteAllTextAsync(filePath, content);
                
                // 验证文件写入成功
                if (File.Exists(filePath))
                {
                    return;
                }
            }
            catch (DirectoryNotFoundException) when (i < maxRetries - 1)
            {
                _logger.LogWarning("文件写入失败(目录不存在)，重试中... 尝试 {Attempt}/{MaxRetries}: {FilePath}", i + 1, maxRetries, filePath);
                
                // 重新确保目录存在
                var directory = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(directory))
                {
                    await EnsureDirectoryExistsAsync(directory);
                }
                
                await Task.Delay(delayMs);
                continue;
            }
            catch (IOException) when (i < maxRetries - 1)
            {
                _logger.LogWarning("文件写入遇到IO异常，重试中... 尝试 {Attempt}/{MaxRetries}: {FilePath}", i + 1, maxRetries, filePath);
                await Task.Delay(delayMs);
                continue;
            }
        }

        throw new InvalidOperationException($"无法写入配置文件: {filePath}");
    }

    public async Task<ConfigValidationResult> ValidateConfigAsync(DeckConfig config)
    {
        var result = new ConfigValidationResult { IsValid = true };

        // 验证仓库URL
        if (string.IsNullOrWhiteSpace(config.RemoteTemplates.Repository))
        {
            result.Errors.Add("模板仓库URL不能为空");
            result.IsValid = false;
        }
        else if (!IsValidGitUrl(config.RemoteTemplates.Repository))
        {
            result.Errors.Add($"无效的模板仓库URL: {config.RemoteTemplates.Repository}");
            result.IsValid = false;
        }

        // 验证分支名称
        if (string.IsNullOrWhiteSpace(config.RemoteTemplates.Branch))
        {
            result.Warnings.Add("模板仓库分支为空，将使用默认值main");
        }

        // 验证缓存TTL格式 (如: "24h", "1d", "30m")
        if (!string.IsNullOrWhiteSpace(config.RemoteTemplates.CacheTtl) && 
            !System.Text.RegularExpressions.Regex.IsMatch(config.RemoteTemplates.CacheTtl, @"^\d+[hmd]$"))
        {
            result.Warnings.Add($"缓存TTL格式可能无效: {config.RemoteTemplates.CacheTtl}，建议使用格式如 '24h', '1d', '30m'");
        }

        if (!string.IsNullOrWhiteSpace(config.Registry?.PreferredMirror) &&
            !IsValidRegistryMirror(config.Registry.PreferredMirror))
        {
            result.Errors.Add($"无效的镜像源: {config.Registry.PreferredMirror}");
            result.IsValid = false;
        }

        _logger.LogDebug("配置验证完成: Valid={IsValid}, Errors={ErrorCount}, Warnings={WarningCount}", 
            result.IsValid, result.Errors.Count, result.Warnings.Count);

        return await Task.FromResult(result);
    }

    public async Task<DeckConfig> CreateDefaultConfigAsync()
    {
        var config = new DeckConfig
        {
            RemoteTemplates = new RemoteTemplatesConfig
            {
                Repository = "https://gitee.com/zhaoquan/deck.git",
                Branch = "main",
                CacheTtl = "24h",
                AutoUpdate = true
            }
        };

        return await Task.FromResult(config);
    }

    public string GetConfigFilePath()
    {
        try
        {
            var currentDir = Directory.GetCurrentDirectory();
            return Path.Combine(currentDir, ".deck", "config.json");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "无法获取当前工作目录，使用临时目录作为备用");
            // 使用临时目录作为备用方案
            var tempDir = Path.GetTempPath();
            var fallbackDir = Path.Combine(tempDir, $"deck-fallback-{Environment.ProcessId}");
            
            if (!Directory.Exists(fallbackDir))
            {
                Directory.CreateDirectory(fallbackDir);
            }
            
            return Path.Combine(fallbackDir, ".deck", "config.json");
        }
    }

    public bool ConfigExists()
    {
        try
        {
            return File.Exists(GetConfigFilePath());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "检查配置文件存在性时发生错误");
            return false;
        }
    }


    /// <summary>
    /// 生成带注释的配置文件内容
    /// </summary>
    private static string GenerateConfigWithComments(string jsonContent)
    {
        var header = @"";
        return header + jsonContent;
    }

    private static bool IsValidRegistryMirror(string mirror)
    {
        var value = mirror.Trim();
        if (!value.Contains("://", StringComparison.Ordinal))
        {
            value = "https://" + value;
        }

        return Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
               !string.IsNullOrWhiteSpace(uri.Host) &&
               string.IsNullOrEmpty(uri.UserInfo);
    }

    /// <summary>
    /// 验证是否为有效的Git URL，支持HTTP/HTTPS和SSH格式
    /// </summary>
    private static bool IsValidGitUrl(string url)
    {
        // 检查是否为标准的URL格式 (http/https)
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && 
            (uri.Scheme == "https" || uri.Scheme == "http"))
        {
            return true;
        }
        
        // 检查是否为SSH格式 (user@host:path.git 或 user@host:/path.git)
        var sshPattern = @"^[a-zA-Z0-9._-]+@[a-zA-Z0-9._-]+:[~]?[a-zA-Z0-9._/-]+\.git$";
        if (System.Text.RegularExpressions.Regex.IsMatch(url, sshPattern))
        {
            return true;
        }
        
        return false;
    }

    public string GetUserConfigFilePath()
    {
        var homeDir = GetHomeDirectory();
        return Path.Combine(homeDir, ".deck", "config.json");
    }

    public async Task<DeckConfig?> GetUserConfigAsync()
    {
        var userConfigPath = GetUserConfigFilePath();

        if (!File.Exists(userConfigPath))
        {
            _logger.LogDebug("用户级配置文件不存在: {UserConfigPath}", userConfigPath);
            return null;
        }

        try
        {
            return await LoadConfigFromFileAsync(userConfigPath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "加载用户级配置文件失败: {UserConfigPath}", userConfigPath);
            return null;
        }
    }

    public async Task SaveUserConfigAsync(DeckConfig config)
    {
        var userConfigPath = GetUserConfigFilePath();
        var configDir = Path.GetDirectoryName(userConfigPath);

        if (!string.IsNullOrEmpty(configDir))
        {
            await EnsureDirectoryExistsAsync(configDir);
        }

        try
        {
            var validation = await ValidateConfigAsync(config);
            if (!validation.IsValid)
            {
                throw new InvalidOperationException($"配置验证失败: {string.Join(", ", validation.Errors)}");
            }

            var jsonContent = JsonSerializer.Serialize(config, DeckJsonSerializerContext.Default.DeckConfig);
            var configWithComments = GenerateConfigWithComments(jsonContent);

            await WriteFileWithRetryAsync(userConfigPath, configWithComments);
            _logger.LogInformation("已保存用户级配置文件: {UserConfigPath}", userConfigPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存用户级配置文件失败: {UserConfigPath}", userConfigPath);
            throw;
        }
    }

    public bool UserConfigExists()
    {
        try
        {
            return File.Exists(GetUserConfigFilePath());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "检查用户级配置文件存在性时发生错误");
            return false;
        }
    }

    /// <summary>
    /// 从指定文件路径加载配置，支持跳过注释头
    /// </summary>
    private async Task<DeckConfig?> LoadConfigFromFileAsync(string filePath)
    {
        var fileContent = await File.ReadAllTextAsync(filePath);

        // 查找JSON内容的开始位置（跳过注释头）
        var jsonStartIndex = fileContent.IndexOf('{');
        var jsonContent = jsonStartIndex >= 0 ? fileContent.Substring(jsonStartIndex) : fileContent;

        var config = JsonSerializer.Deserialize<DeckConfig>(jsonContent, DeckJsonSerializerContext.Default.DeckConfig);

        if (config == null)
        {
            _logger.LogWarning("配置文件反序列化返回null: {FilePath}", filePath);
            return null;
        }

        // 验证配置（仅警告，不阻断）
        var validation = await ValidateConfigAsync(config);
        if (!validation.IsValid)
        {
            _logger.LogWarning("配置文件验证失败: {FilePath}, Errors={Errors}", filePath, string.Join(", ", validation.Errors));
        }

        _logger.LogDebug("成功加载配置文件: {FilePath}", filePath);
        return config;
    }

    /// <summary>
    /// 获取用户 Home 目录（跨平台）
    /// </summary>
    private static string GetHomeDirectory()
    {
        var homeDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(homeDir))
        {
            return homeDir;
        }

        // 备用方案：读取环境变量
        homeDir = Environment.GetEnvironmentVariable("HOME")
                  ?? Environment.GetEnvironmentVariable("USERPROFILE")
                  ?? Path.GetTempPath();

        return homeDir;
    }
}