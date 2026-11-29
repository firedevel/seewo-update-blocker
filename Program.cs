namespace EasiUpdateBlocker;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // net48 没有 Application.SetHighDpiMode，DPI 感知由 app.manifest 声明
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.Message, "未处理的错误", MessageBoxButtons.OK, MessageBoxIcon.Error);

        Application.Run(new MainForm());
    }
}
