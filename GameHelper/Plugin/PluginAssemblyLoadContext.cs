// <copyright file="PluginAssemblyLoadContext.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Plugin
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Runtime.Loader;
    using GameOffsets;

    /// <summary>
    ///     Collectible load context of one plugin. Plugin assemblies are loaded from memory so their files
    ///     are never locked; native DLLs inside a plugin folder are not supported.
    /// </summary>
    internal class PluginAssemblyLoadContext : AssemblyLoadContext
    {
        private static readonly IReadOnlyDictionary<string, Assembly> SharedAssemblies =
            new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase)
            {
                [typeof(IPCore).Assembly.GetName().Name!] = typeof(IPCore).Assembly,
                [typeof(GameProcessDetails).Assembly.GetName().Name!] = typeof(GameProcessDetails).Assembly,
            };

        // File names (without extension) of the host's trusted platform assemblies.
        private static readonly HashSet<string> HostAssemblyNames = ReadHostAssemblyNames();

        private readonly AssemblyDependencyResolver resolver;
        internal string PluginDirectory { get; }

        public PluginAssemblyLoadContext(string assemblyLocation)
            : base(isCollectible: true)
        {
            this.PluginDirectory = Path.GetDirectoryName(assemblyLocation)!;
            this.resolver = new AssemblyDependencyResolver(assemblyLocation);
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            var name = assemblyName.Name;
            if (name == null)
            {
                return null;
            }

            if (SharedAssemblies.TryGetValue(name, out var sharedAssembly))
            {
                return sharedAssembly;
            }

            // The host's copy wins over a plugin-shipped duplicate (null = fall back to the default context).
            if (HostAssemblyNames.Contains(name) ||
                AssemblyLoadContext.Default.Assemblies.Any(a => string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }

            if (name != Path.GetFileName(name))
            {
                return null;
            }

            if (!string.IsNullOrEmpty(assemblyName.CultureName) &&
                name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase))
            {
                var satellitePath = this.FindSatelliteAssembly(name, assemblyName.CultureName);
                return satellitePath == null ? null : LoadFromFiles(this, satellitePath);
            }

            var dllPath = this.resolver.ResolveAssemblyToPath(assemblyName) ?? Path.Join(this.PluginDirectory, name + ".dll");
            if (!File.Exists(dllPath))
            {
                return null;
            }

            return LoadFromFiles(this, dllPath);
        }

        /// <summary>Reads the DLL (and its .pdb, if present) into memory and loads it into the context.</summary>
        internal static Assembly LoadFromFiles(AssemblyLoadContext context, string dllPath)
        {
            var dllBytes = File.ReadAllBytes(dllPath);
            var pdbPath = Path.ChangeExtension(dllPath, ".pdb");
            var pdbBytes = File.Exists(pdbPath) ? File.ReadAllBytes(pdbPath) : null;
            using var dll = new MemoryStream(dllBytes);
            if (pdbBytes == null)
            {
                return context.LoadFromStream(dll);
            }

            using var pdb = new MemoryStream(pdbBytes);
            return context.LoadFromStream(dll, pdb);
        }

        // Probes <pluginDir>\<culture>\<name>.dll for the exact culture only: ResourceManager walks the
        // parent-culture chain itself, and returning a parent culture's assembly for a child request
        // would hand the runtime an assembly whose culture does not match the request.
        private string? FindSatelliteAssembly(string name, string cultureName)
        {
            CultureInfo culture;
            try
            {
                culture = CultureInfo.GetCultureInfo(cultureName);
            }
            catch (CultureNotFoundException)
            {
                return null;
            }

            if (string.IsNullOrEmpty(culture.Name))
            {
                return null;
            }

            var path = Path.Join(this.PluginDirectory, culture.Name, name + ".dll");
            return File.Exists(path) ? path : null;
        }

        private static HashSet<string> ReadHostAssemblyNames()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
            {
                foreach (var path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                {
                    names.Add(Path.GetFileNameWithoutExtension(path));
                }
            }

            return names;
        }
    }
}
