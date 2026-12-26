using System.Security.Cryptography;
using System.Text;

namespace JamesDSP.Core;

public static class AssetStaging
{
    private const int MaxFileNameLength = 120;
    private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();

    public static bool TryStageForApo(
        string sourcePath,
        string category,
        out string stagedPath,
        out string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            stagedPath = string.Empty;
            errorMessage = null;
            return false;
        }

        string trimmed = sourcePath.Trim();
        string fullSource;
        try
        {
            fullSource = Path.GetFullPath(trimmed);
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException)
        {
            stagedPath = trimmed;
            errorMessage = ex.Message;
            return false;
        }

        if (!File.Exists(fullSource))
        {
            stagedPath = trimmed;
            errorMessage = "File not found";
            return false;
        }

        string dataRoot = Path.GetFullPath(JamesDspPaths.DataDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        if (fullSource.StartsWith(dataRoot, StringComparison.OrdinalIgnoreCase))
        {
            stagedPath = fullSource;
            errorMessage = null;
            return true;
        }

        string safeCategory = SanitizeCategory(category);
        string safeFileName = SanitizeFileName(Path.GetFileName(fullSource));
        string? tmpPath = null;

        try
        {
            long sourceLength;
            string hash8;
            using (var stream = new FileStream(
                fullSource,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            {
                sourceLength = stream.Length;
                byte[] digest = SHA256.HashData(stream);
                hash8 = Convert.ToHexString(digest, 0, 4).ToLowerInvariant();
            }

            string targetDir = Path.Combine(JamesDspPaths.DataDirectory, "user_assets", safeCategory);
            Directory.CreateDirectory(targetDir);

            string targetFileName = BuildTargetFileName(hash8, safeFileName);
            string targetPath = Path.Combine(targetDir, targetFileName);

            if (File.Exists(targetPath) && new FileInfo(targetPath).Length == sourceLength)
            {
                stagedPath = targetPath;
                errorMessage = null;
                return true;
            }

            tmpPath = targetPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.Copy(fullSource, tmpPath, overwrite: true);
            File.Move(tmpPath, targetPath, overwrite: true);
            tmpPath = null;

            stagedPath = targetPath;
            errorMessage = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (tmpPath != null)
            {
                try { File.Delete(tmpPath); } catch { }
            }
            stagedPath = fullSource;
            errorMessage = ex.Message;
            return false;
        }
    }

    public static string StageForApo(string sourcePath, string category)
    {
        if (TryStageForApo(sourcePath, category, out string stagedPath, out _))
            return stagedPath;
        return string.IsNullOrWhiteSpace(sourcePath) ? string.Empty : sourcePath.Trim();
    }

    private static string SanitizeCategory(string category)
    {
        if (string.IsNullOrWhiteSpace(category))
            return "misc";

        var sb = new StringBuilder(category.Length);
        foreach (char ch in category.Trim())
        {
            bool ok = (ch >= 'a' && ch <= 'z') ||
                      (ch >= 'A' && ch <= 'Z') ||
                      (ch >= '0' && ch <= '9') ||
                      ch == '_' || ch == '-';
            if (ok) sb.Append(ch);
        }

        return sb.Length > 0 ? sb.ToString() : "misc";
    }

    private static string SanitizeFileName(string rawName)
    {
        var sb = new StringBuilder(rawName.Length);
        foreach (char ch in rawName)
        {
            sb.Append(Array.IndexOf(InvalidFileNameChars, ch) >= 0 ? '_' : ch);
        }
        string cleaned = sb.ToString().Trim();
        return string.IsNullOrEmpty(cleaned) ? "asset" : cleaned;
    }

    private static string BuildTargetFileName(string hash8, string safeFileName)
    {
        string prefix = hash8 + "_";
        string ext = Path.GetExtension(safeFileName);
        if (ext.Length > 24)
            ext = ext[..24];

        string stem = Path.GetFileNameWithoutExtension(safeFileName).Trim();
        if (string.IsNullOrEmpty(stem))
            stem = "asset";

        int maxStemLen = Math.Max(1, MaxFileNameLength - prefix.Length - ext.Length);
        if (stem.Length > maxStemLen)
            stem = stem[..maxStemLen];

        return prefix + stem + ext;
    }
}
