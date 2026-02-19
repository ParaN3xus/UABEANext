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

    public static bool TryGenerateSigningKey(out byte[] signingKey, out byte[] verifyKey, out string error)
    {
        signingKey = Array.Empty<byte>();
        verifyKey = Array.Empty<byte>();
        error = string.Empty;

        if (!EnsureInitialized(out error))
            return false;

        if (!TryGetLengthAsInt(_secretKeyLength, "secret key", out var secretKeyLength, out error) ||
            !TryGetLengthAsInt(_publicKeyLength, "public key", out var publicKeyLength, out error))
        {
            return false;
        }

        signingKey = new byte[secretKeyLength];
        verifyKey = new byte[publicKeyLength];

        LibResult result;
        try
        {
            result = GenerateSigningKeyNative(signingKey, verifyKey);
        }
        catch (Exception ex)
        {
            error = $"generate_signing_key call failed: {ex.Message}";
            signingKey = Array.Empty<byte>();
            verifyKey = Array.Empty<byte>();
            return false;
        }

        if (result != LibResult.Success)
        {
            error = $"generate_signing_key failed with result: {result}.";
            signingKey = Array.Empty<byte>();
            verifyKey = Array.Empty<byte>();
            return false;
        }

        return true;
    }

    public static bool TrySignMessage(byte[] signingKey, byte[] message, out byte[] signature, out string error)
    {
        signature = Array.Empty<byte>();
        error = string.Empty;

        if (!EnsureInitialized(out error))
            return false;

        if (message == null || message.Length == 0)
        {
            error = "Cannot sign empty data.";
            return false;
        }

        if (!TryGetLengthAsInt(_secretKeyLength, "secret key", out var secretKeyLength, out error) ||
            !TryGetLengthAsInt(_signatureLength, "signature", out var signatureLength, out error))
        {
            return false;
        }

        if (signingKey == null || signingKey.Length != secretKeyLength)
        {
            error = $"Invalid signing key length. Expected {secretKeyLength}, got {signingKey?.Length ?? 0}.";
            return false;
        }

        signature = new byte[signatureLength];

        LibResult result;
        try
        {
            result = SignMessageNative(signingKey, message, (ulong)message.Length, signature);
        }
        catch (Exception ex)
        {
            error = $"sign_message call failed: {ex.Message}";
            signature = Array.Empty<byte>();
            return false;
        }

        if (result != LibResult.Success)
        {
            error = $"sign_message failed with result: {result}.";
            signature = Array.Empty<byte>();
            return false;
        }

        return true;
    }

    private static bool EnsureInitialized(out string error)
    {
        if (_initialized)
        {
            error = string.Empty;
            return true;
        }

        if (_initAttempted)
        {
            error = _initError;
            return false;
        }

        _initAttempted = true;
        if (!EnsureNativeLibraryLoaded(out error))
        {
            _initError = error;
            return false;
        }

        try
        {
            GetSizes(out _publicKeyLength, out _secretKeyLength, out _signatureLength);

            if (_publicKeyLength == 0 || _secretKeyLength == 0 || _signatureLength == 0)
            {
                _initError = $"Invalid crypto sizes returned. pub={_publicKeyLength}, sec={_secretKeyLength}, sig={_signatureLength}.";
                error = _initError;
                return false;
            }

            _initialized = true;
            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            _initError = $"Failed to initialize {NativeLib}: {ex.Message}";
            error = _initError;
            return false;
        }
    }

    private static IntPtr ResolveDllImport(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, NativeLib, StringComparison.Ordinal))
            return IntPtr.Zero;

        if (TryResolveAndLoadNativeLibrary(out var handle, out _))
            return handle;

        return IntPtr.Zero;
    }

    private static bool EnsureNativeLibraryLoaded(out string error)
    {
        if (TryResolveAndLoadNativeLibrary(out _, out error))
            return true;

        return false;
    }

    private static bool TryResolveAndLoadNativeLibrary(out IntPtr handle, out string error)
    {
        lock (NativeLoadLock)
        {
            if (_nativeHandle != IntPtr.Zero)
            {
                handle = _nativeHandle;
                error = string.Empty;
                return true;
            }

            var attempted = new List<string>();
            foreach (var path in GetCandidateNativeLibraryPaths())
            {
                if (!File.Exists(path))
                    continue;

                attempted.Add(path);
                if (NativeLibrary.TryLoad(path, out var loaded))
                {
                    _nativeHandle = loaded;
                    handle = loaded;
                    error = string.Empty;
                    return true;
                }
            }

            if (NativeLibrary.TryLoad(NativeLib, typeof(VrcFastCrypto).Assembly, null, out var fallback))
            {
                _nativeHandle = fallback;
                handle = fallback;
                error = string.Empty;
                return true;
            }

            handle = IntPtr.Zero;
            if (attempted.Count == 0)
            {
                error = $"Could not locate native library '{NativeLib}'.";
            }
            else
            {
                error = $"Failed to load native library '{NativeLib}'. Tried:\n{string.Join("\n", attempted)}";
            }

            return false;
        }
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

    private static bool TryGetLengthAsInt(ulong value, string label, out int intValue, out string error)
    {
        intValue = 0;
        error = string.Empty;

        if (value == 0 || value > int.MaxValue)
        {
            error = $"Invalid {label} length: {value}.";
            return false;
        }

        intValue = (int)value;
        return true;
    }
}
