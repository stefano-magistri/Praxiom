namespace DottoressaIorio.Services.Backup;

// The linked service enumerates the parent of UserProfile even with a fully qualified mirror.
// Scope this lookup to the current test flow. Never fall back to the machine's profiles.
internal static class Environment
{
    private static readonly AsyncLocal<string?> Profile = new();

    public static IDisposable UseTestProfile(string root)
    {
        var profiles = Directory.CreateDirectory(Path.Combine(root, "profiles"));
        var user = profiles.CreateSubdirectory("user");
        Assert.False(profiles.Attributes.HasFlag(FileAttributes.ReparsePoint));
        Assert.False(user.Attributes.HasFlag(FileAttributes.ReparsePoint));
        Assert.Null(Profile.Value);
        Profile.Value = user.FullName;
        return new ResetProfile();
    }

    public enum SpecialFolder { UserProfile }

    public static string GetFolderPath(SpecialFolder folder) =>
        Profile.Value ?? throw new InvalidOperationException("Missing isolated backup profile.");

    public static string? GetEnvironmentVariable(string name) => System.Environment.GetEnvironmentVariable(name);

    private sealed class ResetProfile : IDisposable
    {
        public void Dispose() => Profile.Value = null;
    }
}
