namespace DottoressaIorio.Services.Tests;

[CollectionDefinition(nameof(ProcessEnvironmentCollection), DisableParallelization = true)]
public sealed class ProcessEnvironmentCollection
{
}

internal sealed class ProcessEnvironmentScope(params string[] names) : IDisposable
{
    private readonly Dictionary<string, string?> original =
        names.ToDictionary(name => name, name => Environment.GetEnvironmentVariable(name));

    public void Dispose()
    {
        foreach (var (name, value) in original)
            Environment.SetEnvironmentVariable(name, value);
    }
}
