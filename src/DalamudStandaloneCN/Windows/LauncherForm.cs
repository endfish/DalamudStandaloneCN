using DalamudStandaloneCN.Configuration;
using DalamudStandaloneCN.Infrastructure;
using DalamudStandaloneCN.Models;
using DalamudStandaloneCN.Services;

namespace DalamudStandaloneCN.Windows;

internal sealed class LauncherForm : Form
{
    private readonly StandaloneConfiguration configuration;
    private readonly GameProcessService gameProcessService;
    private readonly InjectionService injectionService;
    private readonly StandaloneLogger logger;
    private readonly ComboBox processComboBox = new();
    private readonly Button refreshButton = new();
    private readonly Button injectButton = new();
    private readonly Label processDetailsLabel = new();
    private readonly Label statusLabel = new();
    private readonly System.Windows.Forms.Timer refreshTimer = new();
    private readonly ContextMenuStrip trayMenu = new();
    private readonly NotifyIcon trayIcon = new();
    private Icon? applicationIcon;
    private bool injectionInProgress;

    public LauncherForm(
        StandaloneConfiguration configuration,
        GameProcessService gameProcessService,
        InjectionService injectionService,
        StandaloneLogger logger)
    {
        this.configuration = configuration;
        this.gameProcessService = gameProcessService;
        this.injectionService = injectionService;
        this.logger = logger;

        this.InitializeWindow();
        this.InitializeControls();
        this.InitializeTrayIcon();

        this.processComboBox.SelectedIndexChanged += (_, _) => this.UpdateSelectionState();
        this.refreshButton.Click += (_, _) => this.RefreshProcesses();
        this.injectButton.Click += this.InjectButtonClickAsync;
        this.refreshTimer.Tick += (_, _) => this.RefreshProcesses();
        this.Resize += (_, _) => this.HideToTrayWhenMinimized();
        this.Shown += (_, _) =>
        {
            this.RefreshProcesses();
            this.refreshTimer.Start();
        };
        this.FormClosed += (_, _) =>
        {
            this.refreshTimer.Dispose();
            this.trayIcon.Visible = false;
            this.trayIcon.Dispose();
            this.trayMenu.Dispose();
            this.applicationIcon?.Dispose();
        };
    }

    private SelectedGameProcess? SelectedProcess => this.processComboBox.SelectedItem as SelectedGameProcess;

    private void InitializeWindow()
    {
        this.Text = "Dalamud Standalone CN";
        this.ClientSize = new Size(560, 220);
        this.FormBorderStyle = FormBorderStyle.FixedDialog;
        this.MaximizeBox = false;
        this.MinimizeBox = true;
        this.StartPosition = FormStartPosition.CenterScreen;
        this.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        this.AutoScaleMode = AutoScaleMode.Dpi;

        var executablePath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            this.applicationIcon = Icon.ExtractAssociatedIcon(executablePath);
            if (this.applicationIcon is not null)
                this.Icon = this.applicationIcon;
        }
    }

    private void InitializeControls()
    {
        var processLabel = new Label
        {
            AutoSize = true,
            Location = new Point(16, 18),
            Text = "选择游戏进程",
        };

        this.processComboBox.DropDownStyle = ComboBoxStyle.DropDownList;
        this.processComboBox.Location = new Point(16, 43);
        this.processComboBox.Size = new Size(434, 25);

        this.refreshButton.Location = new Point(462, 42);
        this.refreshButton.Size = new Size(82, 28);
        this.refreshButton.Text = "刷新";

        this.processDetailsLabel.AutoEllipsis = true;
        this.processDetailsLabel.Location = new Point(16, 80);
        this.processDetailsLabel.Size = new Size(528, 38);
        this.processDetailsLabel.Text = "正在查找国服游戏进程……";

        this.injectButton.Location = new Point(16, 125);
        this.injectButton.Size = new Size(528, 42);
        this.injectButton.Text = "注入游戏";
        this.injectButton.UseVisualStyleBackColor = true;

        this.statusLabel.AutoEllipsis = true;
        this.statusLabel.Location = new Point(16, 181);
        this.statusLabel.Size = new Size(528, 24);
        this.statusLabel.Text = "启动游戏后将自动显示在上方列表中。";

        this.refreshTimer.Interval = Math.Clamp(this.configuration.PollIntervalSeconds, 1, 60) * 1000;

        this.Controls.Add(processLabel);
        this.Controls.Add(this.processComboBox);
        this.Controls.Add(this.refreshButton);
        this.Controls.Add(this.processDetailsLabel);
        this.Controls.Add(this.injectButton);
        this.Controls.Add(this.statusLabel);
        this.AcceptButton = this.injectButton;
    }

    private void InitializeTrayIcon()
    {
        var showWindowItem = new ToolStripMenuItem("显示主窗口");
        showWindowItem.Click += (_, _) => this.RestoreFromTray();

        var exitItem = new ToolStripMenuItem("退出");
        exitItem.Click += (_, _) => this.Close();

        this.trayMenu.Items.Add(showWindowItem);
        this.trayMenu.Items.Add(new ToolStripSeparator());
        this.trayMenu.Items.Add(exitItem);

        this.trayIcon.ContextMenuStrip = this.trayMenu;
        this.trayIcon.Icon = this.applicationIcon ?? SystemIcons.Application;
        this.trayIcon.Text = "Dalamud Standalone CN";
        this.trayIcon.Visible = false;
        this.trayIcon.DoubleClick += (_, _) => this.RestoreFromTray();
    }

    private void HideToTrayWhenMinimized()
    {
        if (this.WindowState != FormWindowState.Minimized)
            return;

        this.ShowInTaskbar = false;
        this.Hide();
        this.trayIcon.Visible = true;
    }

    private void RestoreFromTray()
    {
        this.trayIcon.Visible = false;
        this.ShowInTaskbar = true;
        this.Show();
        this.WindowState = FormWindowState.Normal;
        this.Activate();
    }

    private void RefreshProcesses()
    {
        if (this.injectionInProgress)
            return;

        var selectedProcessId = this.SelectedProcess?.Process.ProcessId;
        IReadOnlyList<GameProcessInfo> processes;
        try
        {
            processes = this.gameProcessService.Discover();
        }
        catch (Exception ex)
        {
            this.logger.Error($"刷新游戏进程失败：{ex}");
            this.processComboBox.Items.Clear();
            this.processDetailsLabel.Text = "无法读取游戏进程。";
            this.statusLabel.Text = ex.Message;
            this.injectButton.Enabled = false;
            return;
        }

        var items = processes.Select(process => new SelectedGameProcess(process, this.IsSupported(process))).ToArray();
        if (HasSameProcesses(items))
        {
            this.UpdateSelectionState();
            return;
        }

        this.processComboBox.BeginUpdate();
        try
        {
            this.processComboBox.Items.Clear();
            this.processComboBox.Items.AddRange(items);
        }
        finally
        {
            this.processComboBox.EndUpdate();
        }

        if (items.Length == 0)
        {
            this.processDetailsLabel.Text = "未发现 ffxiv_dx11.exe。";
            this.statusLabel.Text = "请先正常启动国服游戏，然后点击刷新。";
            this.injectButton.Enabled = false;
            return;
        }

        var selectedIndex = Array.FindIndex(items, item => item.Process.ProcessId == selectedProcessId);
        if (selectedIndex < 0)
            selectedIndex = Array.FindIndex(items, static item => item.CanInject);
        this.processComboBox.SelectedIndex = selectedIndex >= 0 ? selectedIndex : 0;
    }

    private bool HasSameProcesses(IReadOnlyList<SelectedGameProcess> items)
    {
        if (items.Count != this.processComboBox.Items.Count)
            return false;

        for (var index = 0; index < items.Count; index++)
        {
            if (this.processComboBox.Items[index] is not SelectedGameProcess current || current != items[index])
                return false;
        }

        return true;
    }

    private void UpdateSelectionState()
    {
        var selected = this.SelectedProcess;
        if (selected is null)
        {
            this.injectButton.Enabled = false;
            return;
        }

        var process = selected.Process;
        this.processDetailsLabel.Text = process.ExecutablePath is null
                                            ? $"版本：{process.GameVersion ?? "未知"}    无法读取游戏路径"
                                            : $"版本：{process.GameVersion ?? "未知"}    {process.ExecutablePath}";

        this.injectButton.Enabled = selected.CanInject && !this.injectionInProgress;
        this.statusLabel.Text = GetStatusText(selected);
    }

    private async void InjectButtonClickAsync(object? sender, EventArgs eventArgs)
    {
        var selected = this.SelectedProcess;
        if (selected is null || this.injectionInProgress)
            return;

        var target = this.gameProcessService.Find(selected.Process.ProcessId);
        if (target is null)
        {
            this.statusLabel.Text = "所选游戏进程已退出，请重新选择。";
            this.RefreshProcesses();
            return;
        }

        this.injectionInProgress = true;
        this.refreshTimer.Stop();
        this.processComboBox.Enabled = false;
        this.refreshButton.Enabled = false;
        this.injectButton.Enabled = false;
        this.injectButton.Text = "正在注入……";
        this.statusLabel.Text = $"正在向 PID {target.ProcessId} 注入独立卫月……";

        try
        {
            var result = await this.injectionService.InjectAsync(
                target,
                this.configuration,
                false,
                false,
                CancellationToken.None);

            this.statusLabel.Text = result.Success
                                        ? "注入调用已完成，可以返回游戏检查卫月。"
                                        : result.Message.ReplaceLineEndings(" ");
            if (!result.Success)
            {
                MessageBox.Show(
                    result.Message,
                    "注入失败",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }
        catch (Exception ex)
        {
            this.logger.Error($"GUI 注入失败：{ex}");
            this.statusLabel.Text = ex.Message;
            MessageBox.Show(
                ex.Message,
                "注入失败",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        finally
        {
            this.injectionInProgress = false;
            this.processComboBox.Enabled = true;
            this.refreshButton.Enabled = true;
            this.injectButton.Text = "注入游戏";
            this.RefreshProcesses();
            this.refreshTimer.Start();
        }
    }

    private bool IsSupported(GameProcessInfo process) =>
        process.GameVersion is not null &&
        this.configuration.SupportedGameVersions.Contains(process.GameVersion, StringComparer.Ordinal);

    private static string GetStatusText(SelectedGameProcess selected)
    {
        if (selected.Process.DalamudState == DalamudModuleState.Loaded)
            return "该游戏进程已经加载 Dalamud，不能重复注入。";
        if (selected.Process.DalamudState == DalamudModuleState.Unknown)
            return "无法检查游戏模块；如果游戏以管理员身份运行，请右键以管理员身份启动本程序。";
        if (!selected.IsSupported)
            return "该游戏版本尚未通过普通模式验证，已禁止注入。";

        return "已找到可用的国服游戏进程。";
    }

    private sealed record SelectedGameProcess(GameProcessInfo Process, bool IsSupported)
    {
        public bool CanInject =>
            this.IsSupported && this.Process.DalamudState == DalamudModuleState.NotLoaded;

        public override string ToString()
        {
            var state = this.Process.DalamudState switch
            {
                DalamudModuleState.Loaded => "已加载卫月",
                DalamudModuleState.Unknown => "状态不可读",
                _ when !this.IsSupported => "版本未验证",
                _ => "可注入",
            };
            var gameName = this.IsSupported ? "国服 FFXIV" : "FFXIV";
            return $"{gameName}    PID {this.Process.ProcessId}    {this.Process.GameVersion ?? "版本未知"}    {state}";
        }
    }
}
