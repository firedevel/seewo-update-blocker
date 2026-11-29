namespace EasiUpdateBlocker;

/// <summary>
/// 为 .NET Framework 4.8 补齐缺失的语法支撑与 API。
/// </summary>
internal static class Compat
{
    /// <summary>net48 没有 File.Move 的覆盖重载，这里手动实现：目标已存在则先删。</summary>
    public static void MoveOverwrite(string source, string target)
    {
        if (File.Exists(target))
        {
            File.SetAttributes(target, FileAttributes.Normal);
            File.Delete(target);
        }

        File.Move(source, target);
    }
}
