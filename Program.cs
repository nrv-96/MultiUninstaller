namespace MultiUninstaller;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Log.Init();

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Write($"UI thread exception:{Environment.NewLine}{e.Exception}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"Unhandled exception (terminating={e.IsTerminating}):{Environment.NewLine}{e.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Write($"Unobserved task exception:{Environment.NewLine}{e.Exception}"); e.SetObserved(); };

        Application.Run(new MainForm());
    }
}
