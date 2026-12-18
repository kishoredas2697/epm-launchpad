using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Meridian.Core
{
    /// <summary>Windows Credential Manager (generic credentials, per user, protected by DPAPI). Passwords never touch settings.json.</summary>
    public static class CredentialStore
    {
        private const int CRED_TYPE_GENERIC = 1;
        private const int CRED_PERSIST_LOCAL_MACHINE = 2;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct CREDENTIAL
        {
            public uint Flags;
            public uint Type;
            public string TargetName;
            public string Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;
            public uint Persist;
            public uint AttributeCount;
            public IntPtr Attributes;
            public string TargetAlias;
            public string UserName;
        }

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CredWrite(ref CREDENTIAL credential, uint flags);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CredDelete(string target, uint type, uint flags);

        [DllImport("advapi32.dll")]
        private static extern void CredFree(IntPtr buffer);

        public static void Save(string target, string user, string password)
        {
            var bytes = Encoding.Unicode.GetBytes(password ?? "");
            var blob = Marshal.AllocHGlobal(Math.Max(bytes.Length, 1));
            try
            {
                Marshal.Copy(bytes, 0, blob, bytes.Length);
                var cred = new CREDENTIAL
                {
                    Type = CRED_TYPE_GENERIC,
                    TargetName = target,
                    UserName = user,
                    CredentialBlob = blob,
                    CredentialBlobSize = (uint)bytes.Length,
                    Persist = CRED_PERSIST_LOCAL_MACHINE,
                    Comment = "Meridian - EPM sign-in"
                };
                if (!CredWrite(ref cred, 0))
                    throw new InvalidOperationException("Could not save to Windows Credential Manager (error " + Marshal.GetLastWin32Error() + ").");
            }
            finally
            {
                Array.Clear(bytes, 0, bytes.Length);
                Marshal.FreeHGlobal(blob);
            }
        }

        public static string ReadPassword(string target)
        {
            if (!CredRead(target, CRED_TYPE_GENERIC, 0, out var ptr)) return null;
            try
            {
                var c = (CREDENTIAL)Marshal.PtrToStructure(ptr, typeof(CREDENTIAL));
                return c.CredentialBlobSize == 0 ? "" : Marshal.PtrToStringUni(c.CredentialBlob, (int)c.CredentialBlobSize / 2);
            }
            finally { CredFree(ptr); }
        }

        public static void Delete(string target) => CredDelete(target, CRED_TYPE_GENERIC, 0);
    }
}
