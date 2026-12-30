namespace Sonar.Core;

internal static class SafeFile
{
    /// <summary>Writes to a temporary file first, so a failure part way cannot damage an existing file.</summary>
    /// <param name="write">Given the temporary file's path, writes the whole contents.</param>
    public static void Replace(string path, Action<string> write)
    {
        string full = Path.GetFullPath(path), temporary = full + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        write(temporary);
        File.Move(temporary, full, overwrite: true);
    }
}
