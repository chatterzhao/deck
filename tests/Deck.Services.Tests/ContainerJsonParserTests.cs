using Deck.Core.Models;
using FluentAssertions;
using Xunit;

namespace Deck.Services.Tests;

/// <summary>
/// 容器引擎 JSON 解析测试。
/// 样例取自 Docker 与 Podman 的真实输出形状：Docker 的 ps 是逐行对象，
/// Podman 的 ps 是数组，字段类型也不同。
/// </summary>
public class ContainerJsonParserTests
{
    private const string DockerPsLine =
        "{\"Command\":\"\\\"/docker-entrypoint.sh\\\"\",\"CreatedAt\":\"2021-03-10 00:15:05 +0100 CET\"," +
        "\"ID\":\"a762a2b37a1d\",\"Image\":\"nginx\",\"Labels\":\"maintainer=NGINX\"," +
        "\"LocalVolumes\":\"0\",\"Mounts\":\"\",\"Names\":\"boring_keldysh\",\"Networks\":\"bridge\"," +
        "\"Ports\":\"0.0.0.0:8080->80/tcp, :::8080->80/tcp\",\"RunningFor\":\"4 seconds ago\"," +
        "\"Size\":\"0B\",\"State\":\"running\",\"Status\":\"Up 3 seconds\"}";

    private const string PodmanPsJson =
        "[{\"Id\":\"c1a2b3\",\"Names\":[\"deck_demo\"],\"Image\":\"localhost/demo:latest\"," +
        "\"CreatedAt\":1700000000,\"State\":\"exited\",\"Status\":\"Exited (0) 2 hours ago\"," +
        "\"Ports\":[{\"container_port\":5000,\"host_ip\":\"0.0.0.0\",\"host_port\":5000,\"protocol\":\"tcp\"}]}]";

    [Fact]
    public void ParseList_DockerSingleLine_ReturnsContainer()
    {
        List<ContainerInfo> containers = ContainerJsonParser.ParseList(DockerPsLine);

        containers.Should().HaveCount(1);
        containers[0].Id.Should().Be("a762a2b37a1d");
        containers[0].Name.Should().Be("boring_keldysh");
        containers[0].Image.Should().Be("nginx");
        containers[0].Status.Should().Be(ContainerStatus.Running);
    }

    [Fact]
    public void ParseList_DockerMultipleLines_ReturnsAllContainers()
    {
        string output = DockerPsLine + "\n" + DockerPsLine.Replace("boring_keldysh", "second_one");

        List<ContainerInfo> containers = ContainerJsonParser.ParseList(output);

        containers.Should().HaveCount(2);
        containers[1].Name.Should().Be("second_one");
    }

    [Fact]
    public void ParseList_DockerTimestampWithTimezoneAbbreviation_IsParsed()
    {
        List<ContainerInfo> containers = ContainerJsonParser.ParseList(DockerPsLine);

        containers[0].Created.ToUniversalTime()
            .Should().Be(new DateTime(2021, 3, 9, 23, 15, 5, DateTimeKind.Utc));
    }

    [Fact]
    public void ParseList_DockerPortText_MapsHostAndContainerPort()
    {
        List<ContainerInfo> containers = ContainerJsonParser.ParseList(DockerPsLine);

        containers[0].Ports.Should().HaveCount(1);
        containers[0].Ports[0].ContainerPort.Should().Be(80);
        containers[0].Ports[0].HostPort.Should().Be(8080);
        containers[0].Ports[0].Protocol.Should().Be(DeckProtocolType.TCP);
        containers[0].Ports[0].HostIP.Should().Be("0.0.0.0");
    }

    [Fact]
    public void ParseList_DockerExposedOnlyPort_HasNoHostPort()
    {
        string output = DockerPsLine.Replace("0.0.0.0:8080->80/tcp, :::8080->80/tcp", "9000/tcp");

        List<ContainerInfo> containers = ContainerJsonParser.ParseList(output);

        containers[0].Ports.Should().HaveCount(1);
        containers[0].Ports[0].ContainerPort.Should().Be(9000);
        containers[0].Ports[0].HostPort.Should().Be(0);
    }

    [Fact]
    public void ParseList_PodmanArray_ReturnsContainer()
    {
        List<ContainerInfo> containers = ContainerJsonParser.ParseList(PodmanPsJson);

        containers.Should().HaveCount(1);
        containers[0].Id.Should().Be("c1a2b3");
        containers[0].Name.Should().Be("deck_demo");
        containers[0].Status.Should().Be(ContainerStatus.Exited);
        containers[0].Created.ToUniversalTime()
            .Should().Be(DateTimeOffset.FromUnixTimeSeconds(1700000000).UtcDateTime);
        containers[0].Ports.Should().HaveCount(1);
        containers[0].Ports[0].ContainerPort.Should().Be(5000);
        containers[0].Ports[0].HostPort.Should().Be(5000);
    }

    [Fact]
    public void ParseList_PodmanStatusText_DoesNotOverrideState()
    {
        // Status 是 "Exited (0) 2 hours ago" 这类描述，不能用它判定状态
        List<ContainerInfo> containers = ContainerJsonParser.ParseList(PodmanPsJson);

        containers[0].Status.Should().NotBe(ContainerStatus.Unknown);
    }

    [Fact]
    public void ParseList_EmptyOutput_ReturnsEmptyList()
    {
        ContainerJsonParser.ParseList(string.Empty).Should().BeEmpty();
        ContainerJsonParser.ParseList("[]").Should().BeEmpty();
    }

    [Fact]
    public void ParseInspect_DockerOutput_ReadsStateAndTrimmedName()
    {
        const string inspectJson =
            "[{\"Id\":\"abc123\",\"Created\":\"2021-03-10T00:15:05.123456789Z\",\"Name\":\"/deck_demo\"," +
            "\"Image\":\"sha256:deadbeef\",\"State\":{\"Status\":\"running\",\"Running\":true}," +
            "\"Config\":{\"Labels\":{\"deck.managed\":\"true\"}}," +
            "\"NetworkSettings\":{\"Ports\":{\"5000/tcp\":[{\"HostIp\":\"0.0.0.0\",\"HostPort\":\"5000\"}]," +
            "\"8080/tcp\":null}}}]";

        ContainerInfo container = ContainerJsonParser.ParseInspect(inspectJson, "fallback");

        container.Id.Should().Be("abc123");
        container.Name.Should().Be("deck_demo");
        container.Status.Should().Be(ContainerStatus.Running);
        container.Created.ToUniversalTime()
            .Should().BeCloseTo(new DateTime(2021, 3, 10, 0, 15, 5, DateTimeKind.Utc), TimeSpan.FromSeconds(1));
        container.Labels.Should().ContainKey("deck.managed");
        container.Ports.Should().HaveCount(2);

        PortMapping bound = container.Ports.Single(p => p.ContainerPort == 5000);
        bound.HostPort.Should().Be(5000);
        bound.HostIP.Should().Be("0.0.0.0");

        PortMapping exposedOnly = container.Ports.Single(p => p.ContainerPort == 8080);
        exposedOnly.HostPort.Should().Be(0);
    }

    [Fact]
    public void ParseInspect_EmptyArray_Throws()
    {
        Action act = () => ContainerJsonParser.ParseInspect("[]", "fallback");

        act.Should().Throw<InvalidOperationException>();
    }
}
