using System.Text.Json;
using Microsoft.CodeAnalysis;

namespace AgentIde.Projects;

internal sealed record ProjectSpec(
    string ProjectPath,
    string AssemblyName,
    bool Executable,
    NullableContextOptions Nullable,
    string[] PreprocessorSymbols,
    string[] Usings,
    string[] CompileFiles,
    string[] ReferencePaths
);

internal static class ProjectCache
{
    const int SchemaVersion = 1;
    const string CacheFileName = "dotnet-ide.cache.json";

    public static ProjectSpec? TryLoadProject(string projectPath)
    {
        var fullPath = Path.GetFullPath(projectPath);
        foreach (var candidate in CandidateCachePaths(fullPath))
        {
            if (!File.Exists(candidate))
                continue;
            try
            {
                using var stream = File.OpenRead(candidate);
                using var doc = JsonDocument.Parse(stream);
                var root = doc.RootElement;
                if (
                    !root.TryGetProperty("version", out var version)
                    || version.GetInt32() != SchemaVersion
                )
                    continue;
                if (
                    !string.Equals(
                        root.GetProperty("projectPath").GetString(),
                        fullPath,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                    continue;
                if (!IsFresh(root))
                    continue;

                var spec = ReadSpec(root.GetProperty("spec"), fullPath);
                var projectDirPrefix =
                    Path.GetDirectoryName(fullPath)!.TrimEnd(Path.DirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                var allExternalExist = true;
                foreach (var file in spec.CompileFiles)
                {
                    if (
                        !file.StartsWith(projectDirPrefix, StringComparison.OrdinalIgnoreCase)
                        && !File.Exists(file)
                    )
                    {
                        allExternalExist = false;
                        break;
                    }
                }
                if (allExternalExist)
                    return spec;
            }
            catch
            {
                // Ignore corrupted or unreadable cache and fall back to MSBuild.
            }
        }
        return null;
    }

    public static void SaveProject(
        ProjectSpec spec,
        string? baseIntermediateOutputPath,
        IEnumerable<string> msbuildInputFiles
    )
    {
        try
        {
            var projectDir = Path.GetDirectoryName(spec.ProjectPath)!;
            var objDir = string.IsNullOrWhiteSpace(baseIntermediateOutputPath)
                ? Path.Combine(projectDir, "obj")
                : Path.GetFullPath(
                    baseIntermediateOutputPath.Replace('\\', Path.DirectorySeparatorChar),
                    projectDir
                );
            Directory.CreateDirectory(objDir);
            var cachePath = Path.Combine(objDir, CacheFileName);

            var watchedFiles = CollectWatchedFiles(spec.ProjectPath, msbuildInputFiles);
            var watchedDirs = CollectWatchedDirectories(projectDir);

            var tempPath = Path.Combine(objDir, $".{CacheFileName}.{Guid.NewGuid():N}.tmp");
            using (var stream = File.Create(tempPath))
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", SchemaVersion);
                writer.WriteString("projectPath", spec.ProjectPath);

                writer.WriteStartObject("spec");
                writer.WriteString("assemblyName", spec.AssemblyName);
                writer.WriteBoolean("executable", spec.Executable);
                writer.WriteNumber("nullable", (int)spec.Nullable);
                WriteStringArray(writer, "preprocessorSymbols", spec.PreprocessorSymbols);
                WriteStringArray(writer, "usings", spec.Usings);
                WriteStringArray(writer, "compileFiles", spec.CompileFiles);
                WriteStringArray(writer, "referencePaths", spec.ReferencePaths);
                writer.WriteEndObject();

                writer.WriteStartArray("watchedFiles");
                foreach (var (path, ticks, length) in watchedFiles)
                {
                    writer.WriteStartObject();
                    writer.WriteString("path", path);
                    writer.WriteNumber("ticks", ticks);
                    writer.WriteNumber("length", length);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();

                writer.WriteStartArray("watchedDirs");
                foreach (var (path, ticks) in watchedDirs)
                {
                    writer.WriteStartObject();
                    writer.WriteString("path", path);
                    writer.WriteNumber("ticks", ticks);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();

                writer.WriteEndObject();
            }
            File.Move(tempPath, cachePath, overwrite: true);
        }
        catch
        {
            // Caching is best-effort.
        }
    }

    public static string[]? TryLoadRuntimeReferences()
    {
        var cachePath = RuntimeCachePath();
        if (!File.Exists(cachePath))
            return null;
        try
        {
            using var stream = File.OpenRead(cachePath);
            using var doc = JsonDocument.Parse(stream);
            var root = doc.RootElement;
            if (
                !root.TryGetProperty("version", out var version)
                || version.GetInt32() != SchemaVersion
            )
                return null;
            var expectedRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? "";
            if (root.GetProperty("dotnetRoot").GetString() != expectedRoot)
                return null;
            var dirPath = root.GetProperty("referenceDirectory").GetString();
            if (string.IsNullOrEmpty(dirPath) || !Directory.Exists(dirPath))
                return null;
            if (
                Directory.GetLastWriteTimeUtc(dirPath).Ticks
                != root.GetProperty("dirTicks").GetInt64()
            )
                return null;
            var refs = ReadStringArray(root.GetProperty("references"));
            return refs.Length > 0 && File.Exists(refs[0]) ? refs : null;
        }
        catch
        {
            return null;
        }
    }

    public static void SaveRuntimeReferences(string referenceDirectory, string[] references)
    {
        try
        {
            var cachePath = RuntimeCachePath();
            var dir = Path.GetDirectoryName(cachePath)!;
            Directory.CreateDirectory(dir);
            var tempPath = Path.Combine(dir, $".runtime.{Guid.NewGuid():N}.tmp");
            using (var stream = File.Create(tempPath))
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", SchemaVersion);
                writer.WriteString(
                    "dotnetRoot",
                    Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? ""
                );
                writer.WriteString("referenceDirectory", referenceDirectory);
                writer.WriteNumber(
                    "dirTicks",
                    Directory.GetLastWriteTimeUtc(referenceDirectory).Ticks
                );
                WriteStringArray(writer, "references", references);
                writer.WriteEndObject();
            }
            File.Move(tempPath, cachePath, overwrite: true);
        }
        catch
        {
            // Caching is best-effort.
        }
    }

    static string RuntimeCachePath() =>
        Path.Combine(Path.GetTempPath(), "dotnet-ide", "runtime-refs-v1.json");

    static IEnumerable<string> CandidateCachePaths(string fullProjectPath)
    {
        var projectDir = Path.GetDirectoryName(fullProjectPath)!;
        var projectName = Path.GetFileNameWithoutExtension(fullProjectPath);

        // Standard obj/ directory next to the .csproj
        yield return Path.Combine(projectDir, "obj", CacheFileName);

        // .NET UseArtifactsOutput=true standard layout: <root>/artifacts/obj/<ProjectName>/
        for (var current = projectDir; !string.IsNullOrEmpty(current); )
        {
            var artifactsObj = Path.Combine(
                current,
                "artifacts",
                "obj",
                projectName,
                CacheFileName
            );
            yield return artifactsObj;
            var parent = Path.GetDirectoryName(current);
            if (parent == current)
                break;
            current = parent;
        }
    }

    static bool IsFresh(JsonElement root)
    {
        foreach (var item in root.GetProperty("watchedFiles").EnumerateArray())
        {
            var path = item.GetProperty("path").GetString()!;
            var info = new FileInfo(path);
            if (
                !info.Exists
                || info.LastWriteTimeUtc.Ticks != item.GetProperty("ticks").GetInt64()
                || info.Length != item.GetProperty("length").GetInt64()
            )
                return false;
        }
        foreach (var item in root.GetProperty("watchedDirs").EnumerateArray())
        {
            var path = item.GetProperty("path").GetString()!;
            if (
                !Directory.Exists(path)
                || Directory.GetLastWriteTimeUtc(path).Ticks != item.GetProperty("ticks").GetInt64()
            )
                return false;
        }
        return true;
    }

    static List<(string Path, long Ticks, long Length)> CollectWatchedFiles(
        string projectPath,
        IEnumerable<string> msbuildInputFiles
    )
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { projectPath };
        foreach (var file in msbuildInputFiles)
        {
            if (!string.IsNullOrWhiteSpace(file))
                paths.Add(Path.GetFullPath(file));
        }
        for (var current = Path.GetDirectoryName(projectPath); !string.IsNullOrEmpty(current); )
        {
            var globalJson = Path.Combine(current, "global.json");
            if (File.Exists(globalJson))
                paths.Add(globalJson);
            var parent = Path.GetDirectoryName(current);
            if (parent == current)
                break;
            current = parent;
        }

        var result = new List<(string, long, long)>(paths.Count);
        foreach (var path in paths)
        {
            var info = new FileInfo(path);
            if (info.Exists)
                result.Add((path, info.LastWriteTimeUtc.Ticks, info.Length));
        }
        return result;
    }

    static List<(string Path, long Ticks)> CollectWatchedDirectories(string projectDir)
    {
        var result = new List<(string, long)>();
        var stack = new Stack<string>();
        stack.Push(projectDir);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            result.Add((current, Directory.GetLastWriteTimeUtc(current).Ticks));
            foreach (var child in Directory.EnumerateDirectories(current))
            {
                var name = Path.GetFileName(child);
                if (
                    name is "bin" or "obj" or "artifacts" or "node_modules"
                    || name.StartsWith('.')
                    || File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint)
                )
                    continue;
                stack.Push(child);
            }
        }
        return result;
    }

    static ProjectSpec ReadSpec(JsonElement element, string projectPath) =>
        new(
            projectPath,
            element.GetProperty("assemblyName").GetString()!,
            element.GetProperty("executable").GetBoolean(),
            (NullableContextOptions)element.GetProperty("nullable").GetInt32(),
            ReadStringArray(element.GetProperty("preprocessorSymbols")),
            ReadStringArray(element.GetProperty("usings")),
            ReadStringArray(element.GetProperty("compileFiles")),
            ReadStringArray(element.GetProperty("referencePaths"))
        );

    static string[] ReadStringArray(JsonElement element)
    {
        var list = new string[element.GetArrayLength()];
        int i = 0;
        foreach (var item in element.EnumerateArray())
            list[i++] = item.GetString()!;
        return list;
    }

    static void WriteStringArray(Utf8JsonWriter writer, string name, string[] values)
    {
        writer.WriteStartArray(name);
        foreach (var value in values)
            writer.WriteStringValue(value);
        writer.WriteEndArray();
    }
}
