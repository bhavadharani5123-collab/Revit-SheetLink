// Polyfill required for C# 9 'init' property setters on .NET Framework 4.8 (Revit 2023 / 2024).
// The compiler emits a reference to this type for every init accessor; on .NET 5+ it is
// provided by the runtime, but on netfx it must be supplied in source.

#if NETFRAMEWORK
namespace System.Runtime.CompilerServices
{
    /// <summary>Reserved for use by the C# compiler. Do not use.</summary>
    internal static class IsExternalInit { }
}
#endif
