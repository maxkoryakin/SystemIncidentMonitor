using System.Reflection;
using Xunit;

namespace SystemIncidentMonitor.Infrastructure.Tests.Architecture;

public sealed class InfrastructureAssemblyTests
{
    public static TheoryData<string> InfrastructureAssemblyNames =>
        new()
        {
            "SystemIncidentMonitor.Infrastructure.Export",
            "SystemIncidentMonitor.Infrastructure.Persistence",
            "SystemIncidentMonitor.Infrastructure.Windows",
        };

    [Theory]
    [MemberData(nameof(InfrastructureAssemblyNames))]
    public void InfrastructureAssemblyLoads(string assemblyName)
    {
        Assembly assembly = Assembly.Load(assemblyName);

        Assert.Equal(assemblyName, assembly.GetName().Name);
    }

    [Fact]
    public void WindowsCollectorsDoNotReferencePersistence()
    {
        Assembly windowsAssembly = Assembly.Load(
            "SystemIncidentMonitor.Infrastructure.Windows");

        Assert.DoesNotContain(
            windowsAssembly.GetReferencedAssemblies(),
            reference =>
                reference.Name ==
                "SystemIncidentMonitor.Infrastructure.Persistence");
    }
}
