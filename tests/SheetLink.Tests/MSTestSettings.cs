using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace SheetLink.Tests;

public static class TestAssemblyInit
{
    [ModuleInitializer]
    public static void Initialize()
    {
        AssemblyLoadContext.Default.Resolving += (context, assemblyName) =>
        {
            if (string.Equals(assemblyName.Name, "RevitAPI", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(assemblyName.Name, "RevitAPIUI", StringComparison.OrdinalIgnoreCase))
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string localDll = Path.Combine(baseDir, assemblyName.Name + ".dll");
                if (File.Exists(localDll))
                {
                    try { return context.LoadFromAssemblyPath(localDll); } catch { }
                }

                string nugetPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    @".nuget\packages\nice3point.revit.api.revitapi\2025.4.60\ref\net8.0-windows7.0",
                    assemblyName.Name + ".dll");
                if (File.Exists(nugetPath))
                {
                    try { return context.LoadFromAssemblyPath(nugetPath); } catch { }
                }

                string revitPath = @"C:\Program Files\Autodesk\Revit 2025";
                string dllPath = Path.Combine(revitPath, assemblyName.Name + ".dll");
                if (File.Exists(dllPath))
                {
                    try { return context.LoadFromAssemblyPath(dllPath); } catch { }
                }
            }
            return null;
        };

        AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
        {
            var requestedName = new AssemblyName(args.Name).Name;
            if (string.Equals(requestedName, "RevitAPI", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(requestedName, "RevitAPIUI", StringComparison.OrdinalIgnoreCase))
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string localDll = Path.Combine(baseDir, requestedName + ".dll");
                if (File.Exists(localDll))
                {
                    try { return Assembly.LoadFrom(localDll); } catch { }
                }

                string nugetPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    @".nuget\packages\nice3point.revit.api.revitapi\2025.4.60\ref\net8.0-windows7.0",
                    requestedName + ".dll");
                if (File.Exists(nugetPath))
                {
                    try { return Assembly.LoadFrom(nugetPath); } catch { }
                }

                string revitPath = @"C:\Program Files\Autodesk\Revit 2025";
                string dllPath = Path.Combine(revitPath, requestedName + ".dll");
                if (File.Exists(dllPath))
                {
                    try { return Assembly.LoadFrom(dllPath); } catch { }
                }
            }
            return null;
        };
    }
}
