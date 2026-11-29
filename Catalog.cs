using System.Diagnostics;

namespace EasiUpdateBlocker;

/// <summary>
/// 本机希沃更新服务的固定目录与清单。三条服务不是视频展台专属，
/// 而是希沃全家桶（白板5 / EasiAgent / 视频展台…）共用的更新通道。
/// </summary>
public sealed record ServiceSpec(string Name, string Title, string ExePath, string Args, bool SelfHeal);

public static class Catalog
{
    public static string Root => @"C:\ProgramData\Seewo";

    /// <summary>希沃各产品（视频展台 / 白板5 / 轻白板 / EasiAgent）的安装根目录。</summary>
    public const string InstallRoot = @"C:\Program Files (x86)\Seewo";

    /// <summary>顺序即停止顺序：先断保护服务，再停引擎，最后停旧代理。</summary>
    public static readonly ServiceSpec[] Services =
    {
        new("EasiUpdate3Protect", "更新保护服务 · 负责拉活与守护",
            Path.Combine(Root, @"Easiupdate3\Easiupdate3\EasiUpdate3Protect.exe"), "/winService", false),
        new("EasiUpdate3", "更新引擎 v3 · 主通道",
            Path.Combine(Root, @"Easiupdate3\Easiupdate3\EasiUpdate3.exe"), "/winService", true),
        new("EasiUpdate", "更新代理 v1 · 旧版兼容通道",
            Path.Combine(Root, @"Easiupdate\easiupdate\EasiUpdate.exe"), "", false),
    };

    /// <summary>原厂对 EasiUpdate3 设置的自愈策略：失败 20 秒后重启，最多 3 次。</summary>
    public static readonly (int Type, int DelayMs)[] FactoryRecovery =
    {
        (1, 20000), (1, 20000), (1, 20000)
    };
    public const int FactoryResetSeconds = 86400;

    public static string Bak(string exePath) => exePath + ".bak";

    public static void KillProcess(string exePath)
    {
        string name = Path.GetFileNameWithoutExtension(exePath);
        foreach (var p in Process.GetProcessesByName(name))
        {
            try { p.Kill(); p.WaitForExit(3000); } catch { }
            finally { p.Dispose(); }
        }
    }
}
