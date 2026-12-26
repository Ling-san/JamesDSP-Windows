using System.IO.Compression;

namespace JamesDSP.Core;

public static class BackupManager
{
    private static readonly string[] BackupSubdirs = ["presets", "device_profiles", "liveprog", "vdc_generated"];
    private static readonly string[] BackupFiles = ["audio.conf", "device_profiles.json"];

    public static int CreateBackupZip(string zipPath)
    {
        string dataDir = JamesDspPaths.DataDirectory;
        Directory.CreateDirectory(dataDir);
        string? outDir = Path.GetDirectoryName(zipPath);
        if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

        if (File.Exists(zipPath)) File.Delete(zipPath);

        int count = 0;
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);

        foreach (var file in BackupFiles)
        {
            string full = Path.Combine(dataDir, file);
            if (File.Exists(full))
            {
                zip.CreateEntryFromFile(full, file, CompressionLevel.Optimal);
                count++;
            }
        }

        foreach (var sub in BackupSubdirs)
        {
            string fullSub = Path.Combine(dataDir, sub);
            if (!Directory.Exists(fullSub)) continue;
            foreach (var f in Directory.EnumerateFiles(fullSub, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(dataDir, f).Replace('\\', '/');
                zip.CreateEntryFromFile(f, rel, CompressionLevel.Optimal);
                count++;
            }
        }
        return count;
    }

    public static int RestoreBackupZip(string zipPath)
    {
        if (!File.Exists(zipPath))
            throw new FileNotFoundException("备份文件不存在", zipPath);

        string dataDir = Path.GetFullPath(JamesDspPaths.DataDirectory);
        Directory.CreateDirectory(dataDir);
        string rootWithSep = dataDir.EndsWith(Path.DirectorySeparatorChar)
            ? dataDir
            : dataDir + Path.DirectorySeparatorChar;

        int restored = 0;
        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue; // directory entry
            string destPath = Path.GetFullPath(Path.Combine(dataDir, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
            if (!destPath.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
                continue; // prevent zip-slip path traversal

            string? destDir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);
            entry.ExtractToFile(destPath, overwrite: true);
            restored++;
        }
        return restored;
    }
}
