// Modified by Envesko for the tray lifecycle, safe logon registration and device-only options.
using AuthenticatorChooser.WindowOpening;
using AuthenticatorChooser.Windows11;
using ManagedWinapi.Windows;
using McMaster.Extensions.CommandLineUtils;
using McMaster.Extensions.CommandLineUtils.Conventions;
using Microsoft.Win32;
using Microsoft.Win32.TaskScheduler;
using NLog;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Forms;

namespace AuthenticatorChooser;

public class Startup {
    private const string ProgramName = nameof(AuthenticatorChooser);
    private static readonly string Version = Assembly.GetEntryAssembly()!.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    [Option(ChooserOptions.PreferKeyFlag, CommandOptionType.NoValue)]
    public bool PreferKey { get; }

    [Option(ChooserOptions.SaveFlag, CommandOptionType.NoValue)]
    public bool ChooseSaveLocation { get; }

    [Option(ChooserOptions.FastSignInFlag, CommandOptionType.NoValue)]
    public bool FastSignIn { get; }

    [Option("--autostart-on-logon", CommandOptionType.NoValue)]
    public bool AutostartOnLogon { get; }

    [Option("-l|--log", CommandOptionType.SingleOrNoValue)]
    public (bool enabled, string? filename) Log { get; }

    [Option(DefaultHelpOptionConvention.DefaultHelpTemplate, CommandOptionType.NoValue)]
    public bool Help { get; }

    [STAThread]
    public static int Main(string[] args) {
        try {
            using var app = new CommandLineApplication<Startup> {
                UnrecognizedArgumentHandling = UnrecognizedArgumentHandling.Throw
            };
            app.Conventions.UseDefaultConventions();
            return app.Execute(args);
        } catch (CommandParsingException) {
            MessageBox.Show("Unknown or invalid option. Run with --help for supported options.", ProgramName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        } catch (Exception ex) when (ex is not OutOfMemoryException) {
            MessageBox.Show($"Could not start {ProgramName} ({ex.GetType().Name}).", ProgramName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        } finally {
            LogManager.Shutdown();
        }
    }

    // Invoked by McMaster.Extensions.CommandLineUtils.
    public int OnExecute() {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.SetCompatibleTextRenderingDefault(false);
        Application.EnableVisualStyles();
        if (Help) {
            ShowUsage();
            return 0;
        }

        Logging.initialize(Log.enabled, Log.filename);
        var logger = LogManager.GetCurrentClassLogger();
        var options = new ChooserOptions(PreferKey, ChooseSaveLocation, FastSignIn);
        using var user = WindowsIdentity.GetCurrent();
        string sid = user.User?.Value ?? throw new InvalidOperationException();
        using var instance = new Mutex(true, $@"Local\{ProgramName}_{sid}", out bool first);
        if (!first) {
            MessageBox.Show("AuthenticatorChooser is already running. Exit it from the tray before changing options.", ProgramName);
            return 2;
        }

        try {
            if (AutostartOnLogon && !RegisterStartup(options, user.Name, sid)) return 1;

            logger.Info("{0} {1} starting on {2} {3}", ProgramName, Version, RuntimeInformation.OSDescription, RuntimeInformation.OSArchitecture);
            using var chooser = new WindowsSecurityKeyChooser(options);
            using var tray = new ChooserTray(chooser);
            using var listener = new WindowOpeningListenerImpl();
            listener.windowOpened += chooser.OnWindowOpened;
            if (options.FastSignIn) {
                // The worker and the first picker share the same one-time initializer.
                _ = System.Threading.Tasks.Task.Run(() => {
                    try {
                        _ = I18N.Labels;
                    } catch (Exception ex) when (ex is not OutOfMemoryException) {
                        logger.Warn("Unable to preload picker labels after {0}", ex.GetType().Name);
                    }
                });
            }
            SystemEvents.SessionEnding += EndSession;
            try {
                foreach (var window in SystemWindow.FilterToplevelWindows(WindowsSecurityKeyChooser.IsCandidate)) {
                    chooser.OnWindowOpened(null, window);
                }
                Application.Run();
            } finally {
                _ = chooser.PauseAsync();
                SystemEvents.SessionEnding -= EndSession;
                listener.windowOpened -= chooser.OnWindowOpened;
            }

            void EndSession(object sender, SessionEndingEventArgs args) {
                _ = chooser.PauseAsync();
                Application.Exit();
            }
            return 0;
        } finally {
            instance.ReleaseMutex();
        }
    }

    private static bool RegisterStartup(ChooserOptions options, string account, string sid) {
        try {
            using var task = TaskService.Instance.NewTask();
            task.RegistrationInfo.Author = "Envesko";
            task.RegistrationInfo.Description = "Choose a security key in Windows passkey pickers. https://github.com/envesko/AuthenticatorChooser";
            task.Principal.RunLevel = TaskRunLevel.Highest;
            task.Settings.ExecutionTimeLimit = TimeSpan.Zero;
            task.Settings.DisallowStartIfOnBatteries = false;
            task.Settings.StopIfGoingOnBatteries = false;
            task.Settings.Compatibility = TaskCompatibility.V2_3;
            task.Actions.Add(Environment.ProcessPath!, options.StartupArguments);
            task.Triggers.Add(new LogonTrigger { Enabled = true, UserId = account, Delay = TimeSpan.FromSeconds(15) });
            using var registered = TaskService.Instance.RootFolder.RegisterTaskDefinition($"Envesko {ProgramName} - {sid}",
                task, TaskCreation.CreateOrUpdate, account, null, TaskLogonType.InteractiveToken);
            MessageBox.Show("Logon task saved for the current account. Look for AuthenticatorChooser in the tray.", ProgramName);
            return true;
        } catch (Exception ex) when (ex is not OutOfMemoryException) {
            MessageBox.Show($"Could not register the logon task ({ex.GetType().Name}).", ProgramName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private static void ShowUsage() {
        MessageBox.Show($"""
            Chooses Security key when the only alternative is pairing a new phone.
            Hold Shift before a picker opens to leave it alone. Right-click the tray icon
            to pause, resume, show an open chooser, change remote warnings or exit.
            While Pausing, current actions can finish. Resume is available once paused.
            Show open chooser asks Windows to bring one picker forward, even without
            a key option. It never selects or submits a choice.

            {ChooserOptions.PreferKeyFlag}
                Prefer a unique key even with other providers in the picker.

            {ChooserOptions.FastSignInFlag}
                Check a ready modern phone-then-key sign-in list without the usual
                delays. Options that appear later may be missed. Hold Shift first
                to choose manually.

            {ChooserOptions.SaveFlag}
                Also choose the device in recognized save-location lists.
                Confirmations, PIN entry and key touch always stay manual.

            --autostart-on-logon
                Save these chooser options for logon and run now. Use a protected
                install directory such as Program Files. Exit any running copy first.

            --log[=filename]
                Log diagnostics for this run. Default file is %TEMP%\AuthenticatorChooser.log.

            --help
                Show this help.

            https://github.com/envesko/AuthenticatorChooser
            """, $"{ProgramName} {Version}", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
