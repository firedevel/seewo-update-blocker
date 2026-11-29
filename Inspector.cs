using Microsoft.Win32;

namespace EasiUpdateBlocker;

public sealed class ServiceSnapshot
{
    public ServiceSpec Spec { get; init; } = null!;
    public bool Exists { get; init; }
    public int State { get; init; }
    public int StartRaw { get; init; }
    public string ImagePath { get; init; } = "";
    public string Account { get; init; } = "";
    public string Description { get; init; } = "";
    public bool HasRecovery { get; init; }
    public int RecoveryCount { get; init; }

    /// <summary>服务 exe 是否还在原位。</summary>
    public bool ExePresent { get; init; }

    /// <summary>是否已被改名为 .exe.bak。</summary>
    public bool BakPresent { get; init; }

    /// <summary>注册了服务但文件已改名 / 失效。</summary>
    public bool Neutralized => BakPresent && !ExePresent;

    public bool Running => State == 4;

    public string StateText => !Exists ? "未安装" : State switch
    {
        1 => "已停止",
        2 => "启动中",
        3 => "停止中",
        4 => "正在运行",
        5 => "继续中",
        6 => "暂停中",
        7 => "已暂停",
        _ => "未知"
    };

    public string StartText => !Exists ? "-" : StartRaw switch
    {
        0 => "引导启动",
        1 => "系统启动",
        2 => "自动",
        3 => "手动",
        4 => "已禁用",
        _ => "未知"
    };

    public string Display => Spec.Name + ".exe  —  " +
        (string.IsNullOrWhiteSpace(ImagePath) ? Spec.ExePath : ImagePath);
}

public static class Inspector
{
    private const string ServicesRoot = @"SYSTEM\CurrentControlSet\Services\";

    public static ServiceSnapshot Read(ServiceSpec spec)
    {
        int? state = null;
        try { state = NativeSvc.QueryState(spec.Name); } catch { }

        using var key = Registry.LocalMachine.OpenSubKey(ServicesRoot + spec.Name);
        bool exePresent = false, bakPresent = false;
        try
        {
            exePresent = File.Exists(spec.ExePath);
            bakPresent = File.Exists(Catalog.Bak(spec.ExePath));
        }
        catch { }

        if (state is null && key is null)
            return new ServiceSnapshot
            {
                Spec = spec,
                Exists = false,
                ExePresent = exePresent,
                BakPresent = bakPresent
            };

        int startRaw = key?.GetValue("Start") is int s ? s : -1;
        string imagePath = key?.GetValue("ImagePath") as string ?? "";
        string account = key?.GetValue("ObjectName") as string ?? "";
        string desc = key?.GetValue("Description") as string ?? "";

        int recoveryCount = 0;
        if (key?.GetValue("FailureActions") is byte[] fa && fa.Length >= 8)
            recoveryCount = BitConverter.ToInt32(fa, 4);

        return new ServiceSnapshot
        {
            Spec = spec,
            Exists = true,
            State = state ?? 1,
            StartRaw = startRaw,
            ImagePath = imagePath,
            Account = account,
            Description = desc,
            RecoveryCount = recoveryCount,
            HasRecovery = recoveryCount > 0,
            ExePresent = exePresent,
            BakPresent = bakPresent
        };
    }

    public static List<ServiceSnapshot> ReadAll()
        => Catalog.Services.Select(Read).ToList();

    /// <summary>安装目录或组件目录里是否还有被改名的 *.exe.bak（用于判断当前是不是“已禁用”状态）。</summary>
    public static bool AnyBakPresent()
    {
        foreach (var root in new[] { Catalog.InstallRoot, Catalog.Root })
        {
            try
            {
                if (!Directory.Exists(root)) continue;
                if (Directory.EnumerateFiles(root, "*.exe.bak", SearchOption.AllDirectories).Any())
                    return true;
            }
            catch { }
        }
        return false;
    }

    /// <summary>机器上其它希沃组件：卸载更新通道后会连带失去自动更新。</summary>
    public static List<string> OtherSeewoProducts()
    {
        var list = new List<string>();
        foreach (var root in new[] { @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
                                     @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall" })
        {
            using var baseKey = Registry.LocalMachine.OpenSubKey(root);
            if (baseKey is null) continue;
            foreach (var name in baseKey.GetSubKeyNames())
            {
                using var sub = baseKey.OpenSubKey(name);
                if (sub?.GetValue("DisplayName") is string dn && dn.Length > 0 &&
                    (dn.Contains("希沃") || dn.Contains("Seewo") || dn.Contains("Easi")))
                {
                    if (!list.Contains(dn)) list.Add(dn);
                }
            }
        }
        return list;
    }
}
