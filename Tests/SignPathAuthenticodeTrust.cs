using System;
using System.Runtime.InteropServices;

namespace SignPath
{
    // WinVerifyTrust distinguishes an untrusted test root from a broken signature.
    public static class AuthenticodeTrust
    {
        public const uint UntrustedRoot = 0x800B0109;

        [StructLayout(LayoutKind.Sequential)]
        private struct FileInfo
        {
            public uint Size;
            public IntPtr FilePath;
            public IntPtr FileHandle;
            public IntPtr KnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TrustData
        {
            public uint Size;
            public IntPtr PolicyCallbackData;
            public IntPtr SipClientData;
            public uint UiChoice;
            public uint RevocationChecks;
            public uint UnionChoice;
            public IntPtr File;
            public uint StateAction;
            public IntPtr StateData;
            public IntPtr UrlReference;
            public uint ProviderFlags;
            public uint UiContext;
            public IntPtr SignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true)]
        private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);

        public static uint VerifyFile(string path)
        {
            Guid action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
            IntPtr filePath = Marshal.StringToCoTaskMemUni(path);
            IntPtr fileInfo = IntPtr.Zero;
            TrustData data = new TrustData();
            bool verificationStarted = false;
            try
            {
                FileInfo file = new FileInfo();
                file.Size = (uint)Marshal.SizeOf(typeof(FileInfo));
                file.FilePath = filePath;
                fileInfo = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(FileInfo)));
                Marshal.StructureToPtr(file, fileInfo, false);

                data.Size = (uint)Marshal.SizeOf(typeof(TrustData));
                data.UiChoice = 2; // WTD_UI_NONE
                data.UnionChoice = 1; // WTD_CHOICE_FILE
                data.File = fileInfo;
                data.StateAction = 1; // WTD_STATEACTION_VERIFY
                verificationStarted = true;
                return unchecked((uint)WinVerifyTrust(new IntPtr(-1), ref action, ref data));
            }
            finally
            {
                if (verificationStarted)
                {
                    data.StateAction = 2; // WTD_STATEACTION_CLOSE
                    WinVerifyTrust(new IntPtr(-1), ref action, ref data);
                }
                if (fileInfo != IntPtr.Zero) Marshal.FreeHGlobal(fileInfo);
                Marshal.FreeCoTaskMem(filePath);
            }
        }
    }
}
