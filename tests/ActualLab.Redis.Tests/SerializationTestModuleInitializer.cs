namespace ActualLab.Tests;

#pragma warning disable CA2255

internal static class SerializationTestModuleInitializer
{
    [ModuleInitializer]
    internal static void Initialize()
        => SerializationTestInitializer.Initialize();
}
