using System.Reflection;

// Version attributes come from the shared ReleaseAttributes.cs (AppIdentity.Version = Release.Version).
[assembly: AssemblyTitle("Anvil Aide")]
[assembly: AssemblyProduct("Anvil Aide")]

namespace AnvilAide.App
{
    /// <summary>The single authoritative version. Keep it equal to the newest heading in CHANGELOG.md.</summary>
    public static class Release
    {
        public const string Version = "0.6.18";
    }
}
