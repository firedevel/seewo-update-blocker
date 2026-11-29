namespace EasiUpdateBlocker;

/// <summary>
/// 极简面板：左侧一个状态图标 + 一行状态字，右侧「重新检测」与主操作大按钮。
/// </summary>
public sealed class MainForm : Form
{
    private const int W = 380;
    private const int H = 172;

    private readonly Label _icon = new();
    private readonly Label _stateText = new();
    private readonly FlatButton _action = new();
    private readonly FlatButton _refresh = new();
    private bool _busy;
    private bool _restoreMode;
    private bool _actionEnabled = true;
    private Color _actionColor = Color.FromArgb(196, 43, 28);

    private static readonly Color Ink = Color.FromArgb(28, 28, 30);

    public MainForm()
    {
        Text = "Seewo Update Blocker";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(W, H);
        BackColor = Color.White;
        Font = new Font("Microsoft YaHei UI", 9f);
        AutoScaleMode = AutoScaleMode.Dpi;

        // 左侧：图标 + 状态字
        _icon.Text = "✔";
        _icon.Font = new Font("Segoe UI Symbol", 38f, FontStyle.Regular);
        _icon.ForeColor = Color.FromArgb(16, 124, 65);
        _icon.AutoSize = false;
        _icon.Size = new Size(132, 78);
        _icon.Location = new Point(42, 18);
        _icon.TextAlign = ContentAlignment.MiddleCenter;

        _stateText.Text = "检测中";
        _stateText.Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold);
        _stateText.ForeColor = Ink;
        _stateText.AutoSize = false;
        _stateText.Size = new Size(132, 32);
        _stateText.Location = new Point(40, 95);
        _stateText.TextAlign = ContentAlignment.MiddleCenter;

        // 右侧：重新检测（Win10 浅灰按钮）+ 主操作大按钮
        _refresh.Text = "重新检测";
        _refresh.FlatStyle = FlatStyle.Flat;
        _refresh.FlatAppearance.BorderSize = 0;
        _refresh.BackColor = Color.FromArgb(225, 225, 225);
        _refresh.ForeColor = Color.FromArgb(26, 26, 26);
        _refresh.SetColors(Color.FromArgb(225, 225, 225), Color.FromArgb(26, 26, 26),
            hover: Color.FromArgb(235, 235, 235), down: Color.FromArgb(214, 214, 214));
        _refresh.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular);
        _refresh.Size = new Size(140, 32);
        _refresh.Location = new Point(W - 156, 26);
        _refresh.Cursor = Cursors.Hand;
        _refresh.Click += (_, _) => RefreshAll();

        _action.Text = "禁用更新";
        _action.FlatStyle = FlatStyle.Flat;
        _action.FlatAppearance.BorderSize = 0;
        _action.BackColor = Color.FromArgb(196, 43, 28);
        _action.ForeColor = Color.White;
        _action.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
        _action.Size = new Size(140, 84);
        _action.Location = new Point(W - 156, 66);
        _action.Cursor = Cursors.Hand;
        _action.Click += async (_, _) => await ActionFlow();

        Controls.Add(_icon);
        Controls.Add(_stateText);
        Controls.Add(_refresh);
        Controls.Add(_action);

        Load += (_, _) => RefreshAll();
        FormClosing += (_, e) =>
        {
            if (_busy && MessageBox.Show(this, "操作正在进行，仍要退出吗？",
                    "退出", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                e.Cancel = true;
        };
    }

    private void RefreshAll()
    {
        if (_busy) return;

        var snaps = Inspector.ReadAll();
        int residual = snaps.Count(s => s.Exists);

        _restoreMode = Inspector.AnyBakPresent() || snaps.Any(s => s.Neutralized);

        if (_restoreMode)
        {
            SetState("✔", Color.FromArgb(16, 124, 65), "已禁用", Color.FromArgb(16, 124, 65));
            SetAction("恢复更新", Color.FromArgb(15, 108, 189), enabled: true);
        }
        else if (residual > 0)
        {
            SetState("✖", Color.FromArgb(196, 43, 28), "已启用", Color.FromArgb(139, 90, 43));
            SetAction("禁用更新", Color.FromArgb(196, 43, 28), enabled: true);
        }
        else
        {
            SetState("—", Color.FromArgb(140, 140, 140), "未安装", Color.FromArgb(140, 140, 140));
            SetAction("禁用更新", Color.FromArgb(160, 160, 160), enabled: false);
        }
    }

    private void SetState(string glyph, Color iconColor, string text, Color textColor)
    {
        _icon.Text = glyph;
        _icon.ForeColor = iconColor;
        _stateText.Text = text;
        _stateText.ForeColor = textColor;
    }

    private void SetAction(string text, Color color, bool enabled)
    {
        _action.Text = text;
        _actionColor = color;
        _actionEnabled = enabled;

        bool active = !_busy && enabled;
        _action.SetColors(
            active ? color : Lighten(color),
            Color.White,
            hover: active ? Lighten(color) : (Color?)null,
            down: active ? Lighten(color) : (Color?)null);
        _action.Enabled = true;
    }

    private void SetBusyVisual(bool busy)
    {
        if (busy)
        {
            // 变浅且没有悬停/按下反馈
            _action.SetColors(Lighten(_actionColor), Color.White);
            _refresh.SetColors(Color.FromArgb(242, 242, 242), Color.FromArgb(160, 160, 160));
        }
        else
        {
            _refresh.SetColors(Color.FromArgb(225, 225, 225), Color.FromArgb(26, 26, 26),
                hover: Color.FromArgb(235, 235, 235), down: Color.FromArgb(214, 214, 214));
        }
    }

    /// <summary>向白色混一半，用于“操作中”的变浅效果（不改 Enabled，避免文字变黑）。</summary>
    private static Color Lighten(Color c)
    {
        const double t = 0.45;
        return Color.FromArgb(
            (int)(c.R + (255 - c.R) * t),
            (int)(c.G + (255 - c.G) * t),
            (int)(c.B + (255 - c.B) * t));
    }

    private async Task ActionFlow()
    {
        if (_busy || !_actionEnabled) return;
        if (_restoreMode) await RestoreFlow();
        else await DisableFlow();
    }

    private async Task RestoreFlow()
    {
        var ans = MessageBox.Show(this, "是否确认恢复更新服务？", "恢复更新",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (ans != DialogResult.Yes) return;

        await RunAsync(() => Actions.Restore(_ => { }));
    }

    private async Task DisableFlow()
    {
        if (Catalog.Services.All(s => !NativeSvc.Exists(s.Name))) return;

        var ans = MessageBox.Show(this, "是否确认禁用更新服务？", "禁用更新",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (ans != DialogResult.Yes) return;

        await RunAsync(() => Actions.Disable(_ => { }));
    }

    private async Task RunAsync(Action work)
    {
        _busy = true;
        SetBusyVisual(true);

        try
        {
            await Task.Run(work);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "操作失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _busy = false;
            SetBusyVisual(false);
            RefreshAll();
        }
    }
}

/// <summary>
/// 不接收焦点的扁平按钮：WinForms 的 Flat 按钮获得焦点后会画一圈虚线黑框，
/// 关掉 Selectable 与焦点提示，外观就只剩纯色块。
/// </summary>
internal sealed class FlatButton : Button
{
    public FlatButton()
    {
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
    }

    protected override bool ShowFocusCues => false;

    protected override bool ShowKeyboardCues => false;

    /// <summary>同一次设置底色、字色与悬停/按下色；hover 传 null 表示不要悬停反馈。</summary>
    public void SetColors(Color back, Color fore, Color? hover = null, Color? down = null)
    {
        BackColor = back;
        ForeColor = fore;
        FlatAppearance.MouseOverBackColor = hover ?? back;
        FlatAppearance.MouseDownBackColor = down ?? hover ?? back;
    }
}

