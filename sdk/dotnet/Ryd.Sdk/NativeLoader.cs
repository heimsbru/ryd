using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ZstdSharp;

namespace Ryd.Sdk;

/// <summary>
/// Extracts zstd-compressed native <c>ryd_sdk</c> libraries into the local cache and registers
/// a <see cref="NativeLibrary"/> import resolver for <c>ryd_sdk</c>.
/// </summary>
public static partial class NativeLoader
{
    private const string NativeLibraryName = "ryd_sdk";

    private static readonly object SyncLock = new();
    private static bool _initialized;
    private static bool _resolverRegistered;
    private static string? _extractedLibraryPath;

    /// <summary>
    /// Ensures the native <c>ryd_sdk</c> library is decompressed (if bundled) and the
    /// <see cref="DllImportResolver"/> is registered. Safe to call multiple times.
    /// </summary>
    public static void EnsureLoaded()
    {
        if (_initialized)
        {
            return;
        }

        lock (SyncLock)
        {
            if (_initialized)
            {
                return;
            }

            if (!_resolverRegistered)
            {
                NativeLibrary.SetDllImportResolver(typeof(NativeLoader).Assembly, ResolveNativeLibrary);
                _resolverRegistered = true;
            }

            PlatformInfo? info = DetectPlatform();
            if (info is not null)
            {
                string? zstPath = FindCompressedNativeLibrary(info);
                if (zstPath is not null)
                {
                    _extractedLibraryPath = ExtractLibrary(info, zstPath);
                }
            }

            _initialized = true;
        }
    }

    private static IntPtr ResolveNativeLibrary(
        string libraryName,
        Assembly assembly,
        DllImportSearchPath? searchPath)
    {
        if (libraryName is not (NativeLibraryName or "libryd_sdk"))
        {
            return IntPtr.Zero;
        }

        if (_extractedLibraryPath is not null && File.Exists(_extractedLibraryPath))
        {
            return NativeLibrary.Load(_extractedLibraryPath);
        }

        return IntPtr.Zero;
    }

    private static PlatformInfo? DetectPlatform()
    {
        Architecture arch = RuntimeInformation.ProcessArchitecture;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            return arch switch
            {
                Architecture.X64 => new PlatformInfo("linux-x64", "libryd_sdk.so"),
                Architecture.Arm64 => new PlatformInfo("linux-arm64", "libryd_sdk.so"),
                _ => null,
            };
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX) && arch == Architecture.Arm64)
        {
            return new PlatformInfo("osx-arm64", "libryd_sdk.dylib");
        }

        return null;
    }

    private static string? FindCompressedNativeLibrary(PlatformInfo info)
    {
        string zstFileName = $"{info.LibName}.zst";
        foreach (string baseDir in GetProbeDirectories())
        {
            string ridNative = Path.Combine(baseDir, "runtimes", info.Rid, "native", zstFileName);
            if (File.Exists(ridNative))
            {
                return ridNative;
            }

            string direct = Path.Combine(baseDir, zstFileName);
            if (File.Exists(direct))
            {
                return direct;
            }
        }

        return null;
    }

    private static IEnumerable<string> GetProbeDirectories()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(AppContext.BaseDirectory) && seen.Add(AppContext.BaseDirectory))
        {
            yield return AppContext.BaseDirectory;
        }

        string? assemblyDir = Path.GetDirectoryName(typeof(NativeLoader).Assembly.Location);
        if (!string.IsNullOrWhiteSpace(assemblyDir) && seen.Add(assemblyDir))
        {
            yield return assemblyDir;
        }
    }

    private static string ExtractLibrary(PlatformInfo info, string zstPath)
    {
        string? zstDir = Path.GetDirectoryName(zstPath);
        string? expectedSha256 = zstDir is not null
            ? ReadOptionalSha256(Path.Combine(zstDir, $"{info.LibName}.sha256"))
            : null;

        string nativeCacheRoot = Path.Combine(ResolveCacheDir(), "native");

        if (expectedSha256 is not null)
        {
            string targetDir = Path.Combine(nativeCacheRoot, expectedSha256);
            string targetFile = Path.Combine(targetDir, info.LibName);
            if (File.Exists(targetFile))
            {
                return targetFile;
            }

            Directory.CreateDirectory(targetDir);
            string tmpFile = Path.Combine(targetDir, $"{info.LibName}.{Guid.NewGuid():N}.tmp");
            try
            {
                string actualSha256 = DecompressWithSha256(zstPath, tmpFile);
                if (!string.Equals(actualSha256, expectedSha256, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"SHA-256 mismatch for {zstPath}: expected {expectedSha256}, got {actualSha256}");
                }

                File.Move(tmpFile, targetFile, overwrite: true);
                return targetFile;
            }
            finally
            {
                if (File.Exists(tmpFile))
                {
                    File.Delete(tmpFile);
                }
            }
        }

        Directory.CreateDirectory(nativeCacheRoot);
        string stagingTmp = Path.Combine(nativeCacheRoot, $"{info.LibName}.{Guid.NewGuid():N}.tmp");
        try
        {
            string actualSha256 = DecompressWithSha256(zstPath, stagingTmp);
            string targetDir = Path.Combine(nativeCacheRoot, actualSha256);
            string targetFile = Path.Combine(targetDir, info.LibName);
            if (!File.Exists(targetFile))
            {
                Directory.CreateDirectory(targetDir);
                File.Move(stagingTmp, targetFile, overwrite: true);
            }

            return targetFile;
        }
        finally
        {
            if (File.Exists(stagingTmp))
            {
                File.Delete(stagingTmp);
            }
        }
    }

    private static string ResolveCacheDir()
    {
        string? envOverride = Environment.GetEnvironmentVariable("RYD_CACHE_DIR");
        if (!string.IsNullOrWhiteSpace(envOverride))
        {
            return envOverride.Trim();
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".cache", "ryd");
    }

    private static string? ReadOptionalSha256(string shaPath)
    {
        if (!File.Exists(shaPath))
        {
            return null;
        }

        string content = File.ReadAllText(shaPath).Trim();
        string? token = content
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()
            ?.ToLowerInvariant();

        if (string.IsNullOrEmpty(token))
        {
            throw new InvalidOperationException($"Empty SHA-256 file at {shaPath}");
        }

        if (!Sha256HexRegex().IsMatch(token))
        {
            throw new InvalidOperationException($"Invalid SHA-256 digest in {shaPath}: {token}");
        }

        return token;
    }

    private static string DecompressWithSha256(string zstPath, string destinationPath)
    {
        using FileStream rawStream = File.OpenRead(zstPath);
        using var zstdStream = new DecompressionStream(rawStream);
        using FileStream outStream = File.Create(destinationPath);
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        byte[] buffer = new byte[64 * 1024];
        int bytesRead;
        while ((bytesRead = zstdStream.Read(buffer, 0, buffer.Length)) > 0)
        {
            hasher.AppendData(buffer, 0, bytesRead);
            outStream.Write(buffer, 0, bytesRead);
        }

        return Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
    }

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Sha256HexRegex();

    private sealed record PlatformInfo(string Rid, string LibName);
}
