// Compiler support types that .NET Framework 4.8 does not ship.
// `init` accessors and records need System.Runtime.CompilerServices.IsExternalInit.
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}
