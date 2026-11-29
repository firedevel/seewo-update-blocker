namespace EasiUpdateBlocker;

/// <summary>
/// 清除与恢复的编排。
/// 落盘策略：不删程序文件、不做备份，只把服务 exe 改名成 *.exe.bak，
/// 让服务即使被别的东西拉起来也启动不了；恢复时原样改回来。
/// </summary>
public static class Actions
{
    public const string Ok = "[完成] ";
    public const string Warn = "[注意] ";
    public const string Err = "[失败] ";
    public const string Info = "[信息] ";

    // ------------------------------------------------------------ 文件改名
    private static bool RenameToBak(ServiceSpec spec, Action<string> log)
    {
        string exe = spec.ExePath, bak = Catalog.Bak(exe);

        if (!File.Exists(exe))
        {
            if (File.Exists(bak)) log(Info + $"{spec.Name}：exe 已经是 .bak 状态。");
            else log(Warn + $"{spec.Name}：找不到 {exe}。");
            return File.Exists(bak);
        }

        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                Compat.MoveOverwrite(exe, bak);
                log(Ok + $"{spec.Name}：已改名为 {Path.GetFileName(bak)}。");
                return true;
            }
            catch (Exception ex)
            {
                if (attempt == 3)
                {
                    log(Err + $"{spec.Name}：改名失败（{ex.Message}），可能有进程占用。");
                    return false;
                }
                Catalog.KillProcess(exe);
                Thread.Sleep(400);
            }
        }
        return false;
    }

    /// <summary>遍历目录，把所有 *.exe.bak 直接改回 *.exe，不做任何匹配判断。</summary>
    private static void RestoreSweep(string root, Action<string> log)
    {
        if (!Directory.Exists(root))
        {
            log(Warn + $"未找到 {root}，跳过。");
            return;
        }

        List<string> files;
        try
        {
            files = Directory.EnumerateFiles(root, "*.exe.bak", SearchOption.AllDirectories).ToList();
        }
        catch (Exception ex)
        {
            log(Err + $"枚举 {root} 失败：{ex.Message}");
            return;
        }

        if (files.Count == 0) { log(Info + $"{root} 下没有 .exe.bak。"); return; }

        int done = 0, failed = 0;
        foreach (var bak in files)
        {
            string exe = bak.Substring(0, bak.Length - 4);   // 去掉 ".bak"

            if (File.Exists(exe))
            {
                log(Warn + $"  {Path.GetFileName(exe)}：目标已存在，保留 .bak 不动。");
                failed++;
                continue;
            }

            if (TryMove(bak, exe))
            {
                done++;
                log(Info + "  还原 " + Path.GetFileName(exe));
            }
            else
            {
                failed++;
                log(Warn + $"  {Path.GetFileName(bak)}：改名失败（可能被占用）。");
            }
        }

        log(Ok + $"{root} 下还原 {done} 个" + (failed > 0 ? $"，{failed} 个未还原" : "") + "。");
    }

    // ------------------------------------------------------------ 停止 / 禁用
    /// <summary>保护服务会拉活，所以必须先掐自愈、再禁用、再停止。</summary>
    private static void StopAndDisable(ServiceSpec spec, Action<string> log)
    {
        if (!NativeSvc.Exists(spec.Name))
        {
            log(Info + $"{spec.Name}：本机没有该服务。");
            return;
        }

        try
        {
            NativeSvc.SetRecovery(spec.Name, 0, Array.Empty<(int, int)>());
            log(Info + $"{spec.Name}：已清除失败自动重启策略。");
        }
        catch (Exception ex) { log(Warn + $"{spec.Name}：清除恢复策略失败（{ex.Message}）。"); }

        try
        {
            NativeSvc.SetStartType(spec.Name, NativeSvc.StartDisabled);
            log(Info + $"{spec.Name}：启动类型已设为“已禁用”。");
        }
        catch (Exception ex) { log(Warn + $"{spec.Name}：设置启动类型失败（{ex.Message}）。"); }

        bool stopped = false;
        try { stopped = NativeSvc.Stop(spec.Name, TimeSpan.FromSeconds(25)); }
        catch (Exception ex) { log(Warn + $"{spec.Name}：停止服务异常（{ex.Message}）。"); }

        if (!stopped)
        {
            log(Warn + $"{spec.Name}：25 秒内未停止，结束残留进程。");
            Catalog.KillProcess(spec.ExePath);
            stopped = NativeSvc.WaitFor(spec.Name, 1, TimeSpan.FromSeconds(8));
        }

        if (stopped) log(Ok + $"{spec.Name}：已停止。");
        else log(Warn + $"{spec.Name}：当前状态 {NativeSvc.StateName(NativeSvc.QueryState(spec.Name) ?? 0)}。");
    }

    // ------------------------------------------------------------ 安装目录里的更新器
    /// <summary>把 C:\Program Files (x86)\Seewo 下所有文件名含 update 的 exe 改成 .exe.bak。</summary>
    private static void RenameInstallUpdaters(Action<string> log)
    {
        if (!Directory.Exists(Catalog.InstallRoot))
        {
            log(Warn + $"未找到 {Catalog.InstallRoot}，跳过。");
            return;
        }

        List<string> files;
        try
        {
            files = Directory.EnumerateFiles(Catalog.InstallRoot, "*.exe", SearchOption.AllDirectories)
                .Where(f => Path.GetFileName(f).IndexOf("update", StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();
        }
        catch (Exception ex)
        {
            log(Err + "枚举安装目录失败：" + ex.Message);
            return;
        }

        if (files.Count == 0) { log(Info + "安装目录下没有 *update*.exe。"); return; }

        int done = 0, failed = 0;
        foreach (var file in files)
        {
            string name = Path.GetFileName(file);
            if (name.Equals("EasiUpdateBlocker.exe", StringComparison.OrdinalIgnoreCase)) continue;

            if (TryMove(file, Catalog.Bak(file)))
            {
                done++;
                log(Info + "  改名 " + name);
            }
            else
            {
                failed++;
                log(Warn + $"  {name}：改名失败（可能正在运行）。");
            }
        }

        log(Ok + $"安装目录下 {done} 个 *update*.exe 已改名" + (failed > 0 ? $"，{failed} 个失败" : "") + "。");
    }

    private static bool TryMove(string from, string to)
    {
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                Compat.MoveOverwrite(from, to);
                return true;
            }
            catch
            {
                if (attempt == 2) return false;
                Catalog.KillProcess(from);
                Thread.Sleep(300);
            }
        }
        return false;
    }

    // ------------------------------------------------------------ 禁用（不删任何东西）
    public static void Disable(Action<string> log)
    {
        log("");
        log("── 1/3 停止并禁用服务（先掐保护服务，防其拉活）");
        foreach (var spec in Catalog.Services) StopAndDisable(spec, log);

        log("");
        log("── 2/3 把服务的程序文件改名为 .exe.bak（不删除、不备份）");
        foreach (var spec in Catalog.Services) RenameToBak(spec, log);

        log("");
        log("── 3/3 安装目录里所有 *update*.exe 一并改名");
        RenameInstallUpdaters(log);

        log("");
        var left = Catalog.Services.Where(s => NativeSvc.IsRunning(s.Name)).Select(s => s.Name).ToList();
        if (left.Count == 0) log(Ok + "三个服务已停用：注册表项保留，开机不自启，exe 已改名也起不来。");
        else log(Warn + "仍在运行：" + string.Join("、", left) + "，请重启后重新检测。");
        log(Info + "要还原请点“恢复更新服务”（改回 exe + 恢复自动启动）。");
    }

    // ------------------------------------------------------------ 恢复
    public static void Restore(Action<string> log)
    {
        log("");
        log("── 1/3 遍历安装目录，把所有 .exe.bak 改回 .exe");
        RestoreSweep(Catalog.InstallRoot, log);

        log("");
        log("── 2/3 遍历组件目录，把所有 .exe.bak 改回 .exe");
        RestoreSweep(Catalog.Root, log);

        log("");
        log("── 3/3 改回自动启动、还原自愈策略并启动");
        foreach (var spec in Enumerable.Reverse(Catalog.Services))
        {
            if (!NativeSvc.Exists(spec.Name)) continue;

            try { NativeSvc.SetStartType(spec.Name, NativeSvc.StartAuto); }
            catch (Exception ex) { log(Err + $"{spec.Name}：启动类型改回自动失败（{ex.Message}）。"); }

            if (spec.SelfHeal)
            {
                try
                {
                    NativeSvc.SetRecovery(spec.Name, Catalog.FactoryResetSeconds, Catalog.FactoryRecovery);
                    log(Info + $"{spec.Name}：已还原原厂自愈策略（失败 20 秒后重启，最多 3 次）。");
                }
                catch (Exception ex) { log(Warn + $"{spec.Name}：还原自愈策略失败（{ex.Message}）。"); }
            }

            if (NativeSvc.IsRunning(spec.Name)) { log(Info + $"{spec.Name}：已经在运行。"); continue; }

            bool ok = false;
            try { ok = NativeSvc.Start(spec.Name, TimeSpan.FromSeconds(20)); }
            catch (Exception ex) { log(Err + $"{spec.Name}：启动失败（{ex.Message}）。"); }

            if (ok) log(Ok + $"{spec.Name}：已启动。");
            else log(Warn + $"{spec.Name}：启动后状态 {NativeSvc.StateName(NativeSvc.QueryState(spec.Name) ?? 0)}。");
        }

        log("");
        var bad = Catalog.Services.Where(s => !NativeSvc.Exists(s.Name) || !File.Exists(s.ExePath)).Select(s => s.Name).ToList();
        if (bad.Count == 0) log(Ok + "恢复完成，三个服务已回到自动启动状态。");
        else log(Warn + "未完全恢复：" + string.Join("、", bad) + "（安装包可能已删除，需要重装希沃组件）。");
    }
}
