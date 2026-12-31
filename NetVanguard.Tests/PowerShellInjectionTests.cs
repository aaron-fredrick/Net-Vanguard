using Moq;
using NetVanguard.Daemon.Services;

namespace NetVanguard.Tests;

/// <summary>A program may have almost any file name, and the daemon runs PowerShell as administrator.</summary>
public class PowerShellInjectionTests
{
    public static TheoryData<string> HostileNames =>
    [
        "x'; Write-Output HACKED; '",
        "x\u2019; Write-Output HACKED; \u2019", // PowerShell also accepts curly quotes.
        "x\"; Write-Output HACKED; \"",
        "$(Write-Output HACKED)",
        "x`nWrite-Output HACKED",
        "x & Write-Output HACKED | Out-Host",
        "日本語 [a-z] é"
    ];

    [Theory]
    [MemberData(nameof(HostileNames))]
    public void A_value_reaches_the_script_as_plain_text(string name)
    {
        // Prints character codes, so the result does not depend on the console's encoding.
        var output = new WindowsPowerShell(WindowsPowerShell.DefaultTimeout).Run("([int[]][char[]]$env:NV_APP) -join ','", new Dictionary<string, string> { ["NV_APP"] = name });

        Assert.Equal(string.Join(',', name.Select(c => (int)c)), output.Trim());
    }

    [Theory]
    [MemberData(nameof(HostileNames))]
    public void An_app_name_never_becomes_part_of_a_script(string name)
    {
        var ordinary = CallsFor("chrome");
        var hostile = CallsFor(name);

        Assert.Equal(ordinary.Select(call => call.Script), hostile.Select(call => call.Script));
        Assert.All(hostile, call => Assert.Matches("^NV_Throttle_[0-9A-F]{16}$", call.PolicyName));
    }

    [Fact]
    public void Only_modules_that_come_with_windows_are_loaded()
    {
        var output = new WindowsPowerShell(WindowsPowerShell.DefaultTimeout).Run("$env:PSModulePath", new Dictionary<string, string>());

        Assert.Equal(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\Modules"), output.Trim(), ignoreCase: true);
    }

    [Fact]
    public void A_failing_script_is_reported_with_its_reason()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            new WindowsPowerShell(WindowsPowerShell.DefaultTimeout).Run("throw 'the reason'; Write-Output done", new Dictionary<string, string>()));

        Assert.Contains("the reason", error.Message);
    }

    [Fact]
    public void A_script_that_takes_too_long_is_stopped()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            new WindowsPowerShell(TimeSpan.FromSeconds(1)).Run("Start-Sleep 60", new Dictionary<string, string>()));

        Assert.Contains("did not finish within 1 seconds", error.Message);
    }

    private static List<(string Script, string PolicyName)> CallsFor(string name)
    {
        var calls = new List<(string, string)>();
        var powerShell = new Mock<IWindowsPowerShell>();
        powerShell.Setup(p => p.Run(It.IsAny<string>(), It.IsAny<IReadOnlyDictionary<string, string>>()))
            .Callback((string script, IReadOnlyDictionary<string, string> values) => calls.Add((script, values["NV_POLICY"])))
            .Returns(string.Empty);

        var throttling = new QosThrottlingService(powerShell.Object);
        throttling.ApplyUploadLimit(name, 1000);
        throttling.RemoveUploadLimit(name);
        Assert.Equal(2, calls.Count);
        return calls;
    }
}
