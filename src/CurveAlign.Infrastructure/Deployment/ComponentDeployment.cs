// SPDX-License-Identifier: GPL-3.0-only
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CurveAlign.Infrastructure.Deployment;

public sealed record ComponentDeploymentResult(
    string ComponentRoot,
    string? DotnetRoot,
    bool IsEmbeddedBundle);

public static class ComponentDeployment
{
    public const string BundleResourceName = "CurveAlign.Components.zip";
    private const int ManifestSchemaVersion = 2;
    private const long MaximumExpandedBytes = 1024L * 1024 * 1024;

    public static ComponentDeploymentResult Prepare(
        Assembly resourceAssembly,
        string fallbackRoot,
        string? cacheRoot = null)
    {
        ArgumentNullException.ThrowIfNull(resourceAssembly);
        fallbackRoot = Path.GetFullPath(fallbackRoot);
        using var resource = resourceAssembly.GetManifestResourceStream(BundleResourceName);
        if (resource is null)
            return new ComponentDeploymentResult(fallbackRoot, null, false);
        cacheRoot ??= Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CurveAlign",
            "components");
        return Deploy(resource, cacheRoot);
    }

    public static ComponentDeploymentResult Deploy(Stream bundle, string cacheRoot)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        if (!bundle.CanRead)
            throw new InvalidDataException("The embedded component bundle is unreadable.");

        MemoryStream? buffered = null;
        var source = bundle;
        if (source.CanSeek)
            source.Position = 0;
        if (!source.CanSeek)
        {
            buffered = new MemoryStream();
            source.CopyTo(buffered);
            buffered.Position = 0;
            source = buffered;
        }

        try
        {
            var bundleHash = Convert.ToHexString(SHA256.HashData(source)).ToLowerInvariant();
            source.Position = 0;
            using var archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
            var entries = ReadEntries(archive);
            var manifestEntry = entries.GetValueOrDefault("components.manifest.json")
                                ?? throw new InvalidDataException(
                                    "The component bundle manifest is missing.");
            ComponentManifest manifest;
            using (var manifestStream = manifestEntry.Open())
            {
                manifest = JsonSerializer.Deserialize<ComponentManifest>(manifestStream)
                           ?? throw new InvalidDataException(
                               "The component bundle manifest is empty.");
            }
            ValidateManifest(manifest, entries);

            cacheRoot = Path.GetFullPath(cacheRoot);
            Persistence.MachineOnlyFileAcl.RejectReparsePoints(cacheRoot);
            Directory.CreateDirectory(cacheRoot);
            var deploymentRoot = Path.Combine(cacheRoot, bundleHash);
            if (!ValidateDeployment(deploymentRoot, manifest))
            {
                RemoveDeployment(deploymentRoot, cacheRoot);
                ExtractDeployment(entries, manifest, deploymentRoot, cacheRoot);
                if (!ValidateDeployment(deploymentRoot, manifest))
                    throw new InvalidDataException(
                        "The extracted component bundle failed integrity verification.");
            }

            return new ComponentDeploymentResult(deploymentRoot, null, true);
        }
        finally
        {
            buffered?.Dispose();
        }
    }

    private static Dictionary<string, ZipArchiveEntry> ReadEntries(ZipArchive archive)
    {
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            var path = NormalizePath(entry.FullName);
            if (path.Length == 0 || path.EndsWith('/'))
                continue;
            ValidateRelativePath(path);
            if (!entries.TryAdd(path, entry))
                throw new InvalidDataException(
                    $"The component bundle contains a duplicate entry: {path}");
        }
        return entries;
    }

    private static void ValidateManifest(
        ComponentManifest manifest,
        Dictionary<string, ZipArchiveEntry> entries)
    {
        if (manifest.SchemaVersion != ManifestSchemaVersion ||
            manifest.Framework != "net10.0-windows")
            throw new InvalidDataException("Unsupported component bundle manifest.");
        if (manifest.Files.Count == 0)
            throw new InvalidDataException("The component bundle contains no files.");

        var expectedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long expandedBytes = 0;
        foreach (var file in manifest.Files)
        {
            file.Path = NormalizePath(file.Path);
            ValidateRelativePath(file.Path);
            if (!file.Path.StartsWith("sensor-helper/", StringComparison.Ordinal) &&
                !file.Path.StartsWith("workload-helper/", StringComparison.Ordinal) &&
                !file.Path.StartsWith("third_party/ryzen-smu-cli/", StringComparison.Ordinal))
                throw new InvalidDataException("Unexpected component location.");
            if (Path.GetFileName(file.Path).StartsWith("inpout", StringComparison.OrdinalIgnoreCase) ||
                file.Path.EndsWith(".sys", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Driver payloads are not allowed in the component bundle.");
            if (!expectedPaths.Add(file.Path))
                throw new InvalidDataException(
                    $"The component manifest contains a duplicate path: {file.Path}");
            if (file.Length < 0 ||
                file.Sha256.Length != 64 ||
                file.Sha256.Any(character => !Uri.IsHexDigit(character)))
                throw new InvalidDataException(
                    $"The component manifest contains invalid metadata for {file.Path}.");
            expandedBytes = checked(expandedBytes + file.Length);
            if (expandedBytes > MaximumExpandedBytes)
                throw new InvalidDataException("The component bundle is too large.");
            if (!entries.TryGetValue(file.Path, out var entry) || entry.Length != file.Length)
                throw new InvalidDataException(
                    $"The component bundle does not match its manifest: {file.Path}");
        }

        foreach (var required in new[]
                 {
                     "sensor-helper/CurveAlign.SensorHelper.exe",
                     "workload-helper/CurveAlign.WorkloadHelper.exe",
                     "third_party/ryzen-smu-cli/ryzen-smu-cli.exe",
                     "third_party/ryzen-smu-cli/ZenStates-Core.dll"
                 })
        {
            if (!expectedPaths.Contains(required))
                throw new InvalidDataException($"Required component missing: {required}");
        }

        var unexpected = entries.Keys
            .Where(path =>
                !path.Equals("components.manifest.json", StringComparison.OrdinalIgnoreCase) &&
                !expectedPaths.Contains(path))
            .ToArray();
        if (unexpected.Length != 0)
            throw new InvalidDataException(
                $"The component bundle contains an unlisted file: {unexpected[0]}");
    }

    private static bool ValidateDeployment(
        string deploymentRoot,
        ComponentManifest manifest)
    {
        if (!Directory.Exists(deploymentRoot) ||
            HasReparsePoint(deploymentRoot))
            return false;
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(
                         deploymentRoot,
                         "*",
                         SearchOption.AllDirectories))
            {
                if (HasReparsePoint(directory))
                    return false;
            }

            var expected = manifest.Files
                .Select(file => NormalizePath(file.Path))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var actual = Directory.EnumerateFiles(
                    deploymentRoot,
                    "*",
                    SearchOption.AllDirectories)
                .Select(path => NormalizePath(Path.GetRelativePath(deploymentRoot, path)))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!actual.SetEquals(expected))
                return false;

            foreach (var file in manifest.Files)
            {
                var path = ResolvePath(deploymentRoot, file.Path);
                if (!File.Exists(path) ||
                    HasReparsePoint(path) ||
                    new FileInfo(path).Length != file.Length)
                    return false;
                using var stream = File.OpenRead(path);
                var hash = Convert.ToHexString(SHA256.HashData(stream));
                if (!hash.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void ExtractDeployment(
        Dictionary<string, ZipArchiveEntry> entries,
        ComponentManifest manifest,
        string deploymentRoot,
        string cacheRoot)
    {
        var stagingRoot = Path.Combine(cacheRoot, ".staging-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stagingRoot);
        try
        {
            foreach (var file in manifest.Files)
            {
                var destination = ResolvePath(stagingRoot, file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                using var input = entries[file.Path].Open();
                using var output = new FileStream(
                    destination,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None);
                input.CopyTo(output);
            }
            Directory.Move(stagingRoot, deploymentRoot);
        }
        catch
        {
            if (Directory.Exists(stagingRoot))
                Directory.Delete(stagingRoot, recursive: true);
            throw;
        }
    }

    private static void RemoveDeployment(string deploymentRoot, string cacheRoot)
    {
        var expectedParent = Path.GetFullPath(cacheRoot)
            .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var target = Path.GetFullPath(deploymentRoot);
        if (!target.StartsWith(expectedParent, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Refusing to remove a component path outside the cache.");
        if (Directory.Exists(target))
            Directory.Delete(target, recursive: true);
    }

    private static string ResolvePath(string root, string relativePath)
    {
        ValidateRelativePath(relativePath);
        var rootPrefix = Path.GetFullPath(root)
            .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(
            root,
            NormalizePath(relativePath).Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A component path escapes the deployment directory.");
        return path;
    }

    private static void ValidateRelativePath(string path)
    {
        path = NormalizePath(path);
        if (string.IsNullOrWhiteSpace(path) ||
            path.StartsWith('/') || path.Contains(':') ||
            Path.IsPathRooted(path) ||
            path.Split('/').Any(segment => segment is "" or "." or ".."))
            throw new InvalidDataException($"Invalid component path: {path}");
    }

    private static string NormalizePath(string path) =>
        path.Replace('\\', '/').Trim();

    private static bool HasReparsePoint(string path) =>
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private sealed class ComponentManifest
    {
        [JsonPropertyName("schema_version")]
        public int SchemaVersion { get; init; }

        [JsonPropertyName("framework")]
        public string Framework { get; init; } = "";

        [JsonPropertyName("files")]
        public List<ComponentFile> Files { get; init; } = [];
    }

    private sealed class ComponentFile
    {
        [JsonPropertyName("path")]
        public string Path { get; set; } = "";

        [JsonPropertyName("length")]
        public long Length { get; init; }

        [JsonPropertyName("sha256")]
        public string Sha256 { get; init; } = "";
    }
}
