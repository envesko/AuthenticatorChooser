using AuthenticatorChooser.Windows11;
using Microsoft.Win32;
using NLog;
using System.Drawing;
using System.Windows.Forms;

namespace AuthenticatorChooser;

// Tray controls inspired by https://github.com/Aldaviva/AuthenticatorChooser/pull/58
internal sealed class ChooserTray : IDisposable {
    private const string Settings = @"HKEY_CURRENT_USER\Software\Envesko\AuthenticatorChooser";
    private const string Warning = "ShowRemoteDesktopWarning";
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private readonly ContextMenuStrip menu = new();
    private readonly NotifyIcon tray = new();
    private readonly Icon? icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);

    private bool closing;

    public ChooserTray(WindowsSecurityKeyChooser chooser) {
        var toggle = menu.Items.Add("&Pause");
        var show = menu.Items.Add("&Show open chooser", null, (_, _) => chooser.ShowChooser());
        toggle.Click += async (_, _) => {
            if (chooser.Paused) {
                if (!chooser.TryResume()) return;
                toggle.Text = "&Pause";
                show.Enabled = true;
                tray.Text = "AuthenticatorChooser";
                return;
            }

            Task drained = chooser.PauseAsync();
            toggle.Enabled = show.Enabled = false;
            toggle.Text = "Pausing...";
            tray.Text = "AuthenticatorChooser (pausing)";
            await drained;
            if (closing) return;
            toggle.Text = "&Resume";
            tray.Text = "AuthenticatorChooser (paused)";
            toggle.Enabled = true;
        };

        var warning = new ToolStripMenuItem("Warn in &Remote Desktop") { Checked = ReadWarning() };
        warning.Click += (_, _) => {
            try {
                Registry.SetValue(Settings, Warning, warning.Checked ? 0 : 1, RegistryValueKind.DWord);
                warning.Checked = !warning.Checked;
            } catch (Exception ex) when (ex is not OutOfMemoryException) {
                Logger.Warn("Cannot save Remote Desktop preference ({0})", ex.GetType().Name);
                tray.ShowBalloonTip(5000, "AuthenticatorChooser", "Could not save your warning preference.", ToolTipIcon.Warning);
            }
        };
        menu.Items.Add(warning);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("E&xit", null, (_, _) => {
            closing = true;
            _ = chooser.PauseAsync();
            Application.ExitThread();
        });

        tray.ContextMenuStrip = menu;
        tray.Icon = icon ?? SystemIcons.Application;
        tray.Text = "AuthenticatorChooser";
        tray.Visible = true;
        if (warning.Checked && SystemInformation.TerminalServerSession) {
            tray.ShowBalloonTip(10000, "AuthenticatorChooser in Remote Desktop",
                "Windows may show passkey prompts on your local PC. Run AuthenticatorChooser there. Turn off this tip from the tray menu.",
                ToolTipIcon.Info);
        }
    }

    private static bool ReadWarning() {
        try {
            return Registry.GetValue(Settings, Warning, 1) is not 0;
        } catch (Exception ex) when (ex is not OutOfMemoryException) {
            Logger.Warn("Cannot read Remote Desktop preference ({0})", ex.GetType().Name);
            return true;
        }
    }

    public void Dispose() {
        closing = true;
        tray.Visible = false;
        tray.Dispose();
        menu.Dispose();
        icon?.Dispose();
    }
}
