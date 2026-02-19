using System.Reflection;
using System.Runtime.InteropServices;

namespace VRChatWorldUtilsPlugin;

internal static class VrcFastCrypto
{
    private const string NativeLib = "vrc_fast_crypto";
    private static readonly object NativeLoadLock = new();
    private static IntPtr _nativeHandle;

    private static bool _initialized;
    private static bool _initAttempted;
    private static ulong _publicKeyLength;
    private static ulong _secretKeyLength;
    private static ulong _signatureLength;
    private static string _initError = string.Empty;

    static VrcFastCrypto()
    {
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(VrcFastCrypto).Assembly, ResolveDllImport);
        }
        catch (InvalidOperationException)
        {
            // Another resolver was already registered for this assembly.
        }
    }

    internal enum LibResult : byte
    {
        Success = 0,
        InvalidVerifyKey = 1,
        VerificationFailed = 2,
        InvalidManagedData = 254,
        Panic = 255
    }

    [DllImport(NativeLib, CallingConvention = CallingConvention.Cdecl, EntryPoint = "get_sizes")]
    private static extern void GetSizes(out ulong publicKeyLength, out ulong secretKeyLength, out ulong signatureLength);

    [DllImport(NativeLib, CallingConvention = CallingConvention.Cdecl, EntryPoint = "generate_signing_key")]
    private static extern LibResult GenerateSigningKeyNative([Out] byte[] secretKey, [Out] byte[] verifyKey);

    [DllImport(NativeLib, CallingConvention = CallingConvention.Cdecl, EntryPoint = "sign_message")]
    private static extern LibResult SignMessageNative(
        [In] byte[] signingKey,
        [In] byte[] message,
        ulong messageLength,
        [Out] byte[] signature);

    public static (byte[] SigningKey, byte[] VerifyKey) GenerateSigningKey()
    {
        EnsureInitialized();

        int secretKeyLength = GetLengthAsInt(_secretKeyLength, "secret key");
        int publicKeyLength = GetLengthAsInt(_publicKeyLength, "public key");

        var signingKey = new byte[secretKeyLength];
        var verifyKey = new byte[publicKeyLength];

        try
        {
            var result = GenerateSigningKeyNative(signingKey, verifyKey);
            if (result != LibResult.Success)
                throw new InvalidOperationException($"generate_signing_key failed with result: {result}.");

            return (signingKey, verifyKey);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"generate_signing_key call failed: {ex.Message}", ex);
        }
    }

    public static byte[] SignMessage(byte[] signingKey, byte[] message)
    {
        EnsureInitialized();

        if (message == null || message.Length == 0)
            throw new ArgumentException("Cannot sign empty data.", nameof(message));

        int secretKeyLength = GetLengthAsInt(_secretKeyLength, "secret key");
        int signatureLength = GetLengthAsInt(_signatureLength, "signature");

        if (signingKey == null || signingKey.Length != secretKeyLength)
            throw new ArgumentException($"Invalid signing key length. Expected {secretKeyLength}, got {signingKey?.Length ?? 0}.", nameof(signingKey));

        var signature = new byte[signatureLength];
        try
        {
            var result = SignMessageNative(signingKey, message, (ulong)message.Length, signature);
            if (result != LibResult.Success)
                throw new InvalidOperationException($"sign_message failed with result: {result}.");

            return signature;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"sign_message call failed: {ex.Message}", ex);
        }
    }

    private static void EnsureInitialized()
    {
        if (_initialized)
            return;

        if (_initAttempted)
            throw new InvalidOperationException(_initError);

        _initAttempted = true;
        try
        {
            EnsureNativeLibraryLoaded();

            GetSizes(out _publicKeyLength, out _secretKeyLength, out _signatureLength);

            if (_publicKeyLength == 0 || _secretKeyLength == 0 || _signatureLength == 0)
                throw new InvalidOperationException($"Invalid crypto sizes returned. pub={_publicKeyLength}, sec={_secretKeyLength}, sig={_signatureLength}.");

            _initialized = true;
        }
        catch (Exception ex)
        {
            _initError = $"Failed to initialize {NativeLib}: {ex.Message}";
            throw new InvalidOperationException(_initError, ex);
        }
    }

    private static IntPtr ResolveDllImport(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, NativeLib, StringComparison.Ordinal))
            return IntPtr.Zero;

        if (TryResolveAndLoadNativeLibrary(out var handle))
            return handle;

        return IntPtr.Zero;
    }

    private static void EnsureNativeLibraryLoaded()
    {
        if (TryResolveAndLoadNativeLibrary(out _))
            return;

        throw new DllNotFoundException(BuildNativeLoadFailureMessage());
    }

    private static bool TryResolveAndLoadNativeLibrary(out IntPtr handle)
    {
        lock (NativeLoadLock)
        {
            if (_nativeHandle != IntPtr.Zero)
            {
                handle = _nativeHandle;
                return true;
            }

            foreach (var path in GetCandidateNativeLibraryPaths())
            {
                if (!File.Exists(path))
                    continue;

                if (NativeLibrary.TryLoad(path, out var loaded))
                {
                    _nativeHandle = loaded;
                    handle = loaded;
                    return true;
                }
            }

            if (NativeLibrary.TryLoad(NativeLib, typeof(VrcFastCrypto).Assembly, null, out var fallback))
            {
                _nativeHandle = fallback;
                handle = fallback;
                return true;
            }

            handle = IntPtr.Zero;
            return false;
        }
    }

    private static string BuildNativeLoadFailureMessage()
    {
        var attempted = GetCandidateNativeLibraryPaths()
            .Where(File.Exists)
            .Distinct(RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .ToList();

        if (attempted.Count == 0)
            return $"Could not locate native library '{NativeLib}'.";

        return $"Failed to load native library '{NativeLib}'. Tried:\n{string.Join("\n", attempted)}";
    }

    private static IEnumerable<string> GetCandidateNativeLibraryPaths()
    {
        if (!TryGetPlatformPathParts(out var osFolder, out var archFolder, out var fileName))
            yield break;

        var relativeNativeByPlatform = Path.Combine("native", osFolder, archFolder, fileName);
        var relativeNativeFlat = Path.Combine("native", fileName);
        var comparer = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
        var yielded = new HashSet<string>(comparer);

        foreach (var root in EnumerateSearchRoots())
        {
            foreach (var path in new[]
                     {
                         Path.Combine(root, fileName),
                         Path.Combine(root, "plugins", fileName),
                         Path.Combine(root, relativeNativeFlat),
                         Path.Combine(root, relativeNativeByPlatform)
                     })
            {
                if (yielded.Add(path))
                    yield return path;
            }
        }
    }

    private static IEnumerable<string> EnumerateSearchRoots()
    {
        var comparer = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
        var seen = new HashSet<string>(comparer);
        var seeds = new[]
        {
            AppContext.BaseDirectory,
            Directory.GetCurrentDirectory(),
            Path.GetDirectoryName(typeof(VrcFastCrypto).Assembly.Location) ?? string.Empty
        };

        foreach (var seed in seeds)
        {
            if (string.IsNullOrWhiteSpace(seed))
                continue;

            var current = Path.GetFullPath(seed);
            for (int i = 0; i < 10; i++)
            {
                if (seen.Add(current))
                    yield return current;

                var parent = Directory.GetParent(current);
                if (parent == null)
                    break;

                current = parent.FullName;
            }
        }
    }

    private static bool TryGetPlatformPathParts(out string osFolder, out string archFolder, out string fileName)
    {
        osFolder = string.Empty;
        archFolder = string.Empty;
        fileName = string.Empty;

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            osFolder = "Windows";
            fileName = "vrc_fast_crypto.dll";
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            osFolder = "Linux";
            fileName = "libvrc_fast_crypto.so";
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            osFolder = "MacOS";
            fileName = "libvrc_fast_crypto.dylib";
        }
        else
        {
            return false;
        }

        archFolder = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x86_64",
            Architecture.Arm64 => "arm64",
            _ => string.Empty
        };

        return archFolder.Length > 0;
    }

    private static int GetLengthAsInt(ulong value, string label)
    {
        if (value == 0 || value > int.MaxValue)
            throw new InvalidOperationException($"Invalid {label} length: {value}.");

        return (int)value;
    }
}
