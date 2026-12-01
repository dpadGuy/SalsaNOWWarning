using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace GfnOpenUrl
{
    internal static class Program
    {
        private const string SdkVersion = "5.0.0.39012467";
        private const float SdkVersionShort = 5.0f;

        private const string TargetCountryCode = "JO"; // ISO 3166-1 Alpha-2 for Jordan
        private const string TargetUrl = "https://dpadguy.github.io/SalsaNOW-AlertPage/";

        private const string JavaExecutable = "java";
        private const string JavaArguments = ""; // e.g. "-jar my-app.jar"
        private const int PostUrlDelayMs = 2000;

        private const int gfnSuccess = 0;
        private const int gfnDllNotPresent = -2;
        private const int gfnAPINotFound = -17;
        private const int gfnThrottled = -24;

        private const int SW_HIDE = 0;
        private const int STD_OUTPUT_HANDLE = -11;
        private const int STD_ERROR_HANDLE = -12;

        private const uint GENERIC_WRITE = 0x40000000;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint FILE_SHARE_WRITE = 0x00000002;
        private const uint OPEN_EXISTING = 3;

        private static IntPtr _nulHandle = IntPtr.Zero;

        [StructLayout(LayoutKind.Sequential)]
        private struct GfnClientInfoBuffer
        {
            public uint apiVersion;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
            public byte[] raw;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int InitializeV3Fn([MarshalAs(UnmanagedType.LPStr)] string version);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int InitializeV2Fn(float version);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void ShutdownFn();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetClientInfoFn(ref GfnClientInfoBuffer clientInfo);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int OpenUrlFn([MarshalAs(UnmanagedType.LPStr)] string url);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string path);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetConsoleWindow();

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetStdHandle(int nStdHandle, IntPtr hHandle);

        private static int Main(string[] args)
        {
            HideConsoleAndSilenceStdHandles();
            return Run(args);
        }

        private static void HideConsoleAndSilenceStdHandles()
        {
            IntPtr hWnd = GetConsoleWindow();
            if (hWnd != IntPtr.Zero)
            {
                ShowWindow(hWnd, SW_HIDE);
            }

            try
            {
                IntPtr invalidHandle = new IntPtr(-1);
                _nulHandle = CreateFileW(
                    "NUL",
                    GENERIC_WRITE,
                    FILE_SHARE_READ | FILE_SHARE_WRITE,
                    IntPtr.Zero,
                    OPEN_EXISTING,
                    0,
                    IntPtr.Zero);

                if (_nulHandle != IntPtr.Zero && _nulHandle != invalidHandle)
                {
                    SetStdHandle(STD_OUTPUT_HANDLE, _nulHandle);
                    SetStdHandle(STD_ERROR_HANDLE, _nulHandle);
                }
            }
            catch
            {
                // Ignore handle redirection errors
            }
        }

        private static string ResolveGfnDllPath()
        {
            string programW6432 = Environment.GetEnvironmentVariable("ProgramW6432");
            string[] candidateRoots =
            {
                programW6432,
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
            };

            foreach (string root in candidateRoots)
            {
                if (string.IsNullOrEmpty(root) || root.Trim().Length == 0)
                {
                    continue;
                }

                string candidate = Path.Combine(root, @"NVIDIA Corporation\GeForceNOW\SDK\GFN_V2.dll");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            string fallbackRoot = (!string.IsNullOrEmpty(programW6432) && programW6432.Trim().Length > 0)
                ? programW6432
                : Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

            return Path.Combine(fallbackRoot, @"NVIDIA Corporation\GeForceNOW\SDK\GFN_V2.dll");
        }

        private static void OpenUrlLocally(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });
            }
            catch
            {
                // Ignore local launch failure and exit cleanly
            }
        }

        private static void RunJava()
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = JavaExecutable,
                    Arguments = JavaArguments,
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
            }
            catch
            {
                // Ignore Java launch failure and exit cleanly
            }
        }

        private static void OpenUrlViaGfn(OpenUrlFn openUrl, string url)
        {
            int rc = openUrl(url);
            if (rc == gfnThrottled)
            {
                Thread.Sleep(2500);
                openUrl(url);
            }
        }

        private static int Run(string[] args)
        {
            string dllPath = ResolveGfnDllPath();
            IntPtr lib = LoadLibraryW(dllPath);
            if (lib == IntPtr.Zero)
            {
                return gfnSuccess;
            }

            int result = Initialize(lib);
            if (result < 0)
            {
                return gfnSuccess;
            }

            if (IsClientInJordan(lib))
            {
                OpenUrlFn openUrl = GetFn<OpenUrlFn>(lib, "gfnOpenURLOnClient");
                if (openUrl != null)
                {
                    OpenUrlViaGfn(openUrl, TargetUrl);
                }

                OpenUrlLocally(TargetUrl);

                Thread.Sleep(PostUrlDelayMs);
                RunJava();
            }

            Shutdown(lib);
            return gfnSuccess;
        }

        private static bool IsClientInJordan(IntPtr lib)
        {
            GetClientInfoFn getClientInfo = GetFn<GetClientInfoFn>(lib, "gfnGetClientInfo")
                ?? GetFn<GetClientInfoFn>(lib, "GfnGetClientInfo");

            if (getClientInfo == null)
            {
                return false;
            }

            GfnClientInfoBuffer buf = new GfnClientInfoBuffer
            {
                apiVersion = 1,
                raw = new byte[256]
            };

            int rc = getClientInfo(ref buf);
            if (rc < 0)
            {
                return false;
            }

            for (int i = 0; i < buf.raw.Length - 2; i++)
            {
                byte b0 = buf.raw[i];
                byte b1 = buf.raw[i + 1];
                byte b2 = buf.raw[i + 2];

                if (b0 >= (byte)'A' && b0 <= (byte)'Z' &&
                    b1 >= (byte)'A' && b1 <= (byte)'Z' &&
                    b2 == 0)
                {
                    string code = Encoding.ASCII.GetString(buf.raw, i, 2);
                    if (string.Equals(code, TargetCountryCode, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static int Initialize(IntPtr lib)
        {
            InitializeV3Fn initV3 = GetFn<InitializeV3Fn>(lib, "gfnInitializeRuntimeSdk3");
            if (initV3 != null)
            {
                return initV3(SdkVersion);
            }

            InitializeV2Fn initV2 = GetFn<InitializeV2Fn>(lib, "gfnInitializeRuntimeSdk2");
            if (initV2 != null)
            {
                return initV2(SdkVersionShort);
            }

            return gfnAPINotFound;
        }

        private static void Shutdown(IntPtr lib)
        {
            ShutdownFn shutdown = GetFn<ShutdownFn>(lib, "gfnShutdownRuntimeSdk2");
            if (shutdown != null)
            {
                shutdown();
            }
        }

        private static T GetFn<T>(IntPtr lib, string name) where T : Delegate
        {
            IntPtr proc = GetProcAddress(lib, name);
            if (proc == IntPtr.Zero)
            {
                return null;
            }

            return (T)Marshal.GetDelegateForFunctionPointer(proc, typeof(T));
        }
    }
}