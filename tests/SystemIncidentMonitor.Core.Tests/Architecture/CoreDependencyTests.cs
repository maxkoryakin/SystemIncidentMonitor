using System.Reflection;
using Xunit;

namespace SystemIncidentMonitor.Core.Tests.Architecture;

public sealed class CoreDependencyTests
{
    private static readonly string[] ForbiddenReferences =
    [
        "Microsoft.Data.Sqlite",
        "PresentationCore",
        "PresentationFramework",
        "System.Xaml",
        "WindowsBase",
    ];

    [Fact]
    public void CoreAssemblyHasNoUiPersistenceOrWindowsImplementationReferences()
    {
        Assembly coreAssembly = Assembly.Load("SystemIncidentMonitor.Core");
        string[] referencedAssemblies = coreAssembly
            .GetReferencedAssemblies()
            .Select(name => name.Name ?? string.Empty)
            .ToArray();

        Assert.DoesNotContain(
            referencedAssemblies,
            reference => ForbiddenReferences.Contains(
                reference,
                StringComparer.Ordinal));
    }
}
