using System.Text;

namespace AgentIde.Editing;

internal sealed record SourceChange(string Path, string Before, string After)
{
    readonly string _temporary = $"{Path}.{Guid.NewGuid():N}.tmp";
    readonly string _backup = $"{Path}.{Guid.NewGuid():N}.bak";

    UTF8Encoding Check()
    {
        if (
            (File.GetAttributes(Path) & (FileAttributes.ReadOnly | FileAttributes.ReparsePoint))
            != 0
        )
            throw new IOException($"Refusing to replace read-only file or link: {Path}");
        var bytes = File.ReadAllBytes(Path);
        var bom = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        var encoding = new UTF8Encoding(bom, throwOnInvalidBytes: true);
        if (encoding.GetString(bytes.AsSpan(encoding.Preamble.Length)) != Before)
            throw new IOException($"Source changed or is not UTF-8: {Path}");
        return encoding;
    }

    public static void Commit(List<SourceChange> files)
    {
        var committed = new Stack<SourceChange>();
        try
        {
            foreach (var file in files)
            {
                var encoding = file.Check();
                using var stream = new FileStream(
                    file._temporary,
                    FileMode.CreateNew,
                    FileAccess.Write
                );
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(file._temporary, File.GetUnixFileMode(file.Path));
                using var writer = new StreamWriter(stream, encoding);
                writer.Write(file.After);
            }
            foreach (var file in files)
            {
                file.Check();
                File.Replace(file._temporary, file.Path, file._backup);
                committed.Push(file);
            }
        }
        catch
        {
            foreach (var file in committed)
            {
                if (File.ReadAllText(file.Path) != file.After)
                    throw new IOException(
                        $"Concurrent edit detected. Original saved at {file._backup}"
                    );
                File.Move(file._backup, file.Path, overwrite: true);
            }
            throw;
        }
        finally
        {
            foreach (var file in files)
                File.Delete(file._temporary);
        }
        foreach (var file in committed)
            File.Delete(file._backup);
    }
}
