using System.Reflection;
using Xunit;

namespace SystemIncidentMonitor.Application.Tests.Architecture;

public sealed class ApplicationDependencyTests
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
    public void ApplicationAssemblyHasNoUiOrPersistenceImplementationReferences()
    {
        Assembly applicationAssembly =
            Assembly.Load("SystemIncidentMonitor.Application");
        string[] referencedAssemblies = applicationAssembly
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
