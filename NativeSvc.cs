using System.ComponentModel;
using System.Runtime.InteropServices;

namespace EasiUpdateBlocker;

/// <summary>
/// 直接走 SCM 原生 API，不依赖 sc.exe / ServiceController 包，
/// 避免不同语言版本下 sc 输出解析出错的问题。
/// </summary>
internal static class NativeSvc
{
    private const uint SC_MANAGER_CONNECT = 0x0001;
    private const uint SC_MANAGER_CREATE_SERVICE = 0x0002;
    private const uint SERVICE_QUERY_STATUS = 0x0004;
    private const uint SERVICE_START = 0x0010;
    private const uint SERVICE_STOP = 0x0020;
    private const uint SERVICE_CHANGE_CONFIG = 0x0002;
    private const uint SERVICE_ALL_ACCESS = 0xF01FF;

    private const uint SERVICE_NO_CHANGE = 0xFFFFFFFF;
    private const uint SERVICE_WIN32_OWN_PROCESS = 0x00000010;
    private const uint SERVICE_AUTO_START = 0x00000002;
    private const uint SERVICE_DISABLED = 0x00000004;
    private const uint SERVICE_ERROR_NORMAL = 0x00000001;
    private const uint SERVICE_CONTROL_STOP = 0x00000001;
    private const uint SERVICE_CONFIG_FAILURE_ACTIONS = 0x00000002;

    private const int ERROR_SERVICE_DOES_NOT_EXIST = 1060;

    public const uint StartAuto = SERVICE_AUTO_START;
    public const uint StartDisabled = SERVICE_DISABLED;

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS
    {
        public int dwServiceType;
        public int dwCurrentState;
        public int dwControlsAccepted;
        public int dwWin32ExitCode;
        public int dwServiceSpecificExitCode;
        public int dwCheckPoint;
        public int dwWaitHint;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SC_ACTION
    {
        public int Type;
        public int Delay;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_FAILURE_ACTIONS
    {
        public int dwResetPeriod;
        public IntPtr lpRebootMsg;
        public IntPtr lpCommand;
        public int cActions;
        public IntPtr lpsaActions;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenSCManagerW(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenServiceW(IntPtr scm, string name, uint access);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatus(IntPtr svc, ref SERVICE_STATUS status);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool ControlService(IntPtr svc, uint control, ref SERVICE_STATUS status);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool StartServiceW(IntPtr svc, int argc, IntPtr argv);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool ChangeServiceConfigW(IntPtr svc, uint type, uint startType, uint errorControl,
        string? binaryPath, string? loadOrderGroup, IntPtr tagId, string? dependencies,
        string? account, string? password, string? displayName);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool ChangeServiceConfig2W(IntPtr svc, uint infoLevel, IntPtr info);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateServiceW(IntPtr scm, string name, string displayName, uint access,
        uint type, uint startType, uint errorControl, string binaryPath, string? loadOrderGroup,
        IntPtr tagId, string? dependencies, string? account, string? password);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    public static string StateName(int code) => code switch
    {
        1 => "Stopped",
        2 => "Starting",
        3 => "Stopping",
        4 => "Running",
        5 => "Continuing",
        6 => "Pausing",
        7 => "Paused",
        _ => "Unknown"
    };

    private static void Throw(string op)
    {
        int err = Marshal.GetLastWin32Error();
        string msg = err switch
        {
            5 => "拒绝访问（权限不足）",
            1060 => "服务不存在",
            1056 => "服务已在运行",
            1062 => "服务未启动",
            1072 => "服务已被标记为删除",
            _ => new Win32Exception(err).Message
        };
        throw new InvalidOperationException($"{op}：{msg} (0x{err:X})");
    }

    private static void WithService(string name, uint access, Action<IntPtr> body)
    {
        IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) Throw("打开服务管理器");
        try
        {
            IntPtr svc = OpenServiceW(scm, name, access);
            if (svc == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                if (err == ERROR_SERVICE_DOES_NOT_EXIST) throw new ServiceMissingException(name);
                Throw("打开服务 " + name);
            }
            try { body(svc); }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }

    public sealed class ServiceMissingException(string name) : Exception($"服务不存在：{name}");

    /// <summary>返回 null 表示服务未安装。</summary>
    public static int? QueryState(string name)
    {
        int? state = null;
        try
        {
            WithService(name, SERVICE_QUERY_STATUS, svc =>
            {
                var st = new SERVICE_STATUS();
                if (!QueryServiceStatus(svc, ref st)) Throw("查询状态");
                state = st.dwCurrentState;
            });
        }
        catch (ServiceMissingException) { return null; }
        return state;
    }

    public static bool Exists(string name) => QueryState(name) is not null;

    public static bool IsRunning(string name) => QueryState(name) == 4;

    public static bool Start(string name, TimeSpan timeout)
    {
        try
        {
            WithService(name, SERVICE_START | SERVICE_QUERY_STATUS, svc =>
            {
                var st = new SERVICE_STATUS();
                QueryServiceStatus(svc, ref st);
                if (st.dwCurrentState is 2 or 4) return;
                if (!StartServiceW(svc, 0, IntPtr.Zero))
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err != 1056) Throw("启动服务 " + name);   // 1056 = 已在运行
                }
            });
        }
        catch (ServiceMissingException) { return false; }
        return WaitFor(name, 4, timeout);
    }

    public static bool Stop(string name, TimeSpan timeout)
    {
        try
        {
            WithService(name, SERVICE_STOP | SERVICE_QUERY_STATUS, svc =>
            {
                var st = new SERVICE_STATUS();
                QueryServiceStatus(svc, ref st);
                if (st.dwCurrentState == 1) return;
                if (!ControlService(svc, SERVICE_CONTROL_STOP, ref st))
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err != 1062) Throw("停止服务 " + name);
                }
            });
        }
        catch (ServiceMissingException) { return true; }
        return WaitFor(name, 1, timeout);
    }

    public static bool WaitFor(string name, int desiredState, TimeSpan timeout)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            int? s = QueryState(name);
            if (s is null) return desiredState == 1;
            if (s == desiredState) return true;
            Thread.Sleep(250);
        }
        return QueryState(name) == desiredState;
    }

    public static void SetStartType(string name, uint startType)
        => WithService(name, SERVICE_CHANGE_CONFIG, svc =>
        {
            if (!ChangeServiceConfigW(svc, SERVICE_NO_CHANGE, startType, SERVICE_NO_CHANGE,
                    null, null, IntPtr.Zero, null, null, null, null))
                Throw("修改启动类型 " + name);
        });

    public static void SetRecovery(string name, int resetSeconds, (int Type, int DelayMs)[] actions)
    {
        WithService(name, SERVICE_CHANGE_CONFIG, svc =>
        {
            int unit = Marshal.SizeOf<SC_ACTION>();
            IntPtr arr = actions.Length > 0 ? Marshal.AllocHGlobal(unit * actions.Length) : IntPtr.Zero;
            IntPtr info = Marshal.AllocHGlobal(Marshal.SizeOf<SERVICE_FAILURE_ACTIONS>());
            try
            {
                if (arr != IntPtr.Zero)
                {
                    for (int i = 0; i < actions.Length; i++)
                        Marshal.StructureToPtr(new SC_ACTION { Type = actions[i].Type, Delay = actions[i].DelayMs },
                            arr + i * unit, false);
                }

                var fa = new SERVICE_FAILURE_ACTIONS
                {
                    dwResetPeriod = resetSeconds,
                    lpRebootMsg = IntPtr.Zero,
                    lpCommand = IntPtr.Zero,
                    cActions = actions.Length,
                    lpsaActions = arr
                };
                Marshal.StructureToPtr(fa, info, false);

                if (!ChangeServiceConfig2W(svc, SERVICE_CONFIG_FAILURE_ACTIONS, info))
                    Throw("设置恢复策略 " + name);
            }
            finally
            {
                Marshal.FreeHGlobal(info);
                if (arr != IntPtr.Zero) Marshal.FreeHGlobal(arr);
            }
        });
    }

    public static void Create(string name, string binaryPath, string displayName)
    {
        IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CREATE_SERVICE);
        if (scm == IntPtr.Zero) Throw("打开服务管理器");
        try
        {
            IntPtr svc = CreateServiceW(scm, name, displayName, SERVICE_ALL_ACCESS,
                SERVICE_WIN32_OWN_PROCESS, SERVICE_AUTO_START, SERVICE_ERROR_NORMAL,
                binaryPath, null, IntPtr.Zero, null, "LocalSystem", null);
            if (svc == IntPtr.Zero) Throw("创建服务 " + name);
            CloseServiceHandle(svc);
        }
        finally { CloseServiceHandle(scm); }
    }
}
