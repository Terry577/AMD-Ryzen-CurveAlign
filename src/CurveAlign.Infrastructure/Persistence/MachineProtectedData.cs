using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace CurveAlign.Infrastructure.Persistence;

internal interface IMachineDataProtector
{
    byte[] Protect(ReadOnlySpan<byte> plaintext);

    byte[] Unprotect(ReadOnlySpan<byte> ciphertext);
}

internal sealed class WindowsDpapiMachineDataProtector : IMachineDataProtector
{
    private const int CryptProtectUiForbidden = 0x1;
    private const int CryptProtectLocalMachine = 0x4;
    private readonly byte[] _optionalEntropy;

    public WindowsDpapiMachineDataProtector()
        : this("CurveAlign/server-signed-active-configuration-cache/v1"u8)
    {
    }

    internal WindowsDpapiMachineDataProtector(ReadOnlySpan<byte> protectionPurpose)
    {
        if (protectionPurpose.IsEmpty)
            throw new ArgumentException(
                "The DPAPI protection purpose cannot be empty.",
                nameof(protectionPurpose));
        _optionalEntropy = SHA256.HashData(protectionPurpose);
    }

    public byte[] Protect(ReadOnlySpan<byte> plaintext)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException(
                "The machine-protected cache requires Windows DPAPI.");
        if (plaintext.IsEmpty)
            throw new ArgumentException("The protected payload cannot be empty.", nameof(plaintext));
        return Transform(plaintext, protect: true);
    }

    public byte[] Unprotect(ReadOnlySpan<byte> ciphertext)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException(
                "The machine-protected cache requires Windows DPAPI.");
        if (ciphertext.IsEmpty)
            throw new CryptographicException("The protected payload is empty.");
        return Transform(ciphertext, protect: false);
    }

    private byte[] Transform(ReadOnlySpan<byte> input, bool protect)
    {
        var inputBytes = input.ToArray();
        var inputPointer = IntPtr.Zero;
        var entropyPointer = IntPtr.Zero;
        DataBlob output = default;
        try
        {
            inputPointer = Marshal.AllocHGlobal(inputBytes.Length);
            Marshal.Copy(inputBytes, 0, inputPointer, inputBytes.Length);
            entropyPointer = Marshal.AllocHGlobal(_optionalEntropy.Length);
            Marshal.Copy(_optionalEntropy, 0, entropyPointer, _optionalEntropy.Length);
            var inputBlob = new DataBlob(inputBytes.Length, inputPointer);
            var entropyBlob = new DataBlob(_optionalEntropy.Length, entropyPointer);
            var succeeded = protect
                ? CryptProtectData(
                    ref inputBlob,
                    null,
                    ref entropyBlob,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden | CryptProtectLocalMachine,
                    out output)
                : CryptUnprotectData(
                    ref inputBlob,
                    IntPtr.Zero,
                    ref entropyBlob,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden,
                    out output);
            if (!succeeded)
                throw new CryptographicException(
                    protect
                        ? "Windows DPAPI could not protect the machine-protected cache."
                        : "Windows DPAPI could not decrypt the machine-protected cache.",
                    new Win32Exception(Marshal.GetLastWin32Error()));
            if (output.Length <= 0 || output.Data == IntPtr.Zero)
                throw new CryptographicException("Windows DPAPI returned an empty payload.");
            var result = new byte[output.Length];
            Marshal.Copy(output.Data, result, 0, result.Length);
            return result;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(inputBytes);
            if (inputPointer != IntPtr.Zero)
            {
                ZeroUnmanaged(inputPointer, inputBytes.Length);
                Marshal.FreeHGlobal(inputPointer);
            }
            if (entropyPointer != IntPtr.Zero)
            {
                ZeroUnmanaged(entropyPointer, _optionalEntropy.Length);
                Marshal.FreeHGlobal(entropyPointer);
            }
            if (output.Data != IntPtr.Zero)
            {
                ZeroUnmanaged(output.Data, output.Length);
                _ = LocalFree(output.Data);
            }
        }
    }

    private static void ZeroUnmanaged(IntPtr pointer, int length)
    {
        for (var index = 0; index < length; index++)
            Marshal.WriteByte(pointer, index, 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct DataBlob(int length, IntPtr data)
    {
        public int Length { get; } = length;
        public IntPtr Data { get; } = data;
    }

    [DllImport(
        "crypt32.dll",
        CharSet = CharSet.Unicode,
        SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob input,
        string? description,
        ref DataBlob optionalEntropy,
        IntPtr reserved,
        IntPtr prompt,
        int flags,
        out DataBlob output);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob input,
        IntPtr description,
        ref DataBlob optionalEntropy,
        IntPtr reserved,
        IntPtr prompt,
        int flags,
        out DataBlob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}

internal static class MachineOnlyFileAcl
{
    private const int SddlRevision1 = 1;
    private const int DaclSecurityInformation = 0x00000004;
    private const int ProtectedDaclSecurityInformation = unchecked((int)0x80000000);
    private const string SystemAndAdministratorsOnly =
        "D:P(A;;FA;;;SY)(A;;FA;;;BA)";

    public static void Apply(string path)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException(
                "The active-configuration cache ACL requires Windows.");
        if (!File.Exists(path) && !Directory.Exists(path))
            throw new FileNotFoundException("The ACL target does not exist.", path);

        if (!ConvertStringSecurityDescriptorToSecurityDescriptor(
                SystemAndAdministratorsOnly,
                SddlRevision1,
                out var descriptor,
                out _))
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "Could not build the active-configuration cache ACL.");
        }

        try
        {
            if (!SetFileSecurity(
                    path,
                    DaclSecurityInformation | ProtectedDaclSecurityInformation,
                    descriptor))
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "Could not restrict the active-configuration cache ACL.");
            }
        }
        finally
        {
            _ = LocalFree(descriptor);
        }
    }

    [DllImport(
        "advapi32.dll",
        CharSet = CharSet.Unicode,
        EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW",
        SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(
        string stringSecurityDescriptor,
        int stringSdRevision,
        out IntPtr securityDescriptor,
        out int securityDescriptorSize);

    [DllImport(
        "advapi32.dll",
        CharSet = CharSet.Unicode,
        EntryPoint = "SetFileSecurityW",
        SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileSecurity(
        string fileName,
        int securityInformation,
        IntPtr securityDescriptor);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
