using System.Globalization;
using System.Text.Json;
using Deck.Core.Models;

namespace Deck.Services;

/// <summary>
/// 解析容器引擎输出的 JSON。
/// Docker 与 Podman 的字段形状不同：Docker 的 <c>ps --format json</c> 是逐行一个对象，
/// <c>Names</c>、<c>CreatedAt</c>、<c>Ports</c> 均为字符串；Podman 返回数组，
/// 对应字段是对象结构。此处把两者统一成 <see cref="ContainerInfo"/>。
/// </summary>
internal static class ContainerJsonParser
{
    /// <summary>
    /// 解析 <c>inspect</c> 输出。两个引擎都返回数组，字段形状一致。
    /// </summary>
    internal static ContainerInfo ParseInspect(string json, string fallbackName)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
        {
            throw new InvalidOperationException("No container data found");
        }

        JsonElement element = root[0];

        return new ContainerInfo
        {
            Id = ReadString(element, "Id", "ID") ?? string.Empty,
            Name = NormalizeName(ReadString(element, "Name")) ?? fallbackName,
            Image = ReadString(element, "Image") ?? string.Empty,
            Status = ReadStatus(element),
            Created = ReadCreated(element),
            Ports = ReadInspectPorts(element),
            Labels = ReadLabels(element)
        };
    }

    /// <summary>
    /// 解析 <c>ps --format json</c> 输出，兼容 Podman 的数组与 Docker 的逐行对象。
    /// </summary>
    internal static List<ContainerInfo> ParseList(string json)
    {
        var containers = new List<ContainerInfo>();

        foreach (JsonElement entry in EnumerateEntries(json))
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            containers.Add(new ContainerInfo
            {
                Id = ReadString(entry, "Id", "ID") ?? string.Empty,
                Name = ReadListName(entry),
                Image = ReadString(entry, "Image") ?? string.Empty,
                Status = ReadStatus(entry),
                Created = ReadCreated(entry),
                Ports = ReadListPorts(entry)
            });
        }

        return containers;
    }

    private static IEnumerable<JsonElement> EnumerateEntries(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            yield break;
        }

        string trimmed = json.TrimStart();

        if (trimmed.StartsWith('['))
        {
            using JsonDocument document = JsonDocument.Parse(json);
            foreach (JsonElement element in document.RootElement.EnumerateArray())
            {
                yield return element.Clone();
            }

            yield break;
        }

        // Docker 每行一个 JSON 对象
        foreach (string line in json.Split('\n'))
        {
            string candidate = line.Trim();
            if (candidate.Length == 0)
            {
                continue;
            }

            using JsonDocument document = JsonDocument.Parse(candidate);
            yield return document.RootElement.Clone();
        }
    }

    private static string ReadListName(JsonElement entry)
    {
        if (entry.TryGetProperty("Names", out JsonElement names))
        {
            if (names.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement name in names.EnumerateArray())
                {
                    string? first = name.GetString();
                    if (!string.IsNullOrWhiteSpace(first))
                    {
                        return NormalizeName(first) ?? first;
                    }
                }

                return string.Empty;
            }

            if (names.ValueKind == JsonValueKind.String)
            {
                // Docker 在容器名冲突时可能输出以逗号分隔的多个名称
                string? raw = names.GetString();
                string first = raw?.Split(',')[0].Trim() ?? string.Empty;
                return NormalizeName(first) ?? first;
            }
        }

        return NormalizeName(ReadString(entry, "Name")) ?? string.Empty;
    }

    private static ContainerStatus ReadStatus(JsonElement element)
    {
        // 两个引擎的 State 都是精确状态值，Status 则是 "Up 3 seconds" 这类描述
        string? state = ReadString(element, "State");

        if (!string.IsNullOrWhiteSpace(state))
        {
            return MapStatus(state);
        }

        if (element.TryGetProperty("State", out JsonElement stateElement) &&
            stateElement.ValueKind == JsonValueKind.Object)
        {
            string? nested = ReadString(stateElement, "Status");

            if (!string.IsNullOrWhiteSpace(nested))
            {
                return MapStatus(nested);
            }

            if (stateElement.TryGetProperty("Running", out JsonElement running) &&
                running.ValueKind == JsonValueKind.True)
            {
                return ContainerStatus.Running;
            }
        }

        return MapStatus(ReadString(element, "Status") ?? string.Empty);
    }

    private static DateTime ReadCreated(JsonElement element)
    {
        JsonElement value = default;
        bool found = element.TryGetProperty("Created", out value) ||
                     element.TryGetProperty("CreatedAt", out value);

        if (!found)
        {
            return DateTime.MinValue;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long unixSeconds))
        {
            return DateTimeOffset.FromUnixTimeSeconds(unixSeconds).LocalDateTime;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            string? raw = value.GetString();

            if (string.IsNullOrWhiteSpace(raw))
            {
                return DateTime.MinValue;
            }

            if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long rawUnix))
            {
                return DateTimeOffset.FromUnixTimeSeconds(rawUnix).LocalDateTime;
            }

            return ParseTimestampText(raw);
        }

        return DateTime.MinValue;
    }

    /// <summary>
    /// 解析引擎的时间文本。Docker 形如 <c>2021-03-10 00:15:05 +0100 CET</c>，
    /// 末尾的时区缩写无法被常规解析接受，因此只取日期、时间与数字偏移。
    /// </summary>
    private static DateTime ParseTimestampText(string raw)
    {
        string text = raw.Trim();

        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset direct))
        {
            return direct.LocalDateTime;
        }

        string[] parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length >= 3 && parts[2].Length == 5 && (parts[2][0] == '+' || parts[2][0] == '-'))
        {
            string normalized = $"{parts[0]} {parts[1]} {parts[2][..3]}:{parts[2][3..]}";

            if (DateTimeOffset.TryParseExact(normalized, "yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset withOffset))
            {
                return withOffset.LocalDateTime;
            }
        }

        return DateTime.MinValue;
    }

    private static List<PortMapping> ReadInspectPorts(JsonElement element)
    {
        var ports = new List<PortMapping>();

        if (!element.TryGetProperty("NetworkSettings", out JsonElement networkSettings) ||
            !networkSettings.TryGetProperty("Ports", out JsonElement portsElement) ||
            portsElement.ValueKind != JsonValueKind.Object)
        {
            return ports;
        }

        foreach (JsonProperty property in portsElement.EnumerateObject())
        {
            (int containerPort, DeckProtocolType protocol) = SplitPortProtocol(property.Name);

            if (containerPort <= 0)
            {
                continue;
            }

            var mapping = new PortMapping
            {
                ContainerPort = containerPort,
                Protocol = protocol
            };

            if (property.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement binding in property.Value.EnumerateArray())
                {
                    string? hostPort = ReadString(binding, "HostPort");

                    if (int.TryParse(hostPort, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                    {
                        mapping.HostPort = parsed;
                        mapping.HostIP = ReadString(binding, "HostIp", "HostIP");
                        break;
                    }
                }
            }

            ports.Add(mapping);
        }

        return ports;
    }

    private static List<PortMapping> ReadListPorts(JsonElement entry)
    {
        if (!entry.TryGetProperty("Ports", out JsonElement ports))
        {
            return new List<PortMapping>();
        }

        return ports.ValueKind switch
        {
            JsonValueKind.Array => ReadPodmanListPorts(ports),
            JsonValueKind.String => ParsePortText(ports.GetString()),
            _ => new List<PortMapping>()
        };
    }

    private static List<PortMapping> ReadPodmanListPorts(JsonElement ports)
    {
        var mappings = new List<PortMapping>();

        foreach (JsonElement port in ports.EnumerateArray())
        {
            if (port.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            int containerPort = 0;
            if (port.TryGetProperty("container_port", out JsonElement containerPortElement))
            {
                containerPortElement.TryGetInt32(out containerPort);
            }

            if (containerPort <= 0)
            {
                continue;
            }

            int hostPort = 0;
            if (port.TryGetProperty("host_port", out JsonElement hostPortElement))
            {
                hostPortElement.TryGetInt32(out hostPort);
            }

            mappings.Add(new PortMapping
            {
                ContainerPort = containerPort,
                HostPort = hostPort,
                HostIP = ReadString(port, "host_ip"),
                Protocol = MapProtocol(ReadString(port, "protocol") ?? "tcp")
            });
        }

        return mappings;
    }

    /// <summary>
    /// 解析 Docker 的端口文本，形如 <c>0.0.0.0:8080-&gt;80/tcp, :::8080-&gt;80/tcp</c>。
    /// 同一容器端口可能因 IPv4/IPv6 各出现一次，此处按容器端口与协议合并。
    /// </summary>
    private static List<PortMapping> ParsePortText(string? text)
    {
        var mappings = new List<PortMapping>();

        if (string.IsNullOrWhiteSpace(text))
        {
            return mappings;
        }

        foreach (string rawEntry in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            string entry = rawEntry.Trim();

            if (entry.Length == 0)
            {
                continue;
            }

            string containerPart = entry;
            string? hostPart = null;

            int arrow = entry.IndexOf("->", StringComparison.Ordinal);

            if (arrow >= 0)
            {
                hostPart = entry[..arrow].Trim();
                containerPart = entry[(arrow + 2)..].Trim();
            }

            (int containerPort, DeckProtocolType protocol) = SplitPortProtocol(containerPart);

            if (containerPort <= 0)
            {
                continue;
            }

            PortMapping? existing = mappings.Find(m =>
                m.ContainerPort == containerPort && m.Protocol == protocol);

            int hostPort = 0;
            string? hostIp = null;

            if (!string.IsNullOrEmpty(hostPart))
            {
                int colon = hostPart.LastIndexOf(':');

                if (colon >= 0)
                {
                    string ipText = hostPart[..colon];
                    int.TryParse(hostPart[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out hostPort);
                    hostIp = ipText.Length == 0 ? null : ipText;
                }
                else
                {
                    int.TryParse(hostPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out hostPort);
                }
            }

            if (existing is not null)
            {
                if (existing.HostPort == 0 && hostPort > 0)
                {
                    existing.HostPort = hostPort;
                    existing.HostIP = hostIp;
                }

                continue;
            }

            mappings.Add(new PortMapping
            {
                ContainerPort = containerPort,
                HostPort = hostPort,
                HostIP = hostIp,
                Protocol = protocol
            });
        }

        return mappings;
    }

    private static (int Port, DeckProtocolType Protocol) SplitPortProtocol(string text)
    {
        string value = text.Trim();

        int slash = value.IndexOf('/', StringComparison.Ordinal);

        if (slash < 0)
        {
            return (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int onlyPort)
                ? onlyPort
                : 0, DeckProtocolType.TCP);
        }

        string portText = value[..slash];
        string protocolText = value[(slash + 1)..];

        bool parsed = int.TryParse(portText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int port);

        return (parsed ? port : 0, MapProtocol(protocolText));
    }

    private static Dictionary<string, string> ReadLabels(JsonElement element)
    {
        var labels = new Dictionary<string, string>();

        if (!element.TryGetProperty("Config", out JsonElement config) ||
            !config.TryGetProperty("Labels", out JsonElement labelElement) ||
            labelElement.ValueKind != JsonValueKind.Object)
        {
            return labels;
        }

        foreach (JsonProperty property in labelElement.EnumerateObject())
        {
            labels[property.Name] = property.Value.ValueKind == JsonValueKind.String
                ? property.Value.GetString() ?? string.Empty
                : property.Value.ToString();
        }

        return labels;
    }

    private static string? ReadString(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (string name in names)
        {
            if (element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }
        }

        return null;
    }

    private static string? NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        // inspect 返回的名称带前导斜杠，ps 不带，统一去掉以免同一容器出现两种名字
        return name.TrimStart('/');
    }

    private static ContainerStatus MapStatus(string raw)
    {
        return raw.ToLowerInvariant() switch
        {
            "running" => ContainerStatus.Running,
            "exited" => ContainerStatus.Exited,
            "created" => ContainerStatus.Created,
            "paused" => ContainerStatus.Paused,
            "restarting" => ContainerStatus.Restarting,
            "removing" => ContainerStatus.Removing,
            "dead" => ContainerStatus.Dead,
            _ => ContainerStatus.Unknown
        };
    }

    private static DeckProtocolType MapProtocol(string raw)
    {
        return raw.ToLowerInvariant() switch
        {
            "udp" => DeckProtocolType.UDP,
            "sctp" => DeckProtocolType.SCTP,
            _ => DeckProtocolType.TCP
        };
    }
}
