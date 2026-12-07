using System;
using System.IO;
using System.Xml.Linq;
using Godot;
using Environment = System.Environment;

namespace GodotTools.Internals
{
    /// <summary>
    /// Exposes the NuGet packages bundled with this editor build (or a user-configured
    /// directory) to C# projects that use a version of <c>Godot.NET.Sdk</c> which the NuGet
    /// feed cannot resolve, like the version of a custom Godot build.
    /// </summary>
    /// <remarks>
    /// A project is only configured when the NuGet packages folder doesn't have the required
    /// SDK version yet, and only when the packages directory actually contains it. The source
    /// is added to the project's own <c>NuGet.config</c> file, which is where the .NET SDK
    /// looks for it while resolving the <c>Godot.NET.Sdk</c> of the project.
    /// </remarks>
    public static class LocalNuGetSource
    {
        private const string PackageSourceName = "GodotCustomBuild";
        private const string GodotSdkPackageId = "Godot.NET.Sdk";
        private const string ConfigFileName = "NuGet.config";

        /// <summary>
        /// Directory containing the local NuGet packages. When the editor setting is empty,
        /// the packages bundled with this editor build are used.
        /// </summary>
        public static string GetPackagesDirectory()
        {
            string configured = EditorInterface.Singleton.GetEditorSettings()
                .GetSetting(GodotSharpEditor.Settings.LocalNuGetSourceDir).AsString();

            if (!string.IsNullOrEmpty(configured))
                return configured.Trim();

            return Path.Combine(GodotSharpDirs.DataEditorToolsDir, "nupkgs");
        }

        /// <summary>
        /// Adds the local packages directory as a NuGet source to the current project when the
        /// project's <c>Godot.NET.Sdk</c> version is not available in the NuGet packages folder.
        /// </summary>
        public static void UpdateForProject()
        {
            try
            {
                string projectPath = GodotSharpDirs.ProjectCsProjPath;
                string? projectDir = Path.GetDirectoryName(projectPath);

                if (string.IsNullOrEmpty(projectDir))
                    return;

                string? sdkVersion = GetGodotSdkVersion(projectPath);
                if (string.IsNullOrEmpty(sdkVersion))
                    return;

                // NuGet can resolve the SDK version by itself, no need for a local source.
                if (IsPackageRestored(GodotSdkPackageId, sdkVersion))
                    return;

                string packagesDir = GetPackagesDirectory();
                if (!Directory.Exists(packagesDir))
                    return;

                if (!File.Exists(Path.Combine(packagesDir, $"{GodotSdkPackageId}.{sdkVersion}.nupkg")))
                    return;

                WriteConfig(Path.Combine(projectDir, ConfigFileName), packagesDir);
            }
            catch (Exception e)
            {
                GD.PushWarning($"Failed to add the local NuGet source to the C# project: {e.Message}");
            }
        }

        private static string? GetGodotSdkVersion(string projectPath)
        {
            XDocument document;

            try
            {
                document = XDocument.Load(projectPath);
            }
            catch (Exception)
            {
                return null;
            }

            XElement? root = document.Root;
            if (root == null)
                return null;

            // Current style: <Project Sdk="Godot.NET.Sdk/{version}">
            string? sdk = (string?)root.Attribute("Sdk");
            if (sdk != null)
            {
                string prefix = $"{GodotSdkPackageId}/";
                int index = sdk.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
                if (index >= 0)
                    return sdk.Substring(index + prefix.Length).Trim();
            }

            // Old style: <Project><Sdk Name="Godot.NET.Sdk" Version="{version}" /></Project>
            XNamespace ns = root.Name.Namespace;
            foreach (XElement sdkElement in root.Elements(ns + "Sdk"))
            {
                if (string.Equals((string?)sdkElement.Attribute("Name"), GodotSdkPackageId,
                        StringComparison.OrdinalIgnoreCase))
                    return ((string?)sdkElement.Attribute("Version"))?.Trim();
            }

            return null;
        }

        private static bool IsPackageRestored(string packageId, string version)
        {
            string? packagesRoot = Environment.GetEnvironmentVariable("NUGET_PACKAGES");

            if (string.IsNullOrEmpty(packagesRoot))
            {
                packagesRoot = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".nuget", "packages");
            }

            return Directory.Exists(Path.Combine(packagesRoot, packageId.ToLowerInvariant(), version));
        }

        private static void WriteConfig(string configPath, string packagesDir)
        {
            XDocument document;

            if (File.Exists(configPath))
            {
                try
                {
                    document = XDocument.Load(configPath);
                }
                catch (Exception)
                {
                    // Never overwrite a config file we can't understand.
                    return;
                }
            }
            else
            {
                document = new XDocument(new XElement("configuration"));
            }

            XElement? root = document.Root;
            if (root == null)
                return;

            XNamespace ns = root.Name.Namespace;

            XElement? packageSources = root.Element(ns + "packageSources");
            if (packageSources == null)
            {
                packageSources = new XElement(ns + "packageSources");
                root.Add(packageSources);
            }

            XElement? existingSource = null;

            foreach (XElement packageSource in packageSources.Elements(ns + "add"))
            {
                string key = (string?)packageSource.Attribute("key") ?? "";
                if (key != PackageSourceName)
                    continue;

                existingSource = packageSource;

                if (SameDirectory((string?)packageSource.Attribute("value"), packagesDir))
                    return;

                break;
            }

            if (existingSource != null)
            {
                existingSource.SetAttributeValue("value", packagesDir);
            }
            else
            {
                packageSources.Add(new XElement(ns + "add",
                    new XAttribute("key", PackageSourceName),
                    new XAttribute("value", packagesDir)));
            }

            document.Save(configPath);
        }

        private static bool SameDirectory(string? left, string right)
        {
            if (string.IsNullOrEmpty(left))
                return false;

            try
            {
                return string.Equals(
                    Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar),
                    Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
