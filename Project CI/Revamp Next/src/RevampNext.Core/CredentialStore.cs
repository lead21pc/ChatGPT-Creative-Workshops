using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace RevampNext.Core;

public sealed record CredentialStatus(
    string TargetName,
    bool IsReferenceConfigured,
    bool IsReadableFromStore,
    CredentialLastCallStatus LastCallStatus,
    string? LastCallDetail);

public interface ICredentialStore
{
    bool IsReadable(string targetName);
    string? ReadSecret(string targetName);
    void WriteSecret(string targetName, string userName, string secret);
    bool DeleteSecret(string targetName);
}

/// <summary>
/// Windows Credential Manager boundary via advapi32.dll.
/// Never logs or persists credential values; secrets are fetched only at the provider-call boundary.
/// </summary>
public sealed class WindowsCredentialManagerStore : ICredentialStore
{
    private const int CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags;
        public int Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, int type, int reservedFlag, out IntPtr credentialPtr);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite([In] ref NativeCredential userCredential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, int type, int flags);

    [DllImport("advapi32.dll", EntryPoint = "CredFree", SetLastError = false)]
    private static extern void CredFree([In] IntPtr buffer);

    public bool IsReadable(string targetName)
    {
        if (string.IsNullOrWhiteSpace(targetName))
        {
            return false;
        }

        if (!CredRead(targetName, CredTypeGeneric, 0, out var ptr))
        {
            return false;
        }

        try
        {
            var cred = Marshal.PtrToStructure<NativeCredential>(ptr);
            return cred.CredentialBlobSize > 0 && cred.CredentialBlob != IntPtr.Zero;
        }
        finally
        {
            CredFree(ptr);
        }
    }

    public string? ReadSecret(string targetName)
    {
        if (string.IsNullOrWhiteSpace(targetName))
        {
            return null;
        }

        if (!CredRead(targetName, CredTypeGeneric, 0, out var ptr))
        {
            var err = Marshal.GetLastWin32Error();
            if (err == ErrorNotFound)
            {
                return null;
            }

            throw new Win32Exception(err, $"Không đọc được Windows Credential Manager cho target '{targetName}'.");
        }

        byte[]? blob = null;
        try
        {
            var cred = Marshal.PtrToStructure<NativeCredential>(ptr);
            if (cred.CredentialBlobSize == 0 || cred.CredentialBlob == IntPtr.Zero)
            {
                return null;
            }

            blob = new byte[cred.CredentialBlobSize];
            Marshal.Copy(cred.CredentialBlob, blob, 0, blob.Length);
            return DecodeCredentialBlob(blob).Trim();
        }
        finally
        {
            if (blob is not null)
            {
                Array.Clear(blob, 0, blob.Length);
            }

            CredFree(ptr);
        }
    }

    public void WriteSecret(string targetName, string userName, string secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetName);
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);

        var bytes = Encoding.Unicode.GetBytes(secret);
        var blobPtr = Marshal.AllocHGlobal(bytes.Length);
        var targetPtr = Marshal.StringToCoTaskMemUni(targetName);
        var userPtr = Marshal.StringToCoTaskMemUni(string.IsNullOrWhiteSpace(userName) ? targetName : userName);

        try
        {
            Marshal.Copy(bytes, 0, blobPtr, bytes.Length);
            var cred = new NativeCredential
            {
                Flags = 0,
                Type = CredTypeGeneric,
                TargetName = targetPtr,
                CredentialBlobSize = (uint)bytes.Length,
                CredentialBlob = blobPtr,
                Persist = CredPersistLocalMachine,
                UserName = userPtr
            };

            if (!CredWrite(ref cred, 0))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"Không ghi được Windows Credential Manager cho target '{targetName}'.");
            }
        }
        finally
        {
            Array.Clear(bytes, 0, bytes.Length);
            Marshal.FreeHGlobal(blobPtr);
            Marshal.FreeCoTaskMem(targetPtr);
            Marshal.FreeCoTaskMem(userPtr);
        }
    }

    public bool DeleteSecret(string targetName)
    {
        if (string.IsNullOrWhiteSpace(targetName))
        {
            return false;
        }

        if (CredDelete(targetName, CredTypeGeneric, 0))
        {
            return true;
        }

        var err = Marshal.GetLastWin32Error();
        if (err == ErrorNotFound)
        {
            return false;
        }

        throw new Win32Exception(err, $"Không xóa được Windows Credential Manager cho target '{targetName}'.");
    }

    internal static string DecodeCredentialBlob(byte[] blob)
    {
        if (blob.Length >= 2 && blob.Length % 2 == 0)
        {
            var hasZeroHighByte = false;
            for (var i = 1; i < blob.Length; i += 2)
            {
                if (blob[i] == 0)
                {
                    hasZeroHighByte = true;
                    break;
                }
            }

            if (hasZeroHighByte)
            {
                return Encoding.Unicode.GetString(blob).TrimEnd('\0');
            }
        }

        return Encoding.UTF8.GetString(blob).TrimEnd('\0');
    }
}
