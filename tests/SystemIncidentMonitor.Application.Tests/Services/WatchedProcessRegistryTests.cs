using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Application.Services;
using Xunit;

namespace SystemIncidentMonitor.Application.Tests.Services;

public sealed class WatchedProcessRegistryTests
{
    [Fact]
    public async Task AddNormalizesSignalsAndRemoveIsCaseInsensitive()
    {
        var registry = new WatchedProcessRegistry(
            new WatchedProcessRegistryOptions());
        Task<WatchedProcessSnapshot> changed = registry
            .WaitForChangeAsync(
                registry.GetSnapshot().Revision,
                TestContext.Current.CancellationToken)
            .AsTask();

        Assert.True(
            registry.TryAdd(
                " Notepad ",
                out string? normalized,
                out string? validationError));
        Assert.Equal("Notepad.exe", normalized);
        Assert.Null(validationError);

        WatchedProcessSnapshot snapshot = await changed;
        Assert.Equal(["Notepad.exe"], snapshot.ExecutableNames);
        Assert.True(registry.Remove("NOTEPAD.EXE"));
        Assert.Empty(registry.GetSnapshot().ExecutableNames);
    }

    [Theory]
    [InlineData("")]
    [InlineData(@"C:\Windows\notepad.exe")]
    [InlineData("bad/name.exe")]
    [InlineData("bad|name.exe")]
    public void InvalidOrPathLikeNamesAreRejected(string value)
    {
        var registry = new WatchedProcessRegistry(
            new WatchedProcessRegistryOptions());

        Assert.False(
            registry.TryAdd(
                value,
                out string? normalized,
                out string? validationError));
        Assert.Null(normalized);
        Assert.False(string.IsNullOrWhiteSpace(validationError));
        Assert.Empty(registry.GetSnapshot().ExecutableNames);
    }

    [Fact]
    public void RegistryIsBoundedAndRejectsDuplicates()
    {
        var registry = new WatchedProcessRegistry(
            new WatchedProcessRegistryOptions(
                maximumWatchedProcesses: 1));

        Assert.True(
            registry.TryAdd("one.exe", out _, out _));
        Assert.False(
            registry.TryAdd("ONE.EXE", out _, out string? duplicate));
        Assert.Contains(
            "already",
            duplicate,
            StringComparison.OrdinalIgnoreCase);
        Assert.False(
            registry.TryAdd("two.exe", out _, out string? full));
        Assert.Contains(
            "No more than 1",
            full,
            StringComparison.Ordinal);
    }
}
