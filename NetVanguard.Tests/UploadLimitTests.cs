using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NetVanguard.Core.Models;
using NetVanguard.Core.Services;
using NetVanguard.Daemon.Services;

namespace NetVanguard.Tests;

public class UploadLimitTests
{
    private readonly List<TrafficLimitConfiguration> _limits = [];
    private readonly Mock<ITrafficAggregationService> _traffic = new();
    private readonly Mock<IQosThrottlingService> _windows = new();
    private readonly UploadLimitEnforcer _enforcer;

    public UploadLimitTests()
    {
        _traffic.Setup(t => t.GetLimits()).Returns(() => _limits.ToList());
        _enforcer = new UploadLimitEnforcer(_traffic.Object, _windows.Object, NullLogger<UploadLimitEnforcer>.Instance);
    }

    [Fact]
    public void Windows_gets_the_program_file_and_the_speed_in_bits()
    {
        IReadOnlyDictionary<string, string> values = new Dictionary<string, string>();
        var powerShell = new Mock<IWindowsPowerShell>();
        powerShell.Setup(p => p.Run(It.IsAny<string>(), It.IsAny<IReadOnlyDictionary<string, string>>()))
            .Callback((string _, IReadOnlyDictionary<string, string> v) => values = v).Returns(string.Empty);

        new QosThrottlingService(powerShell.Object).ApplyUploadLimit("chrome", 125_000);

        Assert.Equal("chrome.exe", values["NV_APP"]);
        Assert.Equal("1000000", values["NV_RATE"]);
    }

    [Fact]
    public void A_limit_is_applied_once_and_again_when_its_value_changes()
    {
        SetLimit("chrome", 1000);
        _enforcer.EnforceLimits();
        _enforcer.EnforceLimits();
        SetLimit("Chrome", 2000);
        _enforcer.EnforceLimits();

        _windows.Verify(w => w.ApplyUploadLimit("chrome", 1000), Times.Once);
        _windows.Verify(w => w.ApplyUploadLimit("Chrome", 2000), Times.Once);
        _windows.VerifyNoOtherCalls();
    }

    [Fact]
    public void A_limit_that_is_deleted_or_cleared_is_removed_from_windows()
    {
        SetLimit("chrome", 1000);
        SetLimit("mail", 1000);
        _enforcer.EnforceLimits();

        _limits.RemoveAll(limit => limit.TargetName == "chrome");
        SetLimit("mail", null);
        _enforcer.EnforceLimits();
        _enforcer.EnforceLimits();

        _windows.Verify(w => w.RemoveUploadLimit("chrome"), Times.Once);
        _windows.Verify(w => w.RemoveUploadLimit("mail"), Times.Once);
    }

    [Fact]
    public void A_limit_that_could_not_be_removed_is_tried_again()
    {
        SetLimit("chrome", 1000);
        _enforcer.EnforceLimits();
        _limits.Clear();
        _windows.SetupSequence(w => w.RemoveUploadLimit("chrome")).Throws<InvalidOperationException>().Pass();

        for (int i = 0; i < 3; i++) _enforcer.EnforceLimits();

        _windows.Verify(w => w.RemoveUploadLimit("chrome"), Times.Exactly(2));
    }

    [Fact]
    public void A_refused_limit_is_reported_and_only_tried_again_when_it_is_set_again()
    {
        _windows.Setup(w => w.ApplyUploadLimit("chrome", 1000)).Throws<InvalidOperationException>();
        SetLimit("chrome", 1000);
        _enforcer.EnforceLimits();
        _enforcer.EnforceLimits();
        _windows.Verify(w => w.ApplyUploadLimit("chrome", 1000), Times.Once);

        SetLimit("chrome", 1000);
        _enforcer.EnforceLimits();
        _windows.Verify(w => w.ApplyUploadLimit("chrome", 1000), Times.Exactly(2));
        _traffic.Verify(t => t.ReportEnforcementProblem(LimitTargetType.Process, "chrome", It.IsAny<string>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Limits_do_not_outlive_the_service()
    {
        SetLimit("chrome", 1000);
        _enforcer.EnforceLimits();

        await _enforcer.StopAsync(CancellationToken.None);

        _windows.Verify(w => w.RemoveAllUploadLimits(), Times.Once);
    }

    private void SetLimit(string name, long? bytesPerSecond)
    {
        _limits.RemoveAll(limit => limit.TargetName.Equals(name, StringComparison.OrdinalIgnoreCase));
        _limits.Add(new TrafficLimitConfiguration { TargetName = name, UploadLimitBytesPerSecond = bytesPerSecond });
    }
}
